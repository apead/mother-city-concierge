using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using AGUI.Abstractions;
using AGUI.Server;
using Microsoft.Extensions.AI;

namespace AGUIShowcase.AgentServer;

/// <summary>
/// The backend tools. They are plain C# methods; <see cref="AIFunctionFactory"/> turns them into
/// <see cref="AITool"/>s, and <see cref="CreateStreamOptions"/> decides how their results show up
/// in the UI beyond the default TOOL_CALL_RESULT event.
/// </summary>
internal static class TripTools
{
    public const string GetWeather = "get_weather";
    public const string UpdateItinerary = "update_itinerary";
    public const string BookTrip = "book_trip";
    public const string SearchHotels = "search_hotels";
    public const string SelectHotel = "select_hotel";

    // Frontend tools: declared by the Blazor client on each run and executed there.
    public const string ChangeTheme = "change_theme";
    public const string HighlightDay = "highlight_day";

    /// <summary>
    /// Creates the backend tools for one run. <paramref name="currentState"/> is the shared state the
    /// client sent with the run, so tools can preserve what the model doesn't repeat (e.g. the chosen hotel).
    /// </summary>
    public static IList<AITool> Create(TripState? currentState = null) =>
    [
        AIFunctionFactory.Create(GetWeatherAsync, GetWeather,
            "Gets the current weather and today's forecast for a city."),

        AIFunctionFactory.Create(
            ([Description("The complete itinerary.")] TripState itinerary) => UpdateItineraryImpl(itinerary, currentState?.Hotel),
            UpdateItinerary,
            "Creates or replaces the shared trip itinerary shown to the user. Always pass the COMPLETE itinerary."),

        // Human in the loop: wrapping the function in ApprovalRequiredAIFunction makes the
        // pipeline stop with a ToolApprovalRequestContent, which the AG-UI server adapter turns
        // into RUN_FINISHED { outcome: "interrupt" }. The UI approves or rejects and resumes.
        new ApprovalRequiredAIFunction(AIFunctionFactory.Create(BookTripImpl, BookTrip,
            "Books flights and hotel for the current itinerary. Requires the user's approval.")),

        // Generative UI (A2UI): the result is an A2UI surface the client renders as interactive cards.
        AIFunctionFactory.Create(SearchHotelsImpl, SearchHotels,
            "Shows offline demo hotels in a city as interactive cards. Prices and ratings are illustrative, not live; " +
            "unlisted cities have fictional hotels. No booking is made. " +
            "Do not list the hotels again in chat."),

        AIFunctionFactory.Create(SelectHotelImpl, SelectHotel,
            "Records the hotel the user chose (call this when you receive a 'choose_hotel' A2UI user action)."),
    ];

    public static AGUIStreamOptions CreateStreamOptions() =>
        new AGUIStreamOptions()
            // The itinerary tool's result IS the new shared state.
            .MapResultAsStateSnapshot(UpdateItinerary)
            // A booking patches a single field of the state (RFC 6902 JSON Patch).
            .MapResult(BookTrip, BookingToStateDelta)
            // A2UI: paint the hotel picker as an ACTIVITY_SNAPSHOT (activityType "a2ui-surface").
            .MapResult(SearchHotels, HotelSearchToActivity)
            // A choice patches the state and repaints the picker with the chosen card marked.
            .MapResult(SelectHotel, HotelChoiceToEvents);

    private static string SearchHotelsImpl([Description("The city, e.g. \"Cape Town\".")] string city) =>
        HotelSurface.BuildEnvelope(city, HotelSurface.NewSurfaceId(city));

    private static HotelChoice SelectHotelImpl(
        [Description("The chosen hotel's name.")] string hotelName,
        [Description("Price per night in ZAR.")] decimal pricePerNight,
        [Description("The city of the hotel.")] string city,
        [Description("The surfaceId of the A2UI user action, so the right set of cards is updated.")] string? surfaceId = null) =>
        new() { Name = hotelName, PricePerNight = pricePerNight, City = city, SurfaceId = surfaceId };

    // Paint exactly what the tool returned, so the cards and the tool result the model saw agree.
    private static IEnumerable<BaseEvent> HotelSearchToActivity(FunctionResultContent result)
    {
        if (HotelSurface.TryReadEnvelope(result.Result, out var surfaceId, out _, out var envelope))
        {
            yield return HotelSurface.ToActivity(surfaceId, envelope);
        }
    }

