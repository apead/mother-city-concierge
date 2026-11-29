using AGUI.A2UI.Blazor;

namespace AGUIShowcase.Web.Components.A2UI;

/// <summary>
/// The components an agent may use when it draws UI in Mother City Concierge: the A2UI basic catalog plus
/// Mother City Concierge's own design-system pieces.
/// </summary>
public static class ConciergeCatalog
{
    public static A2UICatalog Instance { get; } = A2UICatalog.CreateBasic()
        .Add<StarRating>("StarRating");
}
