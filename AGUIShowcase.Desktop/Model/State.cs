using System.Text.Json;

namespace AGUIShowcase.Desktop.Model;

/// <summary>The concierge's shared state: the itinerary, the chosen hotel and any booking.</summary>
public sealed record Trip
{
    public string? Destination { get; init; }
    public string? Summary { get; init; }
    public int Travelers { get; init; } = 2;

    /// <summary>For the whole group, in rand.</summary>
    public decimal EstimatedBudget { get; init; }

    public List<TripDay> Days { get; init; } = [];
    public HotelChoice? Hotel { get; init; }
    public TripBooking? Booking { get; init; }
}

public sealed record TripDay(int Day, string Title, List<string> Activities);

/// <summary>The hotel the user picked from the A2UI cards.</summary>
public sealed record HotelChoice(string Name, string City, decimal PricePerNight, string? SurfaceId);

public sealed record TripBooking(string ConfirmationCode, string Destination, int Travelers, int Nights, decimal Total);

/// <summary>The concierge's single currency, South African rand.</summary>
public static class Rand
{
    private static readonly System.Globalization.NumberFormatInfo Spaced = new() { NumberGroupSeparator = " " };

    /// <summary>An amount with no cents, such as "R12 500".</summary>
    public static string Format(decimal amount) => "R" + amount.ToString("#,0", Spaced);
}

public static class StateJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web);

    public static JsonElement ToElement<T>(T value) => JsonSerializer.SerializeToElement(value, Options);
}
