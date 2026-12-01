// Hallow Net - the OPTIONAL per-app bandwidth helper.
// Why it exists: Windows only reports bytes per app through ETW's kernel network events (Microsoft-Windows-Kernel-Network), and a
// real-time ETW session needs admin. Hallow Net itself never runs as admin, so when YOU switch "per-app bandwidth" on it starts a
// second copy of itself - "HallowNet.exe --helper <pipe> <token> <pid>" - through Windows' normal UAC prompt (every time it starts;
// never silently, never a service, never a driver, never a scheduled task). The helper:
//   - starts one ETW session ("HallowNet-PerApp") with only the Kernel-Network provider (IPv4 + IPv6 send / receive events),
//   - adds up bytes per process ID (and, per process, the busiest remote addresses - that's how UDP game servers are found),
//   - writes one small text frame a second to Hallow Net over a named pipe that only your Windows user can open (Hallow Net creates it,
//     with a random name and a one-time token the helper must echo),
//   - reads nothing from the pipe except "stop", runs no commands, opens no files, and exits when Hallow Net exits, when the pipe
//     breaks, or after 6 hours - stopping its ETW session on the way out.
// The parsing / adding-up / protocol code below is plain C# with no ETW in it, so the tests drive it with made-up events. EtwSession
// is the only part that touches ETW, and only the helper process runs it.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace HallowNet
{
    public class NetEvent { public int Pid; public uint Bytes; public bool Send, Udp; public IPAddress Remote; public int RemotePort; }

    // Microsoft-Windows-Kernel-Network {7DD42A49-5329-4832-8DFD-43D979153A88}. Payload starts PID (u32), size (u32), daddr, saddr,
    // dport (u16, network order), sport. daddr / dport are the far end for both directions ("received from daddr:dport").
    public static class KernelNet
    {
        public static readonly Guid Provider = new Guid("7DD42A49-5329-4832-8DFD-43D979153A88");
        public const ulong KeywordIPv4 = 0x10, KeywordIPv6 = 0x20;
        public static NetEvent Parse(int id, byte[] p)
        {
            bool v6, send, udp;
            switch (id)
            {
                case 10: v6 = false; send = true; udp = false; break;    // TCPv4 data sent
                case 11: v6 = false; send = false; udp = false; break;   // TCPv4 data received
                case 26: v6 = true; send = true; udp = false; break;     // TCPv6 data sent
                case 27: v6 = true; send = false; udp = false; break;    // TCPv6 data received
                case 42: v6 = false; send = true; udp = true; break;     // UDPv4 data sent
                case 43: v6 = false; send = false; udp = true; break;    // UDPv4 data received
                case 58: v6 = true; send = true; udp = true; break;      // UDPv6 data sent
                case 59: v6 = true; send = false; udp = true; break;     // UDPv6 data received
                default: return null;
            }
            int alen = v6 ? 16 : 4, need = 8 + 2 * alen + 4;
            if (p == null || p.Length < need) return null;
            var e = new NetEvent { Pid = BitConverter.ToInt32(p, 0), Bytes = BitConverter.ToUInt32(p, 4), Send = send, Udp = udp };
            var a = new byte[alen]; Array.Copy(p, 8, a, 0, alen); e.Remote = new IPAddress(a);
            int po = 8 + 2 * alen; e.RemotePort = (p[po] << 8) | p[po + 1];
            return e;
        }
        // a payload in the same layout (tests)
        public static byte[] Make(int pid, uint size, IPAddress remote, int remotePort, IPAddress local, int localPort)
        {
            var ra = remote.GetAddressBytes(); var la = local.GetAddressBytes();
            var b = new List<byte>(); b.AddRange(BitConverter.GetBytes(pid)); b.AddRange(BitConverter.GetBytes(size)); b.AddRange(ra); b.AddRange(la);
            b.Add((byte)(remotePort >> 8)); b.Add((byte)remotePort); b.Add((byte)(localPort >> 8)); b.Add((byte)localPort);
            b.AddRange(new byte[16]);   // the rest (times / sequence / connection id) - not read
            return b.ToArray();
        }
    }

    public class ProcBytes { public int Pid; public long In, Out; }
    public class FlowBytes { public int Pid; public bool Udp; public IPAddress Remote; public int Port; public long In, Out; public long Total { get { return In + Out; } } }
    public class HelperFrame { public double Seconds; public List<ProcBytes> Procs = new List<ProcBytes>(); public List<FlowBytes> Flows = new List<FlowBytes>(); public long Events, Dropped; }

    // adds events up between frames (thread-safe: ETW's callback thread adds, the frame timer takes)
    public class Aggregator
    {
        readonly Dictionary<int, ProcBytes> procs = new Dictionary<int, ProcBytes>();
        readonly Dictionary<string, FlowBytes> flows = new Dictionary<string, FlowBytes>();
        public int FlowsPerProc = 6, MaxFlows = 20000;
        long events, dropped; DateTime last = DateTime.UtcNow;
        public void Add(NetEvent e)
        {
            if (e == null) return;
            lock (procs)
            {
                events++;
                ProcBytes p; if (!procs.TryGetValue(e.Pid, out p)) { p = new ProcBytes { Pid = e.Pid }; procs[e.Pid] = p; }
                if (e.Send) p.Out += e.Bytes; else p.In += e.Bytes;
                if (e.Remote == null) return;
                var k = e.Pid + "|" + (e.Udp ? "u" : "t") + "|" + e.Remote + "|" + e.RemotePort;
                FlowBytes f;
                if (!flows.TryGetValue(k, out f))
                {
                    if (flows.Count >= MaxFlows) { dropped++; return; }
                    f = new FlowBytes { Pid = e.Pid, Udp = e.Udp, Remote = e.Remote, Port = e.RemotePort }; flows[k] = f;
                }
                if (e.Send) f.Out += e.Bytes; else f.In += e.Bytes;
            }
        }
        public HelperFrame Take(DateTime now)
        {
            lock (procs)
            {
                var f = new HelperFrame { Seconds = Math.Max(0.001, (now - last).TotalSeconds), Events = events, Dropped = dropped };
                last = now;
                f.Procs = procs.Values.OrderBy(p => p.Pid).ToList();
                f.Flows = flows.Values.GroupBy(x => x.Pid).SelectMany(g => g.OrderByDescending(x => x.Total).Take(FlowsPerProc)).ToList();
                procs.Clear(); flows.Clear(); events = 0; dropped = 0;
                return f;
            }
        }
    }

    // the text protocol on the helper's pipe (helper -> Hallow Net). One frame:
    //   f <seconds> <events> <dropped>
    //   p <pid> <bytesIn> <bytesOut>                (per process)
    //   r <pid> <t|u> <address> <port> <in> <out>   (busiest remote ends per process)
    //   e                                           (end of frame)
    // Before the first frame: "hello 1 <token>". On trouble: "err <words>". Hallow Net -> helper: only "stop".
    public static class HelperProtocol
    {
        public const int Version = 1;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public static string Hello(string token) { return "hello " + Version + " " + token; }
        public static IEnumerable<string> Lines(HelperFrame f)
        {
            yield return "f " + f.Seconds.ToString("0.###", Inv) + " " + f.Events + " " + f.Dropped;
            foreach (var p in f.Procs) yield return "p " + p.Pid + " " + p.In + " " + p.Out;
            foreach (var r in f.Flows) yield return "r " + r.Pid + " " + (r.Udp ? "u" : "t") + " " + r.Remote + " " + r.Port + " " + r.In + " " + r.Out;
            yield return "e";
        }
        // reads lines into frames; anything malformed is skipped (never trusted beyond numbers and addresses)
        public class Reader
        {
            HelperFrame cur;
            public string Hello, Error;
            public HelperFrame Feed(string line)
            {
                if (line == null) return null;
                var t = line.Trim().Split(' ');
                if (t.Length == 0) return null;
                long a, b, c; int pid, port; double secs; IPAddress ip;
                switch (t[0])
                {
                    case "hello": if (t.Length == 3) Hello = t[1] + " " + t[2]; return null;
                    case "err": Error = line.Length > 4 ? line.Substring(4).Trim() : "error"; if (Error.Length > 200) Error = Error.Substring(0, 200); return null;
                    case "f":
                        if (t.Length == 4 && double.TryParse(t[1], NumberStyles.Float, Inv, out secs) && long.TryParse(t[2], out a) && long.TryParse(t[3], out b) && secs > 0 && secs < 3600)
                            cur = new HelperFrame { Seconds = secs, Events = a, Dropped = b };
                        return null;
                    case "p":
                        if (cur != null && t.Length == 4 && int.TryParse(t[1], out pid) && long.TryParse(t[2], out a) && long.TryParse(t[3], out b) && a >= 0 && b >= 0 && cur.Procs.Count < 10000)
                            cur.Procs.Add(new ProcBytes { Pid = pid, In = a, Out = b });
                        return null;
                    case "r":
                        if (cur != null && t.Length == 7 && int.TryParse(t[1], out pid) && (t[2] == "t" || t[2] == "u") && IPAddress.TryParse(t[3], out ip) && int.TryParse(t[4], out port) && port >= 0 && port <= 65535 &&
                            long.TryParse(t[5], out b) && long.TryParse(t[6], out c) && b >= 0 && c >= 0 && cur.Flows.Count < 50000)
                            cur.Flows.Add(new FlowBytes { Pid = pid, Udp = t[2] == "u", Remote = ip, Port = port, In = b, Out = c });
                        return null;
                    case "e": var done = cur; cur = null; return done;
                }
                return null;
            }
        }
        public static bool ValidPipe(string s) { return s != null && Regex.IsMatch(s, @"^HallowNet\.Helper\.[A-Za-z0-9]{8,64}$"); }
        public static bool ValidToken(string s) { return s != null && Regex.IsMatch(s, @"^[0-9a-f]{32}$"); }
        public static string NewToken() { var b = new byte[16]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }
    }

    // where the helper's events come from: ETW (the real helper) or a list of made-up events (tests, test mode)
    public interface IEventSource { void Start(Action<NetEvent> sink); void Stop(); string Problem { get; } }
    public class FakeEventSource : IEventSource
    {
        public readonly List<NetEvent> Pending = new List<NetEvent>();
        Action<NetEvent> sink; Timer t; public string Problem { get { return null; } }
        public Func<IEnumerable<NetEvent>> EverySecond;   // test mode: a steady made-up stream
        public void Start(Action<NetEvent> s)
        {
            sink = s; Flush();
            if (EverySecond != null) t = new Timer(_ => { try { foreach (var e in EverySecond()) sink(e); } catch { } }, null, 0, 1000);
        }
        public void Flush() { List<NetEvent> l; lock (Pending) { l = Pending.ToList(); Pending.Clear(); } if (sink != null) foreach (var e in l) sink(e); }
        public void Stop() { if (t != null) t.Dispose(); }
    }

    // ======================================================================== the helper process
    public static class HelperMain
    {
        public static readonly TimeSpan MaxLife = TimeSpan.FromHours(6);
        // HallowNet.exe --helper <pipe> <token> <hallowNetPid> [--fake-etw]   (--fake-etw only in test mode)
        public static int Run(string[] args)
        {
            int i = Array.IndexOf(args, "--helper");
            if (i < 0 || i + 3 >= args.Length) return 2;
            string pipe = args[i + 1], token = args[i + 2]; int parent;
            if (!HelperProtocol.ValidPipe(pipe) || !HelperProtocol.ValidToken(token) || !int.TryParse(args[i + 3], out parent) || parent <= 0) return 2;
            IEventSource src;
            if (args.Contains("--fake-etw")) { if (!Paths.TestMode) return 2; src = TestModeSource(); }
            else src = new EtwSession();
            Func<bool> parentAlive = ParentWatch(parent);
            return Serve(pipe, token, src, parentAlive, DateTime.UtcNow + MaxLife);
        }
        static Func<bool> ParentWatch(int pid)
        {
            var h = Native.OpenForWait(pid);
            if (h == IntPtr.Zero) return () => false;
            return () => Native.WaitForSingleObject(h, 0) == 0x102;   // WAIT_TIMEOUT = still running
        }
        public static FakeEventSource TestModeSource()
        {
            var r = new Random(7);
            return new FakeEventSource { EverySecond = () => FakeNet.HelperEvents(r) };
        }
        // connects, says hello, then one frame a second until told to stop / the pipe breaks / Hallow Net is gone / time's up
        public static int Serve(string pipe, string token, IEventSource src, Func<bool> parentAlive, DateTime until)
        {
            using (var c = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous))   // async: reading "stop" and writing frames at once
            {
                try { c.Connect(10000); } catch { return 3; }
                var w = new StreamWriter(c, new UTF8Encoding(false)) { AutoFlush = false, NewLine = "\n" };
                var agg = new Aggregator(); var stop = new ManualResetEvent(false);
                new Thread(() =>
                {
                    try { var r = new StreamReader(c, new UTF8Encoding(false)); string l; while ((l = r.ReadLine()) != null) if (l.Trim() == "stop") break; } catch { }
                    stop.Set();
                }) { IsBackground = true }.Start();
                try
                {
                    w.WriteLine(HelperProtocol.Hello(token)); w.Flush();
                    src.Start(agg.Add);
                    if (src.Problem != null) { w.WriteLine("err " + src.Problem); w.Flush(); return 4; }
                    while (!stop.WaitOne(1000))
                    {
                        if (!parentAlive() || DateTime.UtcNow > until) break;
                        foreach (var l in HelperProtocol.Lines(agg.Take(DateTime.UtcNow))) w.WriteLine(l);
                        w.Flush();
                    }
                }
                catch { }
                finally { try { src.Stop(); } catch { } }
            }
            return 0;
        }
    }

    // ======================================================================== ETW (helper process only, needs admin)
    public class EtwSession : IEventSource
    {
        public const string SessionName = "HallowNet-PerApp";
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int StartTraceW(out ulong handle, string name, IntPtr props);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int ControlTraceW(ulong handle, string name, IntPtr props, int code);
        [DllImport("advapi32.dll")] static extern int EnableTraceEx2(ulong handle, ref Guid provider, int control, byte level, ulong any, ulong all, int timeout, IntPtr parameters);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern ulong OpenTraceW(IntPtr logfile);
        [DllImport("advapi32.dll")] static extern int ProcessTrace(ulong[] handles, int count, IntPtr start, IntPtr end);
        [DllImport("advapi32.dll")] static extern int CloseTrace(ulong handle);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate void RecordCallback(IntPtr record);

        // EVENT_TRACE_PROPERTIES is 120 bytes on x64 (WNODE_HEADER 48 + 18 fields); the session name follows it
        public const int PropsSize = 120, NameAt = 120, PropsTotal = 120 + 1024;
        // EVENT_TRACE_LOGFILEW is 448 bytes on x64: LoggerName 8, ProcessTraceMode 28, EventRecordCallback 424
        public const int LogfileSize = 448, LoggerNameAt = 8, LogFileNameAt = 0, ModeAt = 28, CallbackAt = 424;
        // EVENT_RECORD: ProviderId 24, EventDescriptor.Id 40, UserDataLength 86, UserData 96
        public const int RecProviderAt = 24, RecIdAt = 40, RecLenAt = 86, RecDataAt = 96;

        ulong session, trace = ulong.MaxValue; IntPtr props = IntPtr.Zero, logfile = IntPtr.Zero, nameMem = IntPtr.Zero;
        RecordCallback cb; Action<NetEvent> sink; Thread pump; string problem;
        public string Problem { get { return problem; } }

        public static IntPtr MakeProps(string name)
        {
            var p = Marshal.AllocHGlobal(PropsTotal);
            for (int i = 0; i < PropsTotal; i++) Marshal.WriteByte(p, i, 0);
            Marshal.WriteInt32(p, 0, PropsTotal);           // Wnode.BufferSize
            Marshal.WriteInt32(p, 40, 1);                   // Wnode.ClientContext = QPC clock
            Marshal.WriteInt32(p, 44, 0x00020000);          // Wnode.Flags = WNODE_FLAG_TRACED_GUID
            Marshal.WriteInt32(p, 48, 64);                  // BufferSize (KB)
            Marshal.WriteInt32(p, 52, 4);                   // MinimumBuffers
            Marshal.WriteInt32(p, 56, 16);                  // MaximumBuffers
            Marshal.WriteInt32(p, 64, 0x00000100);          // LogFileMode = EVENT_TRACE_REAL_TIME_MODE
            Marshal.WriteInt32(p, 68, 1);                   // FlushTimer (s)
            Marshal.WriteInt32(p, 116, NameAt);             // LoggerNameOffset
            var nb = Encoding.Unicode.GetBytes(name + "\0"); Marshal.Copy(nb, 0, p + NameAt, nb.Length);
            return p;
        }

        public void Start(Action<NetEvent> s)
        {
            sink = s;
            props = MakeProps(SessionName);
            int rc = StartTraceW(out session, SessionName, props);
            if (rc == 183)   // ERROR_ALREADY_EXISTS: a helper that crashed left it behind - stop it and start again
            {
                ControlTraceW(0, SessionName, props, 1);
                Marshal.FreeHGlobal(props); props = MakeProps(SessionName);
                rc = StartTraceW(out session, SessionName, props);
            }
            if (rc != 0) { problem = rc == 5 ? "Windows refused the network trace (the helper isn't running as administrator)." : "Couldn't start the network trace (error " + rc + ")."; return; }
            var g = KernelNet.Provider;
            rc = EnableTraceEx2(session, ref g, 1, 4, KernelNet.KeywordIPv4 | KernelNet.KeywordIPv6, 0, 0, IntPtr.Zero);
            if (rc != 0) { problem = "Couldn't switch on the kernel network events (error " + rc + ")."; Stop(); return; }
            cb = OnRecord;
            logfile = Marshal.AllocHGlobal(LogfileSize);
            for (int i = 0; i < LogfileSize; i++) Marshal.WriteByte(logfile, i, 0);
            nameMem = Marshal.StringToHGlobalUni(SessionName);
            Marshal.WriteIntPtr(logfile, LoggerNameAt, nameMem);
            Marshal.WriteInt32(logfile, ModeAt, 0x00000100 | 0x10000000);   // PROCESS_TRACE_MODE_REAL_TIME | _EVENT_RECORD
            Marshal.WriteIntPtr(logfile, CallbackAt, Marshal.GetFunctionPointerForDelegate(cb));
            trace = OpenTraceW(logfile);
            if (trace == ulong.MaxValue || trace == 0xFFFFFFFF) { problem = "Couldn't open the network trace (error " + Marshal.GetLastWin32Error() + ")."; Stop(); return; }
            pump = new Thread(() => { try { ProcessTrace(new[] { trace }, 1, IntPtr.Zero, IntPtr.Zero); } catch { } }) { IsBackground = true, Name = "etw pump" };
            pump.Start();
        }
        void OnRecord(IntPtr rec)
        {
            try
            {
                var gb = new byte[16]; Marshal.Copy(rec + RecProviderAt, gb, 0, 16);
                if (new Guid(gb) != KernelNet.Provider) return;
                int id = (ushort)Marshal.ReadInt16(rec, RecIdAt); int len = (ushort)Marshal.ReadInt16(rec, RecLenAt);
                var data = Marshal.ReadIntPtr(rec, RecDataAt);
                if (data == IntPtr.Zero || len < 16 || len > 4096) return;
                var b = new byte[len]; Marshal.Copy(data, b, 0, len);
                var e = KernelNet.Parse(id, b); if (e != null && sink != null) sink(e);
            }
            catch { }
        }
        public void Stop()
        {
            try { if (trace != ulong.MaxValue) { CloseTrace(trace); trace = ulong.MaxValue; } } catch { }
            try { if (props != IntPtr.Zero) { ControlTraceW(session, null, props, 1); } } catch { }   // EVENT_TRACE_CONTROL_STOP
            if (pump != null) pump.Join(2000);
            if (props != IntPtr.Zero) { Marshal.FreeHGlobal(props); props = IntPtr.Zero; }
            if (logfile != IntPtr.Zero) { Marshal.FreeHGlobal(logfile); logfile = IntPtr.Zero; }
            if (nameMem != IntPtr.Zero) { Marshal.FreeHGlobal(nameMem); nameMem = IntPtr.Zero; }
        }

        // developer check of the consumer side, without admin: reads an existing .etl FILE (read-only) through the same OpenTrace /
        // ProcessTrace / EVENT_RECORD offsets the helper uses, and counts events and providers. Proves the struct layouts.
        public static string CheckFile(string etl)
        {
            long n = 0; var providers = new HashSet<Guid>(); int badLen = 0;
            RecordCallback c = rec =>
            {
                n++; var gb = new byte[16]; Marshal.Copy(rec + RecProviderAt, gb, 0, 16); providers.Add(new Guid(gb));
                int len = (ushort)Marshal.ReadInt16(rec, RecLenAt); var data = Marshal.ReadIntPtr(rec, RecDataAt);
                if (len > 0 && data == IntPtr.Zero) badLen++;
            };
            var lf = Marshal.AllocHGlobal(LogfileSize); var nm = Marshal.StringToHGlobalUni(etl);
            try
            {
                for (int i = 0; i < LogfileSize; i++) Marshal.WriteByte(lf, i, 0);
                Marshal.WriteIntPtr(lf, LogFileNameAt, nm);
                Marshal.WriteInt32(lf, ModeAt, 0x10000000);
                Marshal.WriteIntPtr(lf, CallbackAt, Marshal.GetFunctionPointerForDelegate(c));
                var h = OpenTraceW(lf);
                if (h == ulong.MaxValue || h == 0xFFFFFFFF) return "open failed " + Marshal.GetLastWin32Error();
                int rc = ProcessTrace(new[] { h }, 1, IntPtr.Zero, IntPtr.Zero); CloseTrace(h);
                return "rc " + rc + ", events " + n + ", providers " + providers.Count + ", records with length but no data " + badLen;
            }
            finally { Marshal.FreeHGlobal(lf); Marshal.FreeHGlobal(nm); GC.KeepAlive(c); }
        }
        // developer check of the session properties without admin: StartTrace must refuse with "access denied" (5), not "bad length" (24)
        // or "invalid parameter" (87). If it ever succeeded (an account allowed to trace) the session is stopped at once.
        public static int CheckProps()
        {
            var p = MakeProps("HallowNet-SelfCheck"); ulong h;
            try { int rc = StartTraceW(out h, "HallowNet-SelfCheck", p); if (rc == 0) ControlTraceW(h, null, p, 1); return rc; }
            finally { Marshal.FreeHGlobal(p); }
        }
    }

    // ======================================================================== 1.3: is there a no-prompt path? (detection only)
    // Windows lets members of the built-in "Performance Log Users" group (S-1-5-32-559) start ETW sessions without being an
    // administrator, so for them the helper wouldn't strictly need the UAC prompt. Hallow Net only LOOKS: it reads the groups in your own
    // sign-in token (no admin, nothing changed, no trace started) and says so in Settings. The helper still always goes through Windows'
    // prompt - a no-prompt path would be a separate, opt-in change (see ROADMAP).
    public static class TraceRights
    {
        public const string PerformanceLogUsers = "S-1-5-32-559";
        // the group SIDs of this process's token (enabled groups only - deny-only ones can't grant anything). Tests / --snap replace it.
        public static Func<IEnumerable<string>> GroupSids = () =>
        {
            try { using (var id = System.Security.Principal.WindowsIdentity.GetCurrent()) return id.Groups == null ? new string[0] : id.Groups.Select(g => g.Value).ToArray(); }
            catch { return new string[0]; }
        };
        public static bool IsMember(IEnumerable<string> sids) { return sids != null && sids.Any(s => string.Equals((s ?? "").Trim(), PerformanceLogUsers, StringComparison.OrdinalIgnoreCase)); }
        public static bool CanTraceWithoutPrompt { get { try { return IsMember(GroupSids()); } catch { return false; } } }
    }

    // ======================================================================== Hallow Net's side
    public static class HelperStates { public const string Off = "off", Asking = "asking", Waiting = "waiting", On = "on", Declined = "declined", Failed = "failed"; }

    public class HelperHost : IDisposable
    {
        public volatile string State = HelperStates.Off; public volatile string Problem;
        public bool TestMode;            // test mode: never elevates (--fake-etw, or in-process)
        public Func<DateTime> Now = () => DateTime.Now;
        public DateTime? Since; public long Frames;
        NamedPipeServerStream pipe; string token; Thread reader; volatile bool stopping;
        readonly object gate = new object();
        // the latest frame, and what each process sent / received this session
        public HelperFrame Last; public DateTime LastAt;
        public readonly Dictionary<int, long[]> Totals = new Dictionary<int, long[]>();   // pid -> { in, out }
        public event Action<HelperFrame> Frame;
        public Func<string, string, string> Launch;   // (exe, args) -> null or an error; tests replace it

        public static PipeSecurity Security() { return Family.UserOnly(); }

        // starts it: creates the pipe, then the helper (UAC prompt unless test mode). Returns null or why not.
        public string Start(string exe)
        {
            lock (gate)
            {
                if (State == HelperStates.On || State == HelperStates.Asking || State == HelperStates.Waiting) return null;
                Stop(); stopping = false; Problem = null;
                token = HelperProtocol.NewToken();
                var name = "HallowNet.Helper." + HelperProtocol.NewToken().Substring(0, 24);
                try { pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 65536, 4096, Security()); }
                catch (Exception e) { State = HelperStates.Failed; Problem = "Couldn't create the helper's pipe: " + e.Message; return Problem; }
                var args = "--helper " + name + " " + token + " " + Process.GetCurrentProcess().Id + (TestMode ? " --fake-etw" : "");
                State = HelperStates.Asking;
                var err = (Launch ?? DefaultLaunch)(exe, args);
                if (err != null)
                {
                    try { pipe.Dispose(); } catch { } pipe = null;
                    State = err == "declined" ? HelperStates.Declined : HelperStates.Failed;
                    Problem = err == "declined" ? "You said no at the Windows prompt, so per-app bandwidth stays off." : err;
                    return Problem;
                }
                State = HelperStates.Waiting;
                var p = pipe; var tok = token;
                reader = new Thread(() => Read(p, tok)) { IsBackground = true, Name = "helper pipe" };
                reader.Start();
                return null;
            }
        }
        string DefaultLaunch(string exe, string args)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
                if (!TestMode) psi.Verb = "runas";   // the UAC prompt - shown by Windows, answered by you
                else { psi.UseShellExecute = false; psi.CreateNoWindow = true; }
                Process.Start(psi);
                return null;
            }
            catch (Win32Exception e) { return e.NativeErrorCode == 1223 ? "declined" : "Couldn't start the helper: " + e.Message; }
            catch (Exception e) { return "Couldn't start the helper: " + e.Message; }
        }
        void Read(NamedPipeServerStream p, string tok)
        {
            try
            {
                var ar = p.BeginWaitForConnection(null, null);
                if (!ar.AsyncWaitHandle.WaitOne(TimeSpan.FromMinutes(2))) { Fail("The helper didn't start (no answer in 2 minutes)."); return; }
                p.EndWaitForConnection(ar);
                var r = new StreamReader(p, new UTF8Encoding(false)); var rd = new HelperProtocol.Reader();
                var first = r.ReadLine(); rd.Feed(first);
                if (rd.Hello != HelperProtocol.Version + " " + tok) { Fail("Something else answered on the helper's pipe - ignored."); return; }
                State = HelperStates.On; Since = Now();
                string line;
                while (!stopping && (line = r.ReadLine()) != null)
                {
                    var f = rd.Feed(line);
                    if (rd.Error != null) { Fail(rd.Error); return; }
                    if (f != null) Take(f);
                }
                if (!stopping) Fail("The helper stopped.");
            }
            catch (Exception e) { if (!stopping) Fail("The helper's pipe broke: " + e.Message); }
        }
        public void Take(HelperFrame f)
        {
            lock (Totals)
            {
                foreach (var p in f.Procs) { long[] t; if (!Totals.TryGetValue(p.Pid, out t)) { t = new long[2]; Totals[p.Pid] = t; } t[0] += p.In; t[1] += p.Out; }
                Last = f; LastAt = Now(); Frames++;
            }
            var h = Frame; if (h != null) try { h(f); } catch { }
        }
        void Fail(string why) { if (stopping) return; Problem = why; State = HelperStates.Failed; Close(); }
        void Close() { try { if (pipe != null) pipe.Dispose(); } catch { } pipe = null; }
        public bool Fresh { get { return State == HelperStates.On && Last != null && (Now() - LastAt).TotalSeconds < 5; } }
        public void Stop()
        {
            stopping = true;
            try
            {
                if (pipe != null && pipe.IsConnected) { var b = Encoding.ASCII.GetBytes("stop\n"); pipe.Write(b, 0, b.Length); pipe.Flush(); }
            }
            catch { }
            Close();
            if (State != HelperStates.Declined && State != HelperStates.Failed) State = HelperStates.Off;
            Last = null;
        }
        public void Dispose() { Stop(); }
    }
}
