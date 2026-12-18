using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media.Animation;

namespace Mobius;

public partial class Shell
{
    internal sealed record PlotPoint(string Label, string Description, double? Value);

    // Each physical column is also a button. Its single description drives both the inline
    // readout and UI Automation, so leaving the page cannot strand a tooltip in another HWND.
    FrameworkElement AreaPlot(PlotPoint[] points, Action<int> open, int height, int focus = -1,
        Action<Canvas,double,double,double>? bars = null)
    {
        var readout = Txt("", 12, "Blue", true);
        readout.TextAlignment = TextAlignment.Right;
        var plot = new Grid { Height = height, Margin = new Thickness(0, 4, 0, 0) };
        var ink = new Canvas { IsHitTestVisible = false };
        var hits = new UniformGrid { Rows = 1 };
        plot.Children.Add(ink);
        plot.Children.Add(hits);
        var marker = new Border { Background = ColorOf("Blue"), Width = 2, Opacity = .65, CornerRadius = new(1) };
        int selected = Array.FindLastIndex(points, p => p.Value.HasValue);
        if (selected < 0) selected = 0;
        void Inspect(int index)
        {
            selected = index;
            readout.Text = points[index].Description;
            var x = (index + .5) * plot.ActualWidth / points.Length - 1;
            Canvas.SetLeft(marker, x);
        }
        for (int i = 0; i < points.Length; i++)
        {
            var index = i;
            var button = Btn("", () => open(index), "link");
            button.Padding = new Thickness(0);
            button.BorderThickness = new Thickness(1.5);
            AutomationProperties.SetName(button, points[i].Description);
            button.MouseEnter += (_, _) => Inspect(index);
            button.GotKeyboardFocus += (_, _) => Inspect(index);
            button.PreviewKeyDown += (_, e) => {
                var next = e.Key switch { Key.Left => index-1, Key.Right => index+1,
                    Key.Home => 0, Key.End => points.Length-1, _ => index };
                if (next == index) return;
                hits.Children[Math.Clamp(next, 0, points.Length-1)].Focus();
                e.Handled = true;
            };
            hits.Children.Add(button);
        }
        Inspect(selected);
        if (focus >= 0 && focus < points.Length) ((Button)hits.Children[focus]).Loaded += (_, _) => hits.Children[focus].Focus();
        var scale = points.Max(p => p.Value) ?? 0;
        if (scale <= 0) scale = 1;
        var blue = darkTheme ? Color.FromRgb(103, 190, 255) : Color.FromRgb(44, 118, 239);
        var purple = darkTheme ? Color.FromRgb(173, 149, 255) : Color.FromRgb(114, 85, 234);
        var gradient = new LinearGradientBrush(blue, purple, 0);
        var fill = new LinearGradientBrush(Color.FromArgb(160, blue.R, blue.G, blue.B),
            Color.FromArgb(18, purple.R, purple.G, purple.B), 90);
        fill.StartPoint = new Point(0,0);
        fill.EndPoint = new Point(0,1);
        ink.SizeChanged += (_, _) => {
            ink.Children.Clear();
            double width = ink.ActualWidth, bottom = height - 26, step = width / points.Length;
            for (int i = 0; i < 4; i++)
            {
                var rule = new Border { Background = ColorOf("Separator"), Width = width, Height = 1, Opacity = .64 };
                Canvas.SetTop(rule, 8 + (bottom - 8)*i/3);
                ink.Children.Add(rule);
            }
            marker.Height = bottom;
            ink.Children.Add(marker);
            Inspect(selected);
            Point At(int i) => new((i + .5)*step, bottom - (bottom - 8)*(points[i].Value ?? 0)/scale);
            if (bars != null) bars(ink,step,bottom,scale);
            else for (int start = 0; start < points.Length; start++)
            {
                if (points[start].Value == null) continue;
                int end = start;
                while (end + 1 < points.Length && points[end+1].Value != null) end++;
                var path = new StreamGeometry();
                using (var ctx = path.Open())
                {
                    ctx.BeginFigure(new Point(At(start).X, bottom), true, false);
                    ctx.LineTo(At(start), false, false);
                    for (int i = start + 1; i <= end; i++)
                    {
                        var a = At(i-1);
                        var b = At(i);
                        // Horizontal tangents keep all curves within the adjacent measured values.
                        ctx.BezierTo(new Point(a.X+step*.4, a.Y), new Point(b.X-step*.4, b.Y), b, true, true);
                    }
                    ctx.LineTo(new Point(At(end).X, bottom), false, false);
                }
                ink.Children.Add(new System.Windows.Shapes.Path { Data = path, Stroke = gradient, StrokeThickness = 2.7, Fill = fill });
                for (int i = start; i <= end; i++)
                {
                    var p = At(i);
                    double size = points.Length <= 7 || start == end ? 9 : 6;
                    var dot = new System.Windows.Shapes.Ellipse { Width = size, Height = size, Fill = ColorOf("Paper"),
                        StrokeThickness = 2, Stroke = new SolidColorBrush(i*2 < points.Length ? blue : purple) };
                    Canvas.SetLeft(dot, p.X-size/2);
                    Canvas.SetTop(dot, p.Y-size/2);
                    ink.Children.Add(dot);
                }
                start = end;
            }
            int labels = Math.Min(points.Length,Math.Max(2,(int)(width / 70)));
            for (int i = 0; i < labels; i++)
            {
                int j = (int)Math.Round(i*(points.Length-1d)/Math.Max(1,labels-1));
                var label = Single(points[j].Label, 11.5);
                label.Width = 46;
                label.TextAlignment = TextAlignment.Center;
                Canvas.SetLeft(label, Math.Max(0, Math.Min(width - 46, At(j).X - 23)));
                Canvas.SetTop(label, bottom+7);
                ink.Children.Add(label);
            }
        };
        if (!prefs.ReduceMotion && SystemParameters.ClientAreaAnimation)
            ink.Loaded += (_, _) => ink.BeginAnimation(OpacityProperty, new DoubleAnimation(.55, 1, TimeSpan.FromMilliseconds(140)));
        return Stack(readout, plot);
    }
}
