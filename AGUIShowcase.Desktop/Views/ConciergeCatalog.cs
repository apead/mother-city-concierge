using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using AGUI.A2UI.Avalonia;

namespace AGUIShowcase.Desktop.Views;

/// <summary>
/// What an agent may draw in the hotel concierge: the basic components plus the app's own
/// <c>StarRating</c>.
/// </summary>
public static class ConciergeCatalog
{
    public static A2UICatalog Instance { get; } = A2UICatalog.CreateBasic().Add("StarRating", StarRating);

    private static Control StarRating(A2UINodeContext node)
    {
        var rating = Math.Clamp(node.Number("value") ?? 0, 0, 5);
        var filled = (int)Math.Round(rating);
        var text = new TextBlock { Inlines = [] };
        text.Inlines.Add(new Run(new string('★', filled)) { Foreground = Brushes.Goldenrod });
        text.Inlines.Add(new Run(new string('★', 5 - filled)) { Foreground = Brushes.DimGray });
        text.Inlines.Add(new Run(FormattableString.Invariant($"  {rating:0.0}")));
        return text;
    }
}
