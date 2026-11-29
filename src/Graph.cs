// Hallow Net - the graphs: lines (NaN = a gap), an optional soft fill under the first line, dashed reference lines (p50 / p95),
// spike markers along the top, and a few labels. Drawn in OnRender, so --snap captures them too.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace HallowNet
{
    public class GraphSeries { public double[] Values; public Brush Stroke; public bool Fill; public string Name; public bool[] Marks; public double Thickness = 1.6; }
    public class GraphLine { public double Value; public string Label; public Brush Brush; }

    public class Graph : FrameworkElement
    {
        public List<GraphSeries> Series = new List<GraphSeries>();
        public List<GraphLine> Lines = new List<GraphLine>();
        public List<Tuple<int, int>> Bands = new List<Tuple<int, int>>();   // shaded ranges of points (e.g. while gaming)
        public int Points = 300;            // how many points the x axis holds (the newest is on the right)
        public double MinMax = 1;           // the y axis goes at least this high
        public Func<double, string> Format = v => Math.Round(v).ToString(CultureInfo.InvariantCulture);
        public string LeftLabel, RightLabel;   // under the axis: "5 min ago" ... "now"
        public Brush GridBrush, TextBrush, MarkBrush, BandBrush;
        public bool Bars;                   // draw the first series as bars (history)
        public bool Spark;                  // v1.1: a sparkline for the dashboard tiles - no grid, no labels, the full width
        public bool Slots;                  // 1.2: bars sit in equal slots with a gap (few bars: sessions, hours of the day)

        public Graph() { SnapsToDevicePixels = true; ClipToBounds = true; }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight; if (w < 20 || h < 20) return;
            var grid = GridBrush ?? Pal.B("#2E2639"); var text = TextBrush ?? Pal.B("#8F88A0");
            // v1.1: quieter grid lines (the lighter surface colour)
            double dip = 1; try { dip = VisualTreeHelper.GetDpi(this).PixelsPerDip; } catch { }
            double top = Spark ? 2 : 6, bottom = Spark ? h - 1 : h - (LeftLabel != null ? 18 : 4), left = 0, right = Spark ? w : w - 46;
            var all = Series.Where(s => s.Values != null).SelectMany(s => s.Values).Where(v => !double.IsNaN(v) && !double.IsInfinity(v)).ToList();
            double max = Math.Max(MinMax, all.Count == 0 ? MinMax : all.Max());
            foreach (var l in Lines) if (!double.IsNaN(l.Value)) max = Math.Max(max, l.Value);
            max = Spark ? max * 1.1 : Nice(max * 1.1);
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
            Func<double, double> Y = v => bottom - (bottom - top) * Math.Max(0, Math.Min(1, v / max));
            Func<int, double> X = i => left + (right - left) * (Points <= 1 ? 1 : (double)i / (Points - 1));
            // bands
            foreach (var b in Bands) dc.DrawRectangle(BandBrush ?? Pal.Tint(34, "#8F88A0"), null, new Rect(X(b.Item1), top, Math.Max(1, X(b.Item2) - X(b.Item1)), bottom - top));
            // grid + labels on the right
            var pen = new Pen(grid, 1); pen.Freeze();
            int steps = Spark ? -1 : h < 90 ? 1 : 3;
            for (int g = 0; g <= steps; g++)
            {
                double v = max * g / steps, y = Math.Round(Y(v)) + 0.5;
                dc.DrawLine(pen, new Point(left, y), new Point(right, y));
                var ft = new FormattedText(Format(v), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10.5, text, dip);
                dc.DrawText(ft, new Point(right + 6, Math.Max(0, y - ft.Height / 2)));
            }
            if (LeftLabel != null && !Spark)
            {
                var ftl = new FormattedText(LeftLabel, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10.5, text, dip);
                dc.DrawText(ftl, new Point(left, bottom + 3));
                if (RightLabel != null) { var ftr = new FormattedText(RightLabel, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10.5, text, dip); dc.DrawText(ftr, new Point(right - ftr.Width, bottom + 3)); }
            }
            // series (aligned right: the newest value is "now")
            foreach (var s in Series)
            {
                if (s.Values == null || s.Values.Length == 0) continue;
                int off = Points - s.Values.Length;
                if (Bars && s == Series[0])
                {
                    double slot = (right - left) / Math.Max(1, Points);
                    double bw = Slots ? Math.Max(2, Math.Min(slot * 0.62, 36)) : Math.Max(1, (right - left) / Points - 0.6);
                    Func<int, double> cx = i => Slots ? left + slot * (i + 0.5) : X(i);
                    for (int i = 0; i < s.Values.Length; i++) { var v = s.Values[i]; if (double.IsNaN(v) || v <= 0) continue; dc.DrawRectangle(s.Stroke, null, new Rect(cx(i + off) - bw / 2, Y(v), bw, bottom - Y(v))); }
                    continue;
                }
                var sp = new Pen(s.Stroke, s.Thickness) { LineJoin = PenLineJoin.Round }; sp.Freeze();
                var geo = new StreamGeometry(); var fill = new StreamGeometry();
                using (var c = geo.Open()) using (var fc = fill.Open())
                {
                    bool open = false; double firstX = 0, lastX = 0;
                    for (int i = 0; i < s.Values.Length; i++)
                    {
                        var v = s.Values[i];
                        if (double.IsNaN(v)) { if (open && s.Fill) { fc.LineTo(new Point(lastX, bottom), false, false); fc.LineTo(new Point(firstX, bottom), false, false); } open = false; continue; }
                        var p = new Point(X(i + off), Y(v));
                        if (!open) { c.BeginFigure(p, false, false); if (s.Fill) fc.BeginFigure(p, true, true); open = true; firstX = p.X; }
                        else { c.LineTo(p, true, true); if (s.Fill) fc.LineTo(p, false, false); }
                        lastX = p.X;
                    }
                    if (open && s.Fill) { fc.LineTo(new Point(lastX, bottom), false, false); fc.LineTo(new Point(firstX, bottom), false, false); }
                }
                geo.Freeze(); fill.Freeze();
                if (s.Fill) { var sc = (s.Stroke as SolidColorBrush); var fb = sc == null ? s.Stroke : new SolidColorBrush(Color.FromArgb(46, sc.Color.R, sc.Color.G, sc.Color.B)); dc.DrawGeometry(fb, null, fill); }
                dc.DrawGeometry(null, sp, geo);
                if (s.Marks != null)
                {
                    var mb = MarkBrush ?? Pal.B("#E05A64");
                    for (int i = 0; i < s.Marks.Length && i < s.Values.Length; i++)
                    {
                        if (!s.Marks[i]) continue;
                        double x = X(i + off);
                        var tri = new StreamGeometry(); using (var c = tri.Open()) { c.BeginFigure(new Point(x - 5, top), true, true); c.LineTo(new Point(x + 5, top), false, false); c.LineTo(new Point(x, top + 8), false, false); }
                        tri.Freeze(); dc.DrawGeometry(mb, null, tri);
                        var mp = new Pen(new SolidColorBrush(Color.FromArgb(110, ((SolidColorBrush)mb).Color.R, ((SolidColorBrush)mb).Color.G, ((SolidColorBrush)mb).Color.B)), 1) { DashStyle = DashStyles.Dot };
                        dc.DrawLine(mp, new Point(x, top + 8), new Point(x, bottom));
                    }
                }
            }
            // reference lines
            int li = 0;
            foreach (var l in Lines)
            {
                if (double.IsNaN(l.Value)) continue;
                li++;
                var lp = new Pen(l.Brush ?? text, 1) { DashStyle = DashStyles.Dash }; lp.Freeze();
                double y = Math.Round(Y(l.Value)) + 0.5; dc.DrawLine(lp, new Point(left, y), new Point(right, y));
                if (!string.IsNullOrEmpty(l.Label))
                {
                    var ft = new FormattedText(l.Label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 10.5, l.Brush ?? text, dip);
                    dc.DrawText(ft, new Point(left + 4 + (li - 1) * 34, Math.Max(0, y - ft.Height - 1)));
                }
            }
        }
        // a round number for the axis top
        public static double Nice(double v)
        {
            if (v <= 0 || double.IsNaN(v)) return 1;
            double p = Math.Pow(10, Math.Floor(Math.Log10(v))), m = v / p;
            double n = m <= 1 ? 1 : m <= 2 ? 2 : m <= 2.5 ? 2.5 : m <= 5 ? 5 : 10;
            return n * p;
        }
    }
}
