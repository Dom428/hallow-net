// Hallow Net 1.6 - History > Outages: every internet drop of the last 7 / 30 / 90 days, how much was watched, the days, the hours,
// home or line, and the report for the provider (text or CSV).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace HallowNet
{
    public partial class MainWindow
    {
        public int OutageDays = 30;         // 7, 30 or 90

        void OutagesPage(StackPanel sp)
        {
            var book = E.Outages; var s = c.OutageSummary(OutageDays);
            Button action;
            if (book.CanUndo) action = Ui.Ghost("Undo clear", "Bring back the outage log you just cleared", () => { book.Undo(); c.SaveOutages(); Refresh(); });
            else { action = Ui.Ghost("Clear...", "Remove the outage log from this PC (asks first)", () => ClearOutages()); action.IsEnabled = !book.Empty; }
            H1("History", "Every time the internet stopped answering: when, for how long, and whether it was at home or past your router. Made to show your provider.", sp, action);
            sp.Children.Add(HistoryTabs());
            if (!c.S.KeepOutages) sp.Children.Add(Spaced(Note("The outage log is switched off in Settings > Privacy - nothing new is recorded.", "circle-info", false)));
            else if (E.PublicIp == null) sp.Children.Add(Spaced(Note("The public target is switched off in Settings > Ping targets, so outages can't be seen.", "triangle-exclamation", true)));
            else if (E.Vpn.Connected || (E.Active != null && E.Active.Kind == Kinds.Vpn)) sp.Children.Add(Spaced(Note("A VPN is connected. If nothing answers through it now, that is recorded too, but listed apart as \"Behind the VPN\": it can be your line or the VPN's server, so it isn't held against your provider.", "shield-halved", false)));
            var cur = book.Current;
            if (cur != null && cur.Behind) sp.Children.Add(Spaced(Note("Nothing answers through the VPN right now - for " + OutageReport.Length(cur) + " so far. " + (cur.Where == OutageWhere.VpnTrouble ? "The VPN's server still answers, so your line works." : "It can be your line or the VPN's server."), "shield-halved", true)));
            else if (cur != null) sp.Children.Add(Spaced(Note("The internet isn't answering right now - for " + OutageReport.Length(cur) + " so far" + (cur.Where == OutageWhere.Line ? ". Your router still answers, so the break is past it." : cur.Where == OutageWhere.Home ? ". Your router is silent too, so look at home first." : "."), "ban", true)));

            // the range on the left, the report on the right (under it when the window is narrow)
            var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            foreach (var n in new[] { 7, 30, 90 })
            {
                var d = n; var b = new SwitchToggle { Content = "Last " + n + " days", Style = Ui.St("Pill"), IsChecked = OutageDays == n, Margin = new Thickness(0, 0, 4, 0) };
                b.Click += (o, e) => { OutageDays = d; Refresh(); };
                bar.Children.Add(b);
            }
            var copy = new Button { Content = "Copy report", Style = Ui.St("Accent"), Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(20, 0, 6, 0), ToolTip = "Copy the report for your provider as plain text" };
            copy.Click += (o, e) => { if (c.CopyReport(OutageReport.Text(c.OutageSummary(OutageDays)))) c.Flash("copy", "Report copied - paste it into a mail or a chat with your provider.", 3); };
            bar.Children.Add(copy);
            bar.Children.Add(Ui.Ghost("Save as text...", "Save the report for your provider as a text file", () => SaveOutages(false)));
            bar.Children.Add(Ui.Ghost("Save as CSV...", "Save every outage and every day as a table (opens in Excel)", () => SaveOutages(true)));
            sp.Children.Add(bar);

            bool any = s.Watched >= 1;
            var where = new List<string>(); if (s.LineCount > 0) where.Add(s.LineCount + " past the router"); if (s.HomeCount > 0) where.Add(s.HomeCount + " at home"); if (s.UnknownCount > 0) where.Add(s.UnknownCount + " not known");
            sp.Children.Add(Columns(
                Tile("Outages", any || s.Outages.Count > 0 ? s.Outages.Count.ToString(Inv) : "-", null, s.Outages.Count == 0 ? (any ? "none seen" : "nothing watched yet") : string.Join(" · ", where), null, null),
                Tile("Time down", s.Outages.Count == 0 ? "-" : OutageReport.Length(s.DownTotal), null, s.Outages.Count == 0 ? (any ? "none" : "nothing watched yet") : s.Outages.Any(r => r.AtLeast) ? "at least - see the list" : "in total", null, null),
                Tile("Longest", s.Longest == null ? "-" : OutageReport.Length(s.LongestSeconds), null, s.Longest == null ? "" : LocalOf(s, s.Longest.Start).ToString("ddd d MMM, HH:mm", Inv), null, null),
                Tile("Online", OutageReport.Pct(s.OnlinePct), null, "of " + OutageReport.Length(s.Watched) + " watched", null, null)));

            // ---- the days
            var days = new StackPanel(); days.Children.Add(Ui.Label("DAY BY DAY"));
            var strip = new Grid { Height = 34 }; double gap = OutageDays == 90 ? 1 : 2;
            for (int i = 0; i < s.Days.Count; i++)
            {
                var d = s.Days[i]; strip.ColumnDefinitions.Add(new ColumnDefinition());
                var cell = new Border { CornerRadius = new CornerRadius(OutageDays == 90 ? 2 : 4), Margin = new Thickness(0, 0, i == s.Days.Count - 1 ? 0 : gap, 0), Background = DayBrush(d), ToolTip = DayTip(d) };
                System.Windows.Automation.AutomationProperties.SetName(cell, DayTip(d));
                if (d.Outages > 0 && OutageDays < 90) cell.Child = new TextBlock { Text = d.Outages.ToString(Inv), FontSize = 11.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Look.IsLight ? Brushes.White : Ui.Res("Bg") };
                Grid.SetColumn(cell, i); strip.Children.Add(cell);
            }
            days.Children.Add(strip);
            var ends = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            var right = new TextBlock { Text = "today", FontSize = 11, Foreground = Ui.Res("Muted") }; DockPanel.SetDock(right, Dock.Right); ends.Children.Add(right);
            ends.Children.Add(new TextBlock { Text = Day(s.Days[0].Date), FontSize = 11, Foreground = Ui.Res("Muted") }); days.Children.Add(ends);
            days.Children.Add(Wrap((Panel)Legend(Tuple.Create(OutageDays < 90 ? "Outage (the number of them)" : "Outage", Bad), Tuple.Create("Bad spell only", Warn), Tuple.Create("Silent behind the VPN only", VpnBrush), Tuple.Create("Online while watched", FineBrush), Tuple.Create("Not watched", Ui.Res("PanelHi")))));
            sp.Children.Add(Ui.Card(days));

            // ---- the hours, and home or line, side by side
            var hours = new StackPanel(); hours.Children.Add(Ui.Label("TIME OF DAY OUTAGES STARTED"));
            hours.Children.Add(new Graph { Height = 96, Points = 24, Bars = true, Slots = true, MinMax = 2, Format = v => v == Math.Floor(v) ? v.ToString("0", Inv) : "", LeftLabel = "00:00", RightLabel = "24:00", Series = { new GraphSeries { Values = s.HourStarts.Select(x => (double)x).ToArray(), Stroke = Bad } } });
            hours.Children.Add(Ui.Small(s.Cluster() ?? "No outages seen."));
            var split = new StackPanel(); split.Children.Add(Ui.Label("AT HOME OR ON THE LINE"));
            split.Children.Add(Share("Past the router", "the modem or your provider's line", s.LineCount, s.LineSeconds, s.DownTotal, Bad));
            split.Children.Add(Share("At home", "the router was silent too", s.HomeCount, s.HomeSeconds, s.DownTotal, Warn));
            if (s.UnknownCount > 0) split.Children.Add(Share("Not known", "this router doesn't answer pings", s.UnknownCount, s.UnknownSeconds, s.DownTotal, Ui.Res("Muted")));
            Border hc = Ui.Card(hours), wc = Ui.Card(split); hc.Margin = wc.Margin = new Thickness(0);
            sp.Children.Add(Columns(hc, wc));

            // ---- watched time, plainly
            var w = new StackPanel(); w.Children.Add(Ui.Label("WHAT WAS WATCHED"));
            w.Children.Add(Row("Watched", OutageReport.Length(s.Watched) + " of " + OutageReport.Length(s.Span) + (s.LogStartsInside ? " since the log began" : ""), "eye"));
            w.Children.Add(Row("Not watched", OutageReport.Length(s.NotWatched) + " - the PC was off or asleep, or Hallow Net wasn't running", "eye-slash"));
            w.Children.Add(Row("No connection", OutageReport.Length(s.NoLink) + " - cable out, Wi-Fi off or a router without power; not counted as an outage", "link"));
            w.Children.Add(Row("Couldn't tell", OutageReport.Length(s.Unclear) + " - just connected, a VPN connecting or dropping, or nothing to compare with", "circle-question"));
            if (s.Vpn >= 1) w.Children.Add(Row("Behind the VPN", OutageReport.Length(s.Vpn) + " silent - listed apart, not in the online share", "shield-halved"));
            sp.Children.Add(Ui.Card(w));

            sp.Children.Add(Ui.Card(OutageList(s, s.Outages, "OUTAGES", any ? "No outages in the watched time." : "Nothing watched yet.")));
            if (s.Behind.Count > 0)
            {
                var bl = OutageList(s, s.Behind, "SILENT BEHIND THE VPN - NOT COUNTED ABOVE", ""); var why = Ui.Small(OutageReport.BehindWhy); why.Margin = new Thickness(0, -4, 0, 10); bl.Children.Insert(1, why);
                sp.Children.Add(Ui.Card(bl));
            }
            sp.Children.Add(Ui.Card(OutageList(s, s.Spells, "BAD SPELLS - HEAVY LOSS, NOT A FULL OUTAGE", any ? "No bad spells in the watched time." : "Nothing watched yet.")));
            sp.Children.Add(Ui.Small("An outage is 10 seconds or more without any answer from the internet. A bad spell is 10% or more of the pings lost within a minute. Stored on this PC only (%LOCALAPPDATA%\\HallowNet\\outages.csv): times and numbers, no addresses, no names. The report has no addresses or network names either."));
        }

        static FrameworkElement Spaced(Border n) { n.Margin = new Thickness(0, 0, 0, 12); return n; }
        static DateTime LocalOf(OutageSummary s, DateTime utc) { return s.ToLocal(utc); }
        static Brush VpnBrush { get { return Pal.B("#A98BE0"); } }
        static Brush FineBrush { get { return Pal.Tint(110, "#6ED28C"); } }
        static Brush DayBrush(OutageDayView d) { return d.Outages > 0 || d.Down > 0 ? Bad : d.Spells > 0 ? Warn : d.Behind > 0 ? VpnBrush : d.Watched ? FineBrush : Ui.Res("PanelHi"); }
        static string DayTip(OutageDayView d)
        {
            var t = Day(d.Date) + ": ";
            if (!d.Watched && d.Outages == 0 && d.Behind == 0) return t + "not watched";
            if (d.Outages > 0) t += d.Outages + (d.Outages == 1 ? " outage, " : " outages, ") + OutageReport.Length(d.Down) + " down"; else if (d.Down > 0) t += OutageReport.Length(d.Down) + " down (it began the day before)"; else t += "no outage";
            if (d.Spells > 0) t += ", " + d.Spells + (d.Spells == 1 ? " bad spell" : " bad spells");
            if (d.Behind > 0) t += ", silent behind the VPN " + d.Behind + (d.Behind == 1 ? " time" : " times");
            return t + " - watched " + OutageReport.Length(d.Up + d.Down);
        }
        static FrameworkElement Share(string name, string sub, int count, double seconds, double all, Brush color)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            var d = new DockPanel(); var v = new TextBlock { Text = count + " · " + OutageReport.Length(seconds), FontWeight = FontWeights.SemiBold }; DockPanel.SetDock(v, Dock.Right); d.Children.Add(v);
            d.Children.Add(new TextBlock { Text = name }); sp.Children.Add(d);
            double part = all <= 0 ? 0 : Math.Max(0, Math.Min(1, seconds / all));
            var g = new Grid { Height = 6, Margin = new Thickness(0, 5, 0, 1) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(part, GridUnitType.Star) }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - part, GridUnitType.Star) });
            var back = new Border { Background = Ui.Res("PanelHi"), CornerRadius = new CornerRadius(3) }; Grid.SetColumnSpan(back, 2); g.Children.Add(back);
            if (part > 0) g.Children.Add(new Border { Background = color, CornerRadius = new CornerRadius(3) });
            sp.Children.Add(g); sp.Children.Add(Ui.Small(sub)); return sp;
        }
        static Grid OutageGrid()
        {
            var g = new Grid();
            foreach (var w in new[] { 175.0, 150, 130, 0 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });
            return g;
        }
        static StackPanel OutageList(OutageSummary s, List<OutageRow> rows, string label, string none)
        {
            var list = new StackPanel(); list.Children.Add(Ui.Label(label));
            if (rows.Count == 0) { list.Children.Add(Ui.Small(none)); return list; }
            var head = OutageGrid(); AddCell(head, 0, "Started", true); AddCell(head, 1, "Length", true); AddCell(head, 2, "Where", true); AddCell(head, 3, "Notes", true); head.Margin = new Thickness(0, 0, 0, 6); list.Children.Add(head);
            const int max = 60;
            foreach (var r in rows.AsEnumerable().Reverse().Take(max))
            {
                var g = OutageGrid(); g.Margin = new Thickness(0, 4, 0, 4); var at = LocalOf(s, r.Start);
                AddCell(g, 0, at.ToString("ddd d MMM, HH:mm:ss", Inv), false); AddCell(g, 1, OutageReport.Length(r), false); AddCell(g, 2, OutageReport.Where(r.Where), false);
                var note = OutageReport.Note(r); if (r.Spell) note = Math.Round(r.LossPct).ToString(Inv) + "% of pings lost" + (note == "" ? "" : "; " + note);
                var t = new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Res("Muted"), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(t, 3); g.Children.Add(t);
                list.Children.Add(g);
            }
            if (rows.Count > max) list.Children.Add(Ui.Small("The newest " + max + " of " + rows.Count + " - the report has them all."));
            return list;
        }
        void SaveOutages(bool csv)
        {
            var s = c.OutageSummary(OutageDays); var p = c.SaveOutageReport(this, csv ? OutageReport.Csv(s) : OutageReport.Text(s), csv);
            if (p != null) c.Flash("check", "Report saved as " + System.IO.Path.GetFileName(p) + ".", 3);
        }
        void ClearOutages()
        {
            if (!Dialog.Ask(this, "Clear the outage log?", "Every recorded outage, bad spell and watched hour is removed from this PC. You can undo it until Hallow Net closes.", "Clear", "Keep it")) return;
            E.Outages.Clear(E.Now().ToUniversalTime()); c.SaveOutages(); Refresh();
        }
    }
}
