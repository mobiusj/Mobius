namespace Mobius;

public partial class Shell
{
    string? selectedAllowance;

    sealed record Allowance(Gateway.Quota Card, Gateway.WindowQuota Window, Gateway.Subscription? Owner, bool Unique)
    {
        internal string Key => WalletLedger.Key(Card, Window);
        internal string Account => $"{Card.Name} · {Owner?.Mask ?? "账号待确认"}";
        internal string Title => (Window.Pool.Length > 0 && !Window.Name.StartsWith(Window.Pool + " · ", StringComparison.Ordinal)
            ? Window.Pool + " · " : "") + Window.Name + (Window.Lane.Length > 0 ? " · " + Window.Lane : "");
        internal bool Current(DateTimeOffset now) => Owner is {Enabled:true} && Unique && Window.Remaining != null &&
            !(Window.Reset <= now) && Card.ReadAt is {} time && time <= now && now-time <= TimeSpan.FromMinutes(15);
    }

    static IEnumerable<Allowance> Allowances(Report report)
    {
        var quotas = report.Quotas ?? [];
        foreach (var card in quotas.Where(c => !c.Failed))
        {
            var owner = card.Owner(report);
            foreach (var window in card.Windows)
                yield return new(card, window, owner, WalletLedger.Unique(quotas, card, window));
        }
    }

    static Allowance? LowestAllowance(Report report, DateTimeOffset now) =>
        Allowances(report).Where(a => a.Current(now)).MinBy(a => a.Window.Remaining);

    static FrameworkElement AllowanceRing(Gateway.WindowQuota window, double size)
    {
        var ring = new Grid { Width = size, Height = size, Margin = new Thickness(0,0,12,0) };
        double stroke = size*.094;
        ring.Children.Add(new System.Windows.Shapes.Ellipse { Stroke = ColorOf("Separator"), StrokeThickness = stroke });
        if (window.Remaining is > 0 and double percent)
        {
            var blue = darkTheme ? Color.FromRgb(103,190,255) : Color.FromRgb(68,126,245);
            var purple = darkTheme ? Color.FromRgb(173,149,255) : Color.FromRgb(114,85,234);
            var circumference = (size-stroke)*Math.PI/stroke;
            ring.Children.Add(new System.Windows.Shapes.Ellipse {
                Stroke = new LinearGradientBrush(blue, percent <= 15 ? Color.FromRgb(211,73,120) : purple, 60),
                StrokeThickness = stroke, StrokeDashArray = new DoubleCollection { percent*circumference/100, circumference },
                RenderTransformOrigin = new Point(.5,.5), RenderTransform = new RotateTransform(-90) });
        }
        var value = Txt(window.Remaining == null ? "—" : window.Value, size*.20, window.Remaining <= 15 ? Rose.Ink : "Ink", true);
        value.TextAlignment = TextAlignment.Center;
        ring.Children.Add(value);
        return ring;
    }
}
