namespace AGUIShowcase.Desktop.Model;

/// <summary>One page of the app.</summary>
/// <param name="Id">Identifies the page.</param>
/// <param name="Icon">Short glyph shown in the navigation list.</param>
/// <param name="Title">Display name.</param>
/// <param name="Description">What the scenario demonstrates.</param>
/// <param name="Suggestions">One-click prompts.</param>
public sealed record Scenario(
    string Id,
    string Icon,
    string Title,
    string Description,
    IReadOnlyList<string> Suggestions);

public static class Scenarios
{
    public const string Concierge = "concierge";

    public static IReadOnlyList<Scenario> All { get; } =
    [
        new(Concierge, "🧭", "Mother City Concierge",
            "Plan a trip, adjust the itinerary, pick a hotel, then book with your approval.",
            ["Plan a 3-day trip to Cape Town for 2", "What's the weather in Cape Town?", "Find me a hotel in Cape Town",
             "Update the budget", "Book it"]),
    ];
}
