// Hallow Net 1.2 - upload speed limits per app, honestly. Windows has no per-app bandwidth control for normal users and Hallow Net
// installs no driver, so the only built-in way is a Windows QoS policy (New-NetQosPolicy) - and that needs administrator rights. So:
//  - nothing happens until you pick an app, read what it does and click "Limit uploads": then Windows' own permission prompt (UAC)
//    asks, and one hidden PowerShell command adds one policy named "Hallow Net - <app>.exe";
//  - it limits what the app SENDS (uploads). Windows can't slow an app's downloads without a driver - Hallow Net says so;
//  - it goes into Windows' ActiveStore: it ends by itself when Windows restarts (nothing is left behind), and Remove takes it away now.
// Hallow Net remembers which limits it added (settings.json) and forgets them after a restart. Test mode and --snap never elevate:
// a fake runner records the commands instead.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace HallowNet
{
    [DataContract]
    public class AppLimit
    {
        [DataMember] public string Exe;      // "OneDrive.exe" - the file name the policy matches
        [DataMember] public string Name;     // shown name
        [DataMember] public int KBps;        // upload cap
        [DataMember] public string SetAt;    // local time, "s" format
        [DataMember] public string BootAt;   // when Windows started (UTC, "s") - ActiveStore policies end with that boot
    }

    public interface IElevated { int Run(string script, out string error); }   // 0 = done, 1223 = you said no at the prompt, else failed

    // the real thing: powershell.exe through ShellExecute's "runas" verb - Windows shows its prompt, you answer
    public class RealElevated : IElevated
    {
        public int Run(string script, out string error)
        {
            error = null;
            var enc = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            var psi = new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand " + enc) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
            try
            {
                using (var p = Process.Start(psi))
                {
                    if (p == null) { error = "Windows didn't start PowerShell."; return 1; }
                    if (!p.WaitForExit(60000)) { error = "Windows didn't finish within a minute."; return 1; }
                    if (p.ExitCode != 0) error = "Windows refused the change (code " + p.ExitCode + ").";
                    return p.ExitCode;
                }
            }
            catch (Win32Exception e) { if (e.NativeErrorCode == 1223) return 1223; error = e.Message; return 1; }
            catch (Exception e) { error = e.Message; return 1; }
        }
    }
    // tests and --snap: records what would run, answers what it's told to
    public class FakeElevated : IElevated
    {
        public readonly List<string> Scripts = new List<string>();
        public int Answer;
        public int Run(string script, out string error) { lock (Scripts) Scripts.Add(script); error = Answer == 0 || Answer == 1223 ? null : "fake failure"; return Answer; }
    }

    public static class QosLimits
    {
        public static readonly int[] Choices = { 256, 512, 1024, 2048, 5120 };   // KB/s
        // Windows' own processes share one exe for many things (svchost hosts dozens of services) - a policy on them would slow down Windows
        static readonly HashSet<string> Never = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "svchost.exe", "system", "system.exe", "lsass.exe", "services.exe", "wininit.exe", "csrss.exe", "smss.exe", "winlogon.exe", "dwm.exe", "explorer.exe", "hallownet.exe", "searchhost.exe" };
        static readonly Regex ExeName = new Regex(@"^[A-Za-z0-9][A-Za-z0-9 ._()+-]{0,80}\.exe$", RegexOptions.IgnoreCase);

        // the exe file name a policy can match for this app, or null with the reason
        public static string ExeFor(string path, string name, out string why)
        {
            why = null;
            var exe = !string.IsNullOrEmpty(path) ? System.IO.Path.GetFileName(path) : null;
            if (exe == null) { why = "Windows doesn't say which program this is, so it can't be limited."; return null; }
            if (Never.Contains(exe) || Never.Contains(name ?? "")) { why = "This is part of Windows - limiting it would slow down Windows itself."; return null; }
            if (!ExeName.IsMatch(exe)) { why = "This program's file name can't be used in a Windows policy."; return null; }
            return exe;
        }
        public static bool Valid(string exe) { return exe != null && ExeName.IsMatch(exe) && !Never.Contains(exe); }
        public static string PolicyName(string exe) { return "Hallow Net - " + exe; }
        public static long Bits(int kbps) { return (long)kbps * 1024 * 8; }
        // what you see in the dialog (the exact command, without the error handling around it)
        public static string Command(string exe, int kbps)
        {
            return "New-NetQosPolicy -Name '" + PolicyName(exe) + "' -AppPathNameMatchCondition '" + exe + "' -ThrottleRateActionBitsPerSecond " + Bits(kbps).ToString(CultureInfo.InvariantCulture) + " -PolicyStore ActiveStore";
        }
        public static string AddScript(string exe, int kbps)
        {
            if (!Valid(exe)) throw new ArgumentException("exe");
            kbps = Math.Max(64, Math.Min(1024 * 1024, kbps));
            return "$ErrorActionPreference='Stop'; try { Remove-NetQosPolicy -Name '" + PolicyName(exe) + "' -PolicyStore ActiveStore -Confirm:$false -ErrorAction SilentlyContinue; " +
                Command(exe, kbps) + " | Out-Null; exit 0 } catch { exit 1 }";
        }
        public static string RemoveScript(IEnumerable<string> exes)
        {
            var l = exes.Where(Valid).ToList(); if (l.Count == 0) throw new ArgumentException("exes");
            var sb = new StringBuilder("$ErrorActionPreference='Stop'; try { ");
            foreach (var e in l) sb.Append("Remove-NetQosPolicy -Name '").Append(PolicyName(e)).Append("' -PolicyStore ActiveStore -Confirm:$false -ErrorAction SilentlyContinue; ");
            return sb.Append("exit 0 } catch { exit 1 }").ToString();
        }

        // when Windows started (UTC) - ActiveStore policies end with that boot
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
        public static Func<DateTime> BootTime = () => { try { return DateTime.UtcNow.AddMilliseconds(-(double)GetTickCount64()); } catch { return DateTime.MinValue; } };
        public static string BootStamp() { var b = BootTime(); return b == DateTime.MinValue ? null : b.ToString("s", CultureInfo.InvariantCulture); }
        // the limits that ended with a restart (a different boot time, more than 2 minutes apart)
        public static List<AppLimit> Ended(IEnumerable<AppLimit> limits)
        {
            var now = BootTime(); var r = new List<AppLimit>();
            foreach (var l in limits)
            {
                DateTime b;
                if (l.BootAt == null || !DateTime.TryParse(l.BootAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out b) || Math.Abs((b - now).TotalMinutes) > 2) r.Add(l);
            }
            return r;
        }
    }

    // "Limit what <app> sends?" - the explanation, the speed, the exact command, one accent button. Returns the KB/s, 0 = remove, -1 = cancel.
    public static class LimitDialog
    {
        public static Window Build(string appName, string exe, int current, Action<int> answer)
        {
            var w = new Window { Title = "Limit uploads", SizeToContent = SizeToContent.Height, Width = 500, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            Ui.Prepare(w);
            var sp = new StackPanel { Margin = new Thickness(24, 20, 24, 18) };
            sp.Children.Add(new TextBlock { Text = "Limit what " + appName + " sends?", FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap });
            sp.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Ui.Res("Muted"), LineHeight = 18, Text =
                "Windows can cap how fast one program uploads with a QoS policy. Hallow Net adds one for " + exe + " - nothing else on your PC changes." });
            var bl = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            foreach (var line in new[] {
                "Uploads only. Windows can't slow down what an app downloads without a driver, and Hallow Net doesn't install one.",
                "Needs administrator rights: Windows asks once, then a hidden PowerShell runs the one command below and closes.",
                "Undo any time: Remove here or in Settings. It also ends by itself when Windows restarts.",
                "Applies to every copy of " + exe + ", whatever folder it's in." })
            {
                var d = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var ic = Icons.Make("check", 10, Ui.Res("Muted")); ic.Margin = new Thickness(0, 4, 8, 0); ic.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(ic, Dock.Left); d.Children.Add(ic);
                d.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, FontSize = 12 });
                bl.Children.Add(d);
            }
            sp.Children.Add(bl);
            sp.Children.Add(new TextBlock { Text = "UPLOAD LIMIT", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Ui.Res("Muted"), Margin = new Thickness(0, 14, 0, 6) });
            int pick = current > 0 ? current : 1024;
            var pills = new WrapPanel();
            var cmd = new TextBlock { FontFamily = new FontFamily("Consolas"), FontSize = 11, Foreground = Ui.Res("Muted"), TextWrapping = TextWrapping.Wrap };
            Action show = () => cmd.Text = QosLimits.Command(exe, pick);
            foreach (var k in QosLimits.Choices)
            {
                var kb = k;
                var b = new ToggleButton { Content = Engine.Speed(k), Style = Ui.St("Pill"), IsChecked = k == pick, Margin = new Thickness(0, 0, 4, 4) };
                b.Click += (s, e) => { pick = kb; foreach (var o in pills.Children.OfType<ToggleButton>()) o.IsChecked = o == b; show(); };
                pills.Children.Add(b);
            }
            sp.Children.Add(pills);
            show();
            sp.Children.Add(new Border { Background = Ui.Res("PanelHi"), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 10, 0, 0), Child = cmd });
            var bt = new DockPanel { Margin = new Thickness(0, 20, 0, 0), LastChildFill = false };
            if (current > 0)
            {
                var rm = new Button { Content = "Remove the limit", Style = Ui.St("Ghost"), Padding = new Thickness(12, 7, 12, 7) };
                rm.Click += (s, e) => { answer(0); if (w.IsVisible) w.DialogResult = true; };
                DockPanel.SetDock(rm, Dock.Left); bt.Children.Add(rm);
            }
            var y = new Button { Content = current > 0 ? "Change the limit" : "Limit uploads", Style = Ui.St("Accent"), Padding = new Thickness(16, 7, 16, 7), IsDefault = true, ToolTip = "Windows asks for permission first" };
            y.Click += (s, e) => { answer(pick); if (w.IsVisible) w.DialogResult = true; };
            DockPanel.SetDock(y, Dock.Right); bt.Children.Add(y);
            var n = new Button { Content = "Cancel", Style = Ui.St("Ghost"), Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
            n.Click += (s, e) => { if (w.IsVisible) w.DialogResult = false; };
            DockPanel.SetDock(n, Dock.Right); bt.Children.Add(n);
            sp.Children.Add(bt);
            w.Content = sp;
            return w;
        }
        public static int Ask(Window owner, string appName, string exe, int current)
        {
            int r = -1;
            var w = Build(appName, exe, current, k => r = k);
            try { if (owner != null && owner.IsVisible) w.Owner = owner; else w.WindowStartupLocation = WindowStartupLocation.CenterScreen; } catch { }
            return w.ShowDialog() == true ? r : -1;
        }
    }
}
