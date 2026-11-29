using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AGUIShowcase.AgentServer;

/// <summary>
/// The shared state of the trip planner. The agent writes it through the
/// <c>update_itinerary</c> tool (streamed to the UI as STATE_SNAPSHOT) and the UI sends
/// it back on every run as <c>RunAgentInput.state</c>, so edits on either side are visible
/// to the other.
/// </summary>
public sealed class TripState
{
    [Description("The destination city, e.g. \"Cape Town\".")]
    public string? Destination { get; set; }

    [Description("A short, friendly one-line summary of the trip.")]
    public string? Summary { get; set; }

    [Description("Number of travellers.")]
    public int Travelers { get; set; } = 2;

    [Description("Estimated total budget for the whole group, in South African rand (ZAR).")]
    public decimal EstimatedBudget { get; set; }

    [Description("The day-by-day plan.")]
    public List<TripDay> Days { get; set; } = [];

    [Description("Set by the system once the trip has been booked. Never set this yourself.")]
    public BookingConfirmation? Booking { get; set; }

    [Description("The hotel the user picked. Set by the system via select_hotel; keep it unchanged when updating the itinerary.")]
    public HotelChoice? Hotel { get; set; }
}

public sealed class HotelChoice
{
    public string Name { get; set; } = "";
    public string City { get; set; } = "";
    public decimal PricePerNight { get; set; }

    /// <summary>The A2UI surface the choice was made on (used to repaint those cards).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SurfaceId { get; set; }
}

public sealed class TripDay
{
    [Description("1-based day number.")]
    public int Day { get; set; }

    [Description("A short theme for the day, e.g. \"Old town and tiles\".")]
    public string Title { get; set; } = "";

    [Description("Three or four activities for the day.")]
    public List<string> Activities { get; set; } = [];
}

public sealed class WeatherReport
{
    public string City { get; set; } = "";
    public string Conditions { get; set; } = "";
    public string Icon { get; set; } = "";
    public int TemperatureC { get; set; }
    public int HighC { get; set; }
    public int LowC { get; set; }
    public int HumidityPercent { get; set; }
    public int WindKph { get; set; }
}

public sealed class BookingConfirmation
{
    public string ConfirmationCode { get; set; } = "";
    public string Destination { get; set; } = "";
    public int Travelers { get; set; }
    public int Nights { get; set; }
    public decimal Total { get; set; }
}

/// <summary>The app's single currency: South African rand.</summary>
internal static class Money
{
    public const string CurrencyCode = "ZAR";

    private static readonly System.Globalization.CultureInfo s_culture = System.Globalization.CultureInfo.GetCultureInfo("en-ZA");

    /// <summary>Formats an amount as rand with no cents, e.g. "R12 500".</summary>
    public static string Format(decimal amount) => amount.ToString("C0", s_culture);
}

[JsonSerializable(typeof(TripState))]
[JsonSerializable(typeof(WeatherReport))]
[JsonSerializable(typeof(BookingConfirmation))]
[JsonSerializable(typeof(HotelChoice))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(string))]
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
internal sealed partial class ShowcaseJsonContext : JsonSerializerContext;