    private static IEnumerable<BaseEvent> HotelChoiceToEvents(FunctionResultContent result)
    {
        if (result.Result is not JsonElement { ValueKind: JsonValueKind.Object } choice
            || choice.GetProperty("name").GetString() is not { Length: > 0 } name)
        {
            yield break;
        }

        var patch = new JsonArray
        {
            new JsonObject { ["op"] = "add", ["path"] = "/hotel", ["value"] = JsonNode.Parse(choice.GetRawText()) },
        };
        yield return new StateDeltaEvent { Delta = JsonDocument.Parse(patch.ToJsonString()).RootElement.Clone() };

        // Repaint the set of cards the click came from, with the chosen one marked.
        if (choice.TryGetProperty("city", out var c) && c.GetString() is { Length: > 0 } city
            && choice.TryGetProperty("surfaceId", out var s) && s.GetString() is { Length: > 0 } surfaceId)
        {
            yield return HotelSurface.ToActivity(surfaceId, HotelSurface.BuildEnvelope(city, surfaceId, name));
        }
    }

    private static async Task<WeatherReport> GetWeatherAsync(
        [Description("The city name, e.g. \"Cape Town\".")] string city,
        CancellationToken cancellationToken)
    {
        // Simulate a slow upstream API so the "tool running" state is visible in the UI.
        await Task.Delay(TimeSpan.FromMilliseconds(900), cancellationToken);
        return FakeWeather.For(city);
    }

    private static TripState UpdateItineraryImpl(TripState itinerary, HotelChoice? chosenHotel)
    {
        itinerary.Days = [.. itinerary.Days.OrderBy(d => d.Day)];
        itinerary.Booking = null;

        // The result replaces the whole shared state (STATE_SNAPSHOT), so a hotel the user already
        // picked would vanish whenever the model forgets to echo it back. Keep it unless the trip
        // moved to another city.
        if (itinerary.Hotel is null && chosenHotel is not null
            && (string.IsNullOrEmpty(chosenHotel.City) || string.IsNullOrEmpty(itinerary.Destination)
                || string.Equals(chosenHotel.City, itinerary.Destination, StringComparison.OrdinalIgnoreCase)))
        {
            itinerary.Hotel = chosenHotel;
        }

        return itinerary;
    }

    private static async Task<BookingConfirmation> BookTripImpl(
        [Description("The destination city.")] string destination,
        [Description("Number of travellers.")] int travelers,
        [Description("Number of nights.")] int nights,
        [Description("Estimated total price in South African rand (ZAR).")] decimal estimatedTotal,
        CancellationToken cancellationToken)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(1200), cancellationToken);
        var prefix = destination.Trim().ToUpperInvariant();
        prefix = prefix[..Math.Min(3, prefix.Length)];
        return new BookingConfirmation
        {
            ConfirmationCode = $"AGUI-{prefix}-{Random.Shared.Next(1000, 9999)}",
            Destination = destination,
            Travelers = travelers,
            Nights = nights,
            Total = estimatedTotal,
        };
    }

    private static IEnumerable<BaseEvent> BookingToStateDelta(FunctionResultContent result)
    {
        if (result.Result is not JsonElement { ValueKind: JsonValueKind.Object } booking
            || !booking.TryGetProperty("confirmationCode", out _))
        {
            // A rejected approval comes back as a plain message; there is nothing to patch.
            yield break;
        }

        var patch = new JsonArray
        {
            new JsonObject
            {
                ["op"] = "add",
                ["path"] = "/booking",
                ["value"] = JsonNode.Parse(booking.GetRawText()),
            },
        };

        yield return new StateDeltaEvent
        {
            Delta = JsonDocument.Parse(patch.ToJsonString()).RootElement.Clone(),
        };
    }
}

internal static class FakeWeather
{
    private static readonly (string Conditions, string Icon)[] s_conditions =
    [
        ("Sunny", "☀️"),
        ("Partly cloudy", "⛅"),
        ("Light showers", "\U0001F326️"),
        ("Clear skies", "\U0001F324️"),
        ("Overcast", "☁️"),
    ];

    public static WeatherReport For(string city)
    {
        // Deterministic per city so the demo is repeatable on stage.
        var normalized = city.Trim();
        var seed = normalized.ToUpperInvariant().Aggregate(17, (h, c) => unchecked((h * 31) + c));
        var rng = new Random(seed);
        var (conditions, icon) = normalized.Contains("seattle", StringComparison.OrdinalIgnoreCase)
            ? ("Light rain", "\U0001F327️")
            : s_conditions[rng.Next(s_conditions.Length)];
        var temp = rng.Next(12, 29);
        return new WeatherReport
        {
            City = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(normalized.ToLowerInvariant()),
            Conditions = conditions,
            Icon = icon,
            TemperatureC = temp,
            HighC = temp + rng.Next(2, 5),
            LowC = temp - rng.Next(4, 8),
            HumidityPercent = rng.Next(40, 85),
            WindKph = rng.Next(5, 25),
        };
    }
}
