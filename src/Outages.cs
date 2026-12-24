// Hallow Net 1.6 - the outage log: every time the internet stopped answering, when, for how long, and whether your router still
// answered (then the break was past it: the modem or the provider's line) or not (then it was at home). Short bad spells (heavy loss)
// are kept apart from full outages. It only reads the pings the app sends anyway, plus one confirming ping to the app's other public
// address while the first one is silent. Pure logic, no WPF, no clock of its own - the tests feed it seconds.
//
// What is never called an outage - that time is "not watched" or "couldn't tell" instead:
//   - the app not running, the PC asleep (a hole in the seconds), and the first 30 seconds after waking / starting / reconnecting
//   - no adapter with a way to the internet (cable out, Wi-Fi off, adapter switched off - a router without power looks the same)
//   - a VPN connecting, dropping or switching; after any VPN or network change the internet has to answer once (10 seconds later or
//     more) before silence means anything again - so a VPN's kill switch is never taken for the provider
//   - one address silent while another answers; and with only one address to ask, silence while data keeps arriving
// Silence behind a steadily connected VPN is recorded apart and never held against the provider: "behind the VPN" (the line or the VPN
// server - can't tell which), "VPN trouble" when the VPN's server itself still answered (then the line worked), or at home when the
// router was silent too. The first two are in no total and not in the online share.
// Kept in %LOCALAPPDATA%\HallowNet\outages.csv: times and numbers only - no address, network name, app or game name.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace HallowNet
{
    public static class OutageWhere { public const string Line = "line", Home = "home", Unknown = "unknown", Vpn = "vpn", VpnTrouble = "tunnel"; }

    public class OutageRow
    {
        public DateTime Start, End;             // UTC; End = the last silent second while Open
        public bool Spell;                      // a bad spell (heavy loss), not a full outage
        public double Seconds;                  // watched seconds without an answer (a spell: its length)
        public double HiddenSeconds;            // not watched in the middle (asleep, the app restarted)
        public bool StartSeen = true, EndSeen = true, Open;
        public string Where = OutageWhere.Unknown, Link = Kinds.Other;   // Link: how the PC was connected (wifi / ethernet)
        public int Targets = 1;                 // internet addresses that were silent (1 or 2)
        public int RouterOk, RouterLost;        // the router's pings meanwhile
        public int Sent, Lost;                  // a spell's pings
        public bool Vpn;                        // a VPN was connected
        public int ServerOk, ServerLost;        // the VPN server's pings meanwhile (only when it's known to answer)
        public bool Behind { get { return Where == OutageWhere.Vpn || Where == OutageWhere.VpnTrouble; } }
        public bool AtLeast { get { return !StartSeen || !EndSeen || HiddenSeconds > 0; } }
        public double LossPct { get { return Sent == 0 ? 0 : 100.0 * Lost / Sent; } }
    }

    // a calendar day (local time): how it was watched
    public class OutageDay
    {
        public DateTime Date; public readonly double[] Up = new double[24], Down = new double[24]; public double NoLink, Unclear, Vpn;   // Vpn: silent behind the VPN
        public double UpSeconds { get { return Up.Sum(); } }
        public double DownSeconds { get { return Down.Sum(); } }
    }

    // what one second looked like
    public class OutageInput
    {
        public DateTime Utc;
        public bool On = true;                  // the log is switched on
        public bool LinkUp = true;              // an adapter has a route to the internet
        public string Link = Kinds.Other;       // the physical adapter's kind
        public string Key = "";                 // the network, VPN state and pinged address - in memory only, never saved
        public bool VpnOn;                      // a VPN is connected (or a VPN adapter faces the internet)
        public bool VpnBusy;                    // ... and it's connecting right now
        public int ServerOk, ServerLost;        // the VPN server's own pings
        public bool HaveTarget = true;          // there's an internet address to ping
        public int MainOk, MainLost;            // the public target
        public bool OtherOk, OtherSilent;       // another internet address answered / one that normally answers was silent
        public int RouterOk, RouterLost;
        public double DownKBps = double.NaN;
    }

    public class OutageBook
    {
        public const double OutageAfter = 10;        // seconds without any answer
        public const double SettleSeconds = 30;      // after waking, starting, reconnecting
        public const double TrustAfter = 10;         // an answer counts as proof this long after a network / VPN change
        public const double GapSeconds = 8;          // a hole between two seconds this long = asleep / stopped
        public const double JoinMinutes = 30;        // still silent after a hole of up to this long = the same outage
        public const double VpnChangeSeconds = 15;   // the VPN changed this soon after the silence began: that was the change, not an outage
        public const double TrafficKBps = 100;       // data still arriving, with one address to ask = can't tell
        public const int SpellWindow = 60, SpellLost = 6; public const double SpellPct = 10, SpellOverPct = 5;
        public const int KeepDays = 120, KeepOutages = 5000, KeepSpells = 2000;

        class Sec { public DateTime From, To; public double Dt; public int ROk, RLost, SOk, SLost; public bool Lost; }

        readonly object gate = new object();
        readonly List<OutageRow> rows = new List<OutageRow>();
        readonly SortedDictionary<DateTime, OutageDay> days = new SortedDictionary<DateTime, OutageDay>();
        public DateTime? Began;                      // when the log began (UTC)
        public Func<DateTime, DateTime> ToLocal = u => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(u, DateTimeKind.Utc), TimeZoneInfo.Local);
        public Action<OutageRow> Ended;              // an outage is over (the Timeline)
        public Action Changed;                       // worth saving now: an outage opened, went on for a minute, or ended

        DateTime? last; DateTime settleUntil, keyAt, lastEvidence, lastSaveAsk; string key; bool trusted, routerKnown, needSettle = true, okSinceSettle;
        OutageRow open, carry;                       // carry: an outage that was going when watching stopped
        int okRun; DateTime recoverAt; double recoverSecs;
        readonly List<Sec> pending = new List<Sec>(); readonly List<Sec> window = new List<Sec>(); readonly Queue<bool> busy = new Queue<bool>();
        OutageRow spell; int spellSentAll, spellROk, spellRLost;
        List<OutageRow> undoRows; List<OutageDay> undoDays; DateTime? undoBegan;

        // ================================================================ once a second
        public void Step(OutageInput i)
        {
            var ended = new List<OutageRow>(); bool save;
            lock (gate) save = StepIn(i, ended);
            foreach (var r in ended) { var h = Ended; if (h != null) try { h(r); } catch { } }
            if (save || ended.Count > 0) { var c = Changed; if (c != null) try { c(); } catch { } }
        }
        // the public target is silent (the engine then asks the other address)
        public bool Silent { get { lock (gate) return open != null || pending.Count >= 3; } }
        public OutageRow Current { get { lock (gate) return open; } }

        bool StepIn(OutageInput i, List<OutageRow> ended)
        {
            var now = i.Utc; if (spell == null) linkNow = i.Link;
            if (!i.On) { Pause(ended); DropCarry(ended); last = null; key = null; trusted = false; return false; }
            if (!Began.HasValue) Began = now;
            double dt = last.HasValue ? (now - last.Value).TotalSeconds : 0; bool hole = !last.HasValue || dt < 0 || dt > GapSeconds;
            last = now;
            if (carry != null && (now < carry.End || (now - carry.End).TotalMinutes > JoinMinutes)) DropCarry(ended);
            if (hole)
            {
                // asleep, stopped, or the clock was set: nothing is counted, and answers from before the hole prove nothing
                ForgetShort(now); Pause(ended); if (carry != null && now < carry.End) DropCarry(ended);
                needSettle = true; lastEvidence = now; if (key == null) { key = i.Key; keyAt = now; } return false;
            }
            if (!i.LinkUp) { ForgetShort(now); Pause(ended); needSettle = true; Day(now).NoLink += dt; return false; }
            if (key == null) { key = i.Key; keyAt = now; }
            if (key != i.Key)
            {
                // another network, a VPN that came or went, or another address to ping
                ForgetShort(now); Pause(ended); DropCarry(ended); key = i.Key; keyAt = now; trusted = false; routerKnown = false; needSettle = true;
                Day(now).Unclear += dt; lastEvidence = now; return false;
            }
            if (!i.HaveTarget) { Pause(ended); needSettle = true; Day(now).Unclear += dt; return false; }
            // (after a pause a VPN may have come up anew without a word: the internet has to answer through it again)
            if (needSettle && i.VpnOn) { trusted = false; keyAt = now; }
            if (needSettle) { needSettle = false; settleUntil = now.AddSeconds(SettleSeconds - dt); okSinceSettle = false; lastEvidence = now; }
            if (carry != null && (i.VpnOn || carry.Link != i.Link)) DropCarry(ended);
            busy.Enqueue(i.DownKBps >= TrafficKBps); while (busy.Count > (int)OutageAfter) busy.Dequeue();

            bool ok = i.MainOk > 0 || i.OtherOk, lost = !ok && i.MainLost > 0;
            if (i.RouterOk > 0) routerKnown = true;
            if (ok || lost) lastEvidence = now;
            else if ((now - lastEvidence).TotalSeconds > 5) { Pause(ended); Day(now).Unclear += dt; return false; }   // nothing was pinged

            if (ok) return Answered(i, now, dt, ended);
            if (!lost)
            {
                // no ping came back in this second: it belongs to whatever was going on
                if (open != null) { if (okRun > 0) recoverSecs += dt; else Down(open, now, dt, i); }
                else if (pending.Count > 0) pending.Add(SecOf(i, now, dt, false));
                else if (okSinceSettle) Up(now, dt); else Day(now).Unclear += dt;
                return false;
            }
            return Silence(i, now, dt, ended);
        }

        bool Answered(OutageInput i, DateTime now, double dt, List<OutageRow> ended)
        {
            settleUntil = DateTime.MinValue; okSinceSettle = true;
            if ((now - keyAt).TotalSeconds >= TrustAfter) trusted = true;
            if (open != null)
            {
                // over after three answered seconds in a row - a single stray answer doesn't split an outage in two
                if (okRun++ == 0) { recoverAt = now.AddSeconds(-dt); recoverSecs = 0; }
                recoverSecs += dt;
                if (okRun < 3) return false;
                var o = open; open = null; okRun = 0; o.Open = false; o.EndSeen = true; o.End = recoverAt; Up(now, recoverSecs); recoverSecs = 0;
                window.Clear(); ended.Add(o); return true;
            }
            if (carry != null) DropCarry(ended);   // it came back while nobody was watching
            // a few lost seconds before this answer: watched and up; they're loss only when it was the same address that came back
            foreach (var p in pending) { Up(p.To, p.Dt); if (!i.VpnOn && i.MainOk > 0 && p.Lost) Feed(p); }
            pending.Clear();
            Up(now, dt);
            if (i.VpnOn) return false;             // loss inside a tunnel says nothing about the line
            Feed(SecOf(i, now, dt, false));
            return false;
        }

        bool Silence(OutageInput i, DateTime now, double dt, List<OutageRow> ended)
        {
            if (i.VpnBusy || now < settleUntil || (!trusted && carry == null && open == null)) { Unclear(); Day(now).Unclear += dt; return false; }
            bool cantTell = !i.OtherSilent && busy.Count(b => b) * 2 > busy.Count;
            if (open != null)
            {
                if (cantTell && open.Targets < 2) { Pause(ended); Day(now).Unclear += dt; return false; }
                if (okRun > 0) { okRun = 0; Down(open, now, recoverSecs, null); recoverSecs = 0; }
                Down(open, now, dt, i); if (i.OtherSilent) open.Targets = 2;
                if ((now - lastSaveAsk).TotalSeconds >= 60) { lastSaveAsk = now; return true; }
                return false;
            }
            var s = SecOf(i, now, dt, true); pending.Add(s); if (i.OtherSilent) pendingOther = true;
            if (pending.Sum(p => p.Dt) < OutageAfter - 0.001) return false;
            if (cantTell && !pendingOther) { while (pending.Count > 0 && pending.Sum(p => p.Dt) >= OutageAfter - 0.001) { Day(pending[0].To).Unclear += pending[0].Dt; pending.RemoveAt(0); } okSinceSettle = false; return false; }

            // ---- a full outage
            EndSpell(); window.Clear();
            var from = pending[0].From;
            if (carry != null) { open = carry; carry = null; open.HiddenSeconds += Math.Max(0, (from - open.End).TotalSeconds); if (!routerKnown && open.Where != OutageWhere.Unknown) routerKnown = true; }
            else { open = new OutageRow { Start = from, End = from, StartSeen = okSinceSettle, Link = i.Link, Vpn = i.VpnOn }; parts.Clear(); partsDown = false; rows.Add(open); Cap(); }
            open.Open = true; open.EndSeen = false; okRun = 0; if (pendingOther) open.Targets = 2;
            foreach (var p in pending) Down(open, p.To, p.Dt, new OutageInput { RouterOk = p.ROk, RouterLost = p.RLost, ServerOk = p.SOk, ServerLost = p.SLost });
            pending.Clear(); pendingOther = false; lastSaveAsk = now;
            return true;
        }
        bool pendingOther;

        static Sec SecOf(OutageInput i, DateTime now, double dt, bool lost) { return new Sec { From = now.AddSeconds(-dt), To = now, Dt = dt, ROk = i.RouterOk, RLost = i.RouterLost, SOk = i.ServerOk, SLost = i.ServerLost, Lost = lost }; }
        void Down(OutageRow o, DateTime now, double dt, OutageInput i)
        {
            o.Seconds += dt; o.End = now; var d = ToLocal(now);
            if (i != null) { o.RouterOk += i.RouterOk; o.RouterLost += i.RouterLost; if (o.Vpn) { o.ServerOk += i.ServerOk; o.ServerLost += i.ServerLost; } }
            if (o.Vpn)
            {
                // the VPN's own server answering (4 times out of 5 or better) = the line worked; else the router decides, like always
                int asked = o.ServerOk + o.ServerLost;
                o.Where = asked > 0 && o.ServerOk * 5 >= asked * 4 ? OutageWhere.VpnTrouble : routerKnown && o.RouterLost > o.RouterOk ? OutageWhere.Home : OutageWhere.Vpn;
                var h = d.Date.AddHours(d.Hour); double had; parts.TryGetValue(h, out had); parts[h] = had + dt; Book(h, dt, partsDown);
                bool down = o.Where == OutageWhere.Home; if (down != partsDown) { foreach (var p in parts) { Book(p.Key, -p.Value, partsDown); Book(p.Key, p.Value, down); } partsDown = down; }
                return;
            }
            Day(now).Down[d.Hour] += dt;
            o.Where = !routerKnown || o.RouterOk + o.RouterLost == 0 ? OutageWhere.Unknown : o.RouterOk >= o.RouterLost ? OutageWhere.Line : OutageWhere.Home;
        }
        // a silence behind a VPN is time down only while it looks like home trouble; its hours move when that changes
        readonly Dictionary<DateTime, double> parts = new Dictionary<DateTime, double>(); bool partsDown;
        void Book(DateTime hour, double dt, bool down)
        {
            OutageDay o; if (!days.TryGetValue(hour.Date, out o)) { o = new OutageDay { Date = hour.Date }; days[hour.Date] = o; Trim(); }
            if (down) o.Down[hour.Hour] = Math.Max(0, o.Down[hour.Hour] + dt); else o.Vpn = Math.Max(0, o.Vpn + dt);
        }
        // the VPN dropped, reconnected or switched just after the silence began: the change made the silence - no row
        void ForgetShort(DateTime now)
        {
            if (open == null || !open.Vpn || open.Seconds >= VpnChangeSeconds) return;
            foreach (var p in parts) Book(p.Key, -p.Value, partsDown);
            Day(open.End).Unclear += open.Seconds + recoverSecs; rows.Remove(open); parts.Clear(); open = null; okRun = 0; recoverSecs = 0;
        }
        void Up(DateTime utc, double dt) { Day(utc).Up[ToLocal(utc).Hour] += dt; }
        OutageDay Day(DateTime utc)
        {
            var d = ToLocal(utc).Date; OutageDay o;
            if (!days.TryGetValue(d, out o)) { o = new OutageDay { Date = d }; days[d] = o; Trim(); }
            return o;
        }
        void Unclear() { foreach (var p in pending) Day(p.To).Unclear += p.Dt; pending.Clear(); pendingOther = false; }
        // watching stops (asleep, no link, a VPN...): an outage that was going waits - it goes on if it's still silent afterwards
        // (not behind a VPN: whether it's still the same tunnel afterwards can't be known - that row ends here, its end not seen)
        void Pause(List<OutageRow> ended)
        {
            Unclear(); EndSpell(); window.Clear(); busy.Clear();
            if (open != null) { if (okRun > 0) { Up(last ?? open.End, recoverSecs); recoverSecs = 0; } if (open.Vpn) { open.Open = false; open.EndSeen = false; if (ended != null) ended.Add(open); } else carry = open; open = null; }
            okRun = 0; okSinceSettle = false;
        }
        void DropCarry(List<OutageRow> ended) { if (carry == null) return; var o = carry; carry = null; o.Open = false; o.EndSeen = false; ended.Add(o); }

        // ---------------- bad spells: 10% or more lost (at least 6 pings) within a minute; over when a minute is under 5%
        void Feed(Sec s)
        {
            window.Add(s); while (window.Count > 0 && (s.To - window[0].To).TotalSeconds >= SpellWindow) window.RemoveAt(0);
            int lost = window.Count(x => x.Lost), n = window.Count;
            if (spell != null)
            {
                spellSentAll++; spellROk += s.ROk; spellRLost += s.RLost;
                if (s.Lost) { spell.Lost++; spell.End = s.To; spell.Sent = spellSentAll; spell.RouterOk = spellROk; spell.RouterLost = spellRLost; }
                else if (lost * 100.0 < SpellOverPct * n) EndSpell();
                return;
            }
            if (n < 20 || lost < SpellLost || lost * 100.0 < SpellPct * n) return;
            var first = window.FindIndex(x => x.Lost); var end = window.FindLastIndex(x => x.Lost); var part = window.GetRange(first, end - first + 1);
            spell = new OutageRow { Spell = true, Start = part[0].From, End = part[part.Count - 1].To, Sent = part.Count, Lost = lost, RouterOk = part.Sum(x => x.ROk), RouterLost = part.Sum(x => x.RLost), Link = linkNow };
            spellSentAll = window.Count - first; spellROk = window.Skip(first).Sum(x => x.ROk); spellRLost = window.Skip(first).Sum(x => x.RLost);
        }
        string linkNow = Kinds.Other;
        void EndSpell()
        {
            if (spell == null) return;
            var s = spell; spell = null; s.Seconds = Math.Max(1, (s.End - s.Start).TotalSeconds);
            int r = s.RouterOk + s.RouterLost;
            s.Where = !routerKnown || r == 0 ? OutageWhere.Unknown : 100.0 * s.RouterLost / r >= s.LossPct / 2 ? OutageWhere.Home : OutageWhere.Line;
            rows.Add(s); Cap(); window.Clear();
        }

        // ================================================================ bounded: the newest 120 days with anything in them (never by
        // the clock - a PC that wakes up in the wrong year must not empty the log)
        void Trim()
        {
            if (days.Count <= KeepDays) return;
            while (days.Count > KeepDays) days.Remove(days.Keys.First());
            var cut = days.Keys.First(); rows.RemoveAll(r => !r.Open && ToLocal(r.End) < cut);
        }
        void Cap() { CapOf(true, KeepSpells); CapOf(false, KeepOutages); }
        void CapOf(bool spells, int max)
        {
            int over = rows.Count(r => r.Spell == spells) - max; if (over <= 0) return;
            foreach (var r in rows.Where(r => r.Spell == spells && !r.Open).OrderBy(r => r.Start).Take(over).ToList()) rows.Remove(r);
        }

        public List<OutageRow> Rows() { lock (gate) return rows.OrderBy(r => r.Start).ToList(); }
        public bool Empty { get { lock (gate) return rows.Count == 0 && days.Count == 0; } }
        public void Clear(DateTime nowUtc)
        {
            lock (gate)
            {
                Pause(null); if (carry != null) { carry.Open = false; carry.EndSeen = false; carry = null; }
                undoRows = rows.ToList(); undoDays = days.Values.ToList(); undoBegan = Began;
                rows.Clear(); days.Clear(); Began = nowUtc; needSettle = true;
            }
        }
        public bool CanUndo { get { lock (gate) return undoRows != null; } }
        public void Undo()
        {
            lock (gate)
            {
                if (undoRows == null) return;
                rows.InsertRange(0, undoRows);
                foreach (var d in undoDays)
                {
                    OutageDay n; if (!days.TryGetValue(d.Date, out n)) { days[d.Date] = d; continue; }
                    for (int h = 0; h < 24; h++) { n.Up[h] += d.Up[h]; n.Down[h] += d.Down[h]; } n.NoLink += d.NoLink; n.Vpn += d.Vpn; n.Unclear += d.Unclear;
                }
                Began = undoBegan; undoRows = null; undoDays = null; Trim(); Cap();
            }
        }
        // made-up data (--snap, tests)
        public void Seed(DateTime beganUtc, IEnumerable<OutageDay> ds, IEnumerable<OutageRow> rs) { lock (gate) { Began = beganUtc; days.Clear(); rows.Clear(); foreach (var d in ds) days[d.Date] = d; rows.AddRange(rs); Trim(); Cap(); } }

        // ================================================================ the file (one file, written whole and swapped in)
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture; const string TimeFormat = "yyyy-MM-ddTHH:mm:ss";
        public const string Header = "# Hallow Net outage log - times are UTC, days are local, lengths in seconds";
        static string N(double v) { return Math.Round(v).ToString("0", Inv); }
        static string T(DateTime t) { return t.ToString(TimeFormat, Inv); }
        static bool P(string s, out DateTime t) { return DateTime.TryParseExact(s, TimeFormat, Inv, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out t); }
        static bool Num(string s, out double v) { return double.TryParse(s, NumberStyles.AllowDecimalPoint, Inv, out v) && v >= 0 && v < 1e10; }
        static bool Int(string s, out int v) { return int.TryParse(s, NumberStyles.None, Inv, out v); }
        public static string Line(OutageRow r)
        {
            return string.Join(",", new[] { r.Spell ? "spell" : "outage", T(r.Start), T(r.End), N(r.Seconds), N(r.HiddenSeconds), r.Where, r.Link, r.Targets.ToString(Inv), r.StartSeen ? "1" : "0", r.EndSeen ? "1" : "0", r.Open ? "1" : "0", r.RouterOk.ToString(Inv), r.RouterLost.ToString(Inv), r.Sent.ToString(Inv), r.Lost.ToString(Inv), r.Vpn ? "1" : "0", r.ServerOk.ToString(Inv), r.ServerLost.ToString(Inv) });
        }
        public static OutageRow ParseRow(string line)
        {
            var p = (line ?? "").Split(','); if (p.Length != 18 || (p[0] != "outage" && p[0] != "spell")) return null;
            var r = new OutageRow { Spell = p[0] == "spell" }; DateTime a, b; double s, h; int tg, ro, rl, se, lo, so, sl;
            if (!P(p[1], out a) || !P(p[2], out b) || b < a || !Num(p[3], out s) || !Num(p[4], out h) || !Int(p[7], out tg) || !Int(p[11], out ro) || !Int(p[12], out rl) || !Int(p[13], out se) || !Int(p[14], out lo) || !Int(p[16], out so) || !Int(p[17], out sl)) return null;
            r.Start = a; r.End = b; r.Seconds = Math.Min(s, (b - a).TotalSeconds + 2); r.HiddenSeconds = h; r.Targets = Math.Max(1, Math.Min(2, tg)); r.RouterOk = ro; r.RouterLost = rl; r.Sent = se; r.Lost = Math.Min(lo, se);
            r.Vpn = p[15] == "1"; r.ServerOk = so; r.ServerLost = sl;
            r.Where = r.Vpn && !r.Spell ? (p[5] == OutageWhere.Home || p[5] == OutageWhere.VpnTrouble ? p[5] : OutageWhere.Vpn) : p[5] == OutageWhere.Line || p[5] == OutageWhere.Home ? p[5] : OutageWhere.Unknown;
            r.Link = p[6] == Kinds.WiFi || p[6] == Kinds.Ethernet || p[6] == Kinds.Cellular ? p[6] : Kinds.Other;
            r.StartSeen = p[8] == "1"; r.EndSeen = p[9] == "1"; r.Open = p[10] == "1" && !r.Spell;
            return r;
        }
        static string Line(OutageDay d) { return "day," + d.Date.ToString("yyyy-MM-dd", Inv) + "," + N(d.NoLink) + "," + N(d.Unclear) + "," + N(d.Vpn) + "," + string.Join(" ", d.Up.Select(N)) + "," + string.Join(" ", d.Down.Select(N)); }
        static OutageDay ParseDay(string line)
        {
            var p = line.Split(','); DateTime t; double a, b, v;
            if (p.Length != 7 || !DateTime.TryParseExact(p[1], "yyyy-MM-dd", Inv, DateTimeStyles.None, out t) || !Num(p[2], out a) || !Num(p[3], out b) || !Num(p[4], out v)) return null;
            var u = p[5].Split(' '); var w = p[6].Split(' '); if (u.Length != 24 || w.Length != 24) return null;
            var d = new OutageDay { Date = t, NoLink = a, Unclear = b, Vpn = v };
            for (int i = 0; i < 24; i++) { double x, y; if (!Num(u[i], out x) || !Num(w[i], out y)) return null; d.Up[i] = Math.Min(x, 7300); d.Down[i] = Math.Min(y, 7300); }   // 2 hours: the hour that comes twice in autumn
            return d;
        }
        readonly object fileGate = new object(); bool loadFailed;
        public bool Save(string path)
        {
            lock (fileGate)
                try
                {
                    var sb = new StringBuilder(); sb.AppendLine(Header);
                    lock (gate)
                    {
                        if (Began.HasValue) sb.Append("began,").AppendLine(T(Began.Value));
                        foreach (var d in days.Values) sb.AppendLine(Line(d));
                        foreach (var r in rows) sb.AppendLine(Line(r));
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    if (loadFailed && File.Exists(path)) { File.Copy(path, path + ".old", true); loadFailed = false; }   // couldn't be read at start: keep it
                    var tmp = path + ".tmp"; File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                    if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
                    return true;
                }
                catch { return false; }
        }
        public void Load(string path)
        {
            string[] lines;
            try { if (!File.Exists(path)) return; lines = File.ReadAllLines(path); } catch { loadFailed = true; return; }
            lock (gate)
            {
                rows.Clear(); days.Clear(); open = null; carry = null; Began = null;
                foreach (var l in lines)
                {
                    DateTime t;
                    if (l.StartsWith("began,") && P(l.Substring(6), out t)) Began = t;
                    else if (l.StartsWith("day,")) { var d = ParseDay(l); if (d != null) days[d.Date] = d; }
                    else { var r = ParseRow(l); if (r != null) rows.Add(r); }
                }
                // an outage that was going when the app stopped: it waits for the first look at the network
                // (behind a VPN it can't be known whether it's the same connection: that one ends there)
                foreach (var r in rows.Where(r => r.Open && r.Vpn)) { r.Open = false; r.EndSeen = false; }
                foreach (var r in rows.Where(r => r.Open).OrderBy(r => r.Start)) { if (carry != null) { carry.Open = false; carry.EndSeen = false; } carry = r; r.EndSeen = false; }
                if (!Began.HasValue && days.Count > 0) Began = days.Keys.First().ToUniversalTime();
                Trim(); Cap();
            }
        }

        // ================================================================ the last 7 / 30 / 90 days
        public OutageSummary Summary(int dayCount, DateTime nowUtc)
        {
            var s = new OutageSummary { DayCount = dayCount, NowUtc = nowUtc, ToLocal = ToLocal };
            lock (gate)
            {
                var today = ToLocal(nowUtc).Date; var from = today.AddDays(1 - dayCount);
                var fromUtc = ToUtc(from); if (Began.HasValue && Began.Value > fromUtc) { s.LogStartsInside = true; fromUtc = Began.Value; } else if (!Began.HasValue) { fromUtc = nowUtc; s.LogStartsInside = true; }
                s.FromUtc = fromUtc > nowUtc ? nowUtc : fromUtc;
                for (int i = 0; i < dayCount; i++)
                {
                    var date = from.AddDays(i); OutageDay d; days.TryGetValue(date, out d);
                    s.Days.Add(new OutageDayView { Date = date, Up = d == null ? 0 : d.UpSeconds, Down = d == null ? 0 : d.DownSeconds });
                    if (d == null) continue;
                    s.Up += d.UpSeconds; s.Down += d.DownSeconds; s.NoLink += d.NoLink; s.Unclear += d.Unclear; s.Vpn += d.Vpn;
                    for (int h = 0; h < 24; h++) s.HourWatched[h] += d.Up[h] + d.Down[h];
                }
                foreach (var r in rows.Where(r => r.Start <= nowUtc && ToLocal(r.End) >= from).OrderBy(r => r.Start)) s.Add(Copy(r), from);
            }
            return s;
        }
        static OutageRow Copy(OutageRow r)
        {
            return new OutageRow { Start = r.Start, End = r.End, Spell = r.Spell, Seconds = r.Seconds, HiddenSeconds = r.HiddenSeconds, StartSeen = r.StartSeen, EndSeen = r.EndSeen, Open = r.Open, Where = r.Where, Link = r.Link, Targets = r.Targets, RouterOk = r.RouterOk, RouterLost = r.RouterLost, Sent = r.Sent, Lost = r.Lost, Vpn = r.Vpn, ServerOk = r.ServerOk, ServerLost = r.ServerLost };
        }
        // a local midnight in UTC, the same way ToLocal goes (tests bring their own time zone)
        DateTime ToUtc(DateTime local)
        {
            var guess = DateTime.SpecifyKind(local, DateTimeKind.Utc);
            for (int k = 0; k < 2; k++) guess = guess - (ToLocal(guess) - DateTime.SpecifyKind(local, DateTimeKind.Unspecified));
            return guess;
        }
    }

    public class OutageDayView { public DateTime Date; public double Up, Down; public int Outages, Spells, Behind; public bool Watched { get { return Up + Down >= 60; } } }

    public class OutageSummary
    {
        public int DayCount; public DateTime NowUtc, FromUtc; public bool LogStartsInside; public Func<DateTime, DateTime> ToLocal;
        public readonly List<OutageRow> Outages = new List<OutageRow>(), Spells = new List<OutageRow>();   // oldest first
        public readonly List<OutageRow> Behind = new List<OutageRow>(); public double Vpn, BehindTotal;     // silent behind a VPN: in no other number
        public readonly List<OutageDayView> Days = new List<OutageDayView>();
        public double Up, Down, NoLink, Unclear, DownTotal, SpellTotal; public OutageRow Longest; public double LongestSeconds;
        public int LineCount, HomeCount, UnknownCount; public double LineSeconds, HomeSeconds, UnknownSeconds;
        public readonly int[] HourStarts = new int[24]; public readonly double[] HourWatched = new double[24];
        public double Watched { get { return Up + Down; } }
        public double Span { get { return Math.Max(0, (NowUtc - FromUtc).TotalSeconds); } }
        public double NotWatched { get { return Math.Max(0, Span - Watched - NoLink - Unclear - Vpn); } }
        public double OnlinePct { get { return Watched <= 0 ? double.NaN : 100.0 * Up / Watched; } }

        internal void Add(OutageRow r, DateTime from)
        {
            var a = ToLocal(r.Start); var b = ToLocal(r.End);
            double part = a >= from || r.End <= r.Start ? 1 : (b - from).TotalSeconds / (r.End - r.Start).TotalSeconds, sec = r.Seconds * Math.Max(0, Math.Min(1, part));
            var day = Days.FirstOrDefault(d => d.Date == (a < from ? from : a.Date));
            if (r.Spell) { Spells.Add(r); SpellTotal += sec; if (day != null) day.Spells++; return; }
            if (r.Behind) { Behind.Add(r); BehindTotal += sec; if (day != null) day.Behind++; return; }
            Outages.Add(r); DownTotal += sec; if (day != null) day.Outages++;
            if (sec > LongestSeconds) { LongestSeconds = sec; Longest = r; }
            if (r.Where == OutageWhere.Line) { LineCount++; LineSeconds += sec; } else if (r.Where == OutageWhere.Home) { HomeCount++; HomeSeconds += sec; } else { UnknownCount++; UnknownSeconds += sec; }
            if (r.StartSeen) HourStarts[a.Hour]++;
        }

        // the time of day drops cluster at: three hours in a row with at least half of the drops, and at least twice what the watched
        // time in those hours alone would explain (a PC that's only on in the evening only sees evening drops)
        public string Cluster()
        {
            int n = HourStarts.Sum(); if (n < 4) return n == 0 ? null : "Too few drops to see a pattern in the time of day.";
            int best = -1, most = 0;
            for (int h = 0; h < 24; h++) { int k = HourStarts[h] + HourStarts[(h + 1) % 24] + HourStarts[(h + 2) % 24]; if (k > most || (k == most && best >= 0 && HourStarts[(h + 1) % 24] > HourStarts[(best + 1) % 24])) { most = k; best = h; } }
            double all = HourWatched.Sum(), there = HourWatched[best] + HourWatched[(best + 1) % 24] + HourWatched[(best + 2) % 24];
            if (most * 2 < n) return "The drops are spread over the day.";
            var where = most + " of " + n + " started between " + best.ToString("00") + ":00 and " + ((best + 3) % 24).ToString("00") + ":00";
            if (all <= 0 || (double)most / n < 2 * there / all) return where + " - but that's also when most of the watching happened, so it may not mean anything.";
            return where + ".";
        }
    }

    // ==================================================================== words and the report for the provider
    public static class OutageReport
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public static string Length(double seconds)
        {
            long s = (long)Math.Round(Math.Max(0, seconds));
            if (s < 60) return s + " s";
            if (s < 3600) return s / 60 + " min" + (s % 60 > 0 ? " " + s % 60 + " s" : "");
            return s / 3600 + " h" + (s % 3600 >= 60 ? " " + s % 3600 / 60 + " min" : "");
        }
        public static string Length(OutageRow r) { return (r.AtLeast ? "at least " : "") + Length(r.Seconds); }
        // never rounded up to 100 when something was down
        public static string Pct(double pct)
        {
            if (double.IsNaN(pct)) return "-";
            return pct >= 100 ? "100%" : (Math.Floor(pct * 100 + 1e-9) / 100).ToString("0.##", Inv) + "%";
        }
        public static string Where(string w) { return w == OutageWhere.Line ? "Past the router" : w == OutageWhere.Home ? "At home" : w == OutageWhere.Vpn ? "Behind the VPN" : w == OutageWhere.VpnTrouble ? "VPN trouble" : "Not known"; }
        public static string Offset(OutageSummary s, DateTime utc) { var o = s.ToLocal(utc) - DateTime.SpecifyKind(utc, DateTimeKind.Unspecified); return "UTC" + (o < TimeSpan.Zero ? "-" : "+") + o.ToString(@"hh\:mm", Inv); }
        static string At(OutageSummary s, DateTime utc) { return s.ToLocal(utc).ToString("yyyy-MM-dd HH:mm:ss", Inv); }
        public static string Note(OutageRow r)
        {
            var l = new List<string>();
            if (r.Open) l.Add("still going when last looked");
            else if (!r.EndSeen) l.Add("the end was not seen");
            if (!r.StartSeen) l.Add("the start was not seen");
            if (r.HiddenSeconds >= 1) l.Add(Length(r.HiddenSeconds) + " in the middle not watched");
            if (r.Where == OutageWhere.VpnTrouble) l.Insert(0, "the VPN's server still answered, so the line worked");
            else if (r.Where == OutageWhere.Vpn) l.Insert(0, "your line or the VPN server - can't tell which" + (r.ServerLost > 0 && r.ServerOk == 0 ? " (the server was silent too)" : ""));
            else if (r.Vpn) l.Add("a VPN was connected");
            return string.Join("; ", l);
        }

        public const string BehindWhy = "With a VPN connected everything goes through the VPN's server, so silence can be the line or that server. These are in no total, not in \"past the router\" and not in the online share.";
        public const string Method = "One PC pinged its own router and a public address on the internet once a second while Hallow Net ran. An outage is 10 seconds or more in which nothing on the internet answered; it ends when answers come back for 3 seconds. If the router still answered, the break was past the router (the modem or the provider's line); if the router was silent too, it was at home. While the address was silent a second public address was asked too, where one was available - the list says how many were silent. A bad spell is 10% or more of the pings lost within a minute, without a full outage. Not counted as outages: time the PC was off or asleep, had no network connection (cable out, Wi-Fi off, or a router without power), and the first 30 seconds after waking or reconnecting. Silence while a VPN was connected is listed apart and is in none of the totals, unless the router was silent too (then it was at home). A single PC can't prove where past the router a break was.";

        public static string Text(OutageSummary s)
        {
            var sb = new StringBuilder(); Action<string> line = t => sb.Append(t).Append('\n');
            line("INTERNET OUTAGE REPORT");
            line("Period: " + At(s, s.FromUtc) + " to " + At(s, s.NowUtc) + " (the last " + s.DayCount + " days" + (s.LogStartsInside ? "; the log began in this period" : "") + ")");
            line("Times are local: " + Offset(s, s.NowUtc) + " today; each line has its own offset.");
            line("Made with Hallow Net " + Program.Version + ". No addresses and no network names are in this report.");
            line("");
            line("SUMMARY");
            line("  Outages: " + s.Outages.Count + ", " + Length(s.DownTotal) + " in total" + (s.Longest == null ? "" : ", the longest " + Length(s.LongestSeconds) + " (" + At(s, s.Longest.Start) + ")"));
            line("    past the router (modem or provider's line): " + s.LineCount + ", " + Length(s.LineSeconds));
            line("    at home (the router was silent too): " + s.HomeCount + ", " + Length(s.HomeSeconds));
            if (s.UnknownCount > 0) line("    not known (this router doesn't answer pings): " + s.UnknownCount + ", " + Length(s.UnknownSeconds));
            line("  Bad spells (heavy packet loss, no full outage): " + s.Spells.Count + ", " + Length(s.SpellTotal) + " in total");
            line("  Online: " + (s.Watched <= 0 ? "nothing was watched" : Pct(s.OnlinePct) + " of the watched time"));
            var cl = s.Cluster(); if (cl != null) line("  Time of day: " + cl);
            line("");
            line("WATCHED TIME");
            line("  Watched: " + Length(s.Watched) + " of " + Length(s.Span));
            line("  Not watched (PC off or asleep, or the program not running): " + Length(s.NotWatched));
            line("  No network connection on the PC (not counted as an outage): " + Length(s.NoLink));
            line("  Couldn't tell (just connected, a VPN connecting or dropping, nothing to compare with): " + Length(s.Unclear));
            if (s.Vpn >= 1) line("  Silent behind a VPN (listed apart, not counted): " + Length(s.Vpn));
            line("");
            line("OUTAGES");
            if (s.Outages.Count == 0) line("  None in the watched time.");
            foreach (var r in s.Outages)
                line("  " + At(s, r.Start) + " " + Offset(s, r.Start) + "  to  " + At(s, r.End) + " " + Offset(s, r.End) + "  " + Length(r) + "  " + Where(r.Where).ToLowerInvariant() + ", " + r.Targets + (r.Targets == 1 ? " address silent" : " addresses silent") + LinkWord(r.Link) + (Note(r) == "" ? "" : " (" + Note(r) + ")"));
            line("");
            line("BAD SPELLS");
            if (s.Spells.Count == 0) line("  None in the watched time.");
            foreach (var r in s.Spells)
                line("  " + At(s, r.Start) + " " + Offset(s, r.Start) + "  " + Length(r) + "  " + Math.Round(r.LossPct).ToString(Inv) + "% of pings lost, " + Where(r.Where).ToLowerInvariant() + LinkWord(r.Link));
            line("");
            if (s.Behind.Count > 0)
            {
                line("SILENT BEHIND A VPN (NOT COUNTED ABOVE)");
                line("  " + BehindWhy);
                foreach (var r in s.Behind)
                    line("  " + At(s, r.Start) + " " + Offset(s, r.Start) + "  to  " + At(s, r.End) + " " + Offset(s, r.End) + "  " + Length(r) + "  " + Where(r.Where) + " (" + Note(r) + ")");
                line("");
            }
            line("HOW IT WAS MEASURED");
            line("  " + Method);
            return sb.ToString();
        }
        static string LinkWord(string k) { return k == Kinds.WiFi ? ", PC on Wi-Fi" : k == Kinds.Ethernet ? ", PC on a cable" : ""; }

        static string Q(string t) { return t.IndexOfAny(new[] { ',', '"', '\n' }) < 0 ? t : "\"" + t.Replace("\"", "\"\"") + "\""; }
        public const string CsvHeader = "type,start,end,time_zone,seconds,where,addresses_silent,loss_percent,pc_connection,watched_seconds,note";
        public static string Csv(OutageSummary s)
        {
            var sb = new StringBuilder(); sb.Append(CsvHeader).Append('\n');
            Action<string[]> line = c => sb.Append(string.Join(",", c.Select(Q))).Append('\n');
            Func<double, string> n = v => Math.Round(v).ToString("0", Inv);
            foreach (var r in s.Outages.Concat(s.Spells).Concat(s.Behind).OrderBy(r => r.Start))
                line(new[] { r.Spell ? "bad spell" : r.Behind ? "silent behind vpn" : "outage", At(s, r.Start), At(s, r.End), Offset(s, r.Start), n(r.Seconds), Where(r.Where).ToLowerInvariant(), r.Spell ? "" : r.Targets.ToString(Inv), r.Spell ? n(r.LossPct) : "", r.Link == Kinds.Other ? "" : r.Link, "", Note(r) });
            foreach (var d in s.Days.Where(d => d.Date.AddDays(1) > s.ToLocal(s.FromUtc)))
                line(new[] { "day", d.Date.ToString("yyyy-MM-dd", Inv), "", "", n(d.Down), "", "", "", "", n(d.Up + d.Down), "" });
            line(new[] { "method", "", "", "", "", "", "", "", "", "", Method });
            return sb.ToString();
        }
        public static string FileName(DateTime now, bool csv) { return "Internet outages " + now.ToString("yyyy-MM-dd HHmm", Inv) + (csv ? ".csv" : ".txt"); }
    }
}
