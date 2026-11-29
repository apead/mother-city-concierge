using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AGUIShowcase.Desktop.Model;

namespace AGUIShowcase.Desktop.ViewModels;

/// <summary>One activity of the plan, which the user can remove.</summary>
public sealed record ActivityRow(string Text, IRelayCommand RemoveCommand);

public sealed record TripDayCard(string Heading, IReadOnlyList<ActivityRow> Activities);

/// <summary>The concierge's itinerary panel, editable and synchronised through AG-UI state.</summary>
public sealed partial class TripSurface : ObservableObject
{
    private Trip _trip = new();
    private bool _loading;

    public TripSurface() => Load(new Trip());

    [ObservableProperty]
    public partial decimal? Travelers { get; set; }

    /// <summary>The user has changed the plan since it was last sent to the agent.</summary>
    [ObservableProperty]
    public partial bool IsEdited { get; set; }

    /// <summary>
    /// False while a run is in progress: its state was captured when it started, so an edit made
    /// now would be overwritten, or disagree with a booking awaiting approval.
    /// </summary>
    [ObservableProperty]
    public partial bool CanEdit { get; set; } = true;

    public ObservableCollection<TripDayCard> Days { get; } = [];

    public bool HasPlan => _trip.Days.Count > 0;

    public string Destination => _trip.Destination ?? "";

    public string Summary => _trip.Summary ?? "";

    public string Length => $"{_trip.Days.Count} day(s)";

    public string Budget => Rand.Format(_trip.EstimatedBudget);

    public bool HasHotel => _trip.Hotel is not null;

    public string HotelName => _trip.Hotel?.Name ?? "";

    public string HotelPrice => _trip.Hotel is { } hotel ? $"{hotel.City}  ·  {Rand.Format(hotel.PricePerNight)} / night" : "";

    public bool IsBooked => _trip.Booking is not null;

    public string ConfirmationCode => _trip.Booking?.ConfirmationCode ?? "";

    public string BookingLine => _trip.Booking is { } booking
        ? $"{booking.Destination}, {booking.Nights} night(s) for {booking.Travelers}, {Rand.Format(booking.Total)}"
        : "";

    public JsonElement CaptureState()
    {
        IsEdited = false;
        return StateJson.ToElement(_trip);
    }

    public void ApplyState(JsonElement state)
    {
        if (state.Deserialize<Trip>(StateJson.Options) is { } trip)
        {
            Load(trip);
        }
    }

    public void Reset()
    {
        Load(new Trip());
        IsEdited = false;
    }

    partial void OnTravelersChanged(decimal? value)
    {
        if (!_loading && value is { } travelers && (int)travelers != _trip.Travelers)
        {
            _trip = _trip with { Travelers = (int)travelers };
            IsEdited = true;
        }
    }

    private void Remove(int day, int activity)
    {
        var days = _trip.Days.ToList();
        days[day] = days[day] with { Activities = [.. days[day].Activities.Where((_, i) => i != activity)] };
        Load(_trip with { Days = days });
        IsEdited = true;
    }

    private void Load(Trip trip)
    {
        _loading = true;
        _trip = trip;
        Travelers = trip.Travelers;
        Days.Clear();
        foreach (var (d, day) in trip.Days.Index())
        {
            Days.Add(new TripDayCard(
                $"Day {day.Day}  ·  {day.Title}",
                [.. day.Activities.Select((text, a) => new ActivityRow(text, new RelayCommand(() => Remove(d, a))))]));
        }

        _loading = false;
        // Everything else is derived from the trip.
        OnPropertyChanged(string.Empty);
    }
}
