using System.Text.Json.Nodes;
using AGUI.A2UI.Avalonia;
using AGUIShowcase.Desktop.ViewModels;
using Avalonia.Headless.XUnit;
using static AGUIShowcase.Desktop.Tests.Harness;

namespace AGUIShowcase.Desktop.Tests;

public class ScenarioTests
{
    private static string Reply(ScenarioViewModel page) => page.Timeline.OfType<AssistantMessageItem>().Last().Text;

    private static IEnumerable<string> Events(ScenarioViewModel page) => page.Wire.Select(w => w.Type);

    private static void AssertClean(ScenarioViewModel page)
    {
        Assert.DoesNotContain(page.Timeline.OfType<NoticeItem>(), n => n.IsError);
        Assert.Equal("Ready", page.Status);
        Assert.False(page.IsRunning);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Concierge_plans_a_trip_picks_a_hotel_and_books(bool approve)
    {
        await using var harness = Start();
        var page = harness.Page;
        var trip = page.Surface;

        await page.SubmitAsync("Plan a 3-day trip to Cape Town for 2");

        AssertClean(page);
        Assert.Contains("STATE_SNAPSHOT", Events(page));
        Assert.Contains(page.Timeline, i => i is ReasoningItem);
        Assert.Equal("Cape Town", trip.Destination);
        Assert.Equal(3, trip.Days.Count);
        Assert.Equal(2, trip.Travelers);
        var budgetForTwo = trip.Budget;

        await page.SubmitAsync("Find me a hotel in Cape Town");
        var cards = Assert.Single(page.Timeline.OfType<SurfaceItem>());
        Assert.Equal("Taj Cape Town", cards.Surface.Read("/hotels/1/name")!.ToString());

        await cards.ActCommand.ExecuteAsync(Choose(cards, "Taj Cape Town", 2900));

        AssertClean(page);
        Assert.Equal("Taj Cape Town", trip.HotelName);
        Assert.Equal(3, trip.Days.Count);
        Assert.Same(cards, Assert.Single(page.Timeline.OfType<SurfaceItem>()));
        Assert.Equal("✓ Chosen", cards.Surface.Read("/hotels/1/buttonLabel")!.ToString());
        Assert.Contains("a2uiAction", page.Wire.Last(w => w.IsRequest).Detail);

        // The user's edit reaches the agent as shared state, and the hotel survives the update.
        trip.Travelers = 4;
        Assert.True(trip.IsEdited);
        await page.SubmitAsync("Update the budget");

        AssertClean(page);
        Assert.False(trip.IsEdited);
        Assert.Equal(4, trip.Travelers);
        Assert.NotEqual(budgetForTwo, trip.Budget);
        Assert.Equal("Taj Cape Town", trip.HotelName);

        var run = page.SubmitAsync("Book it");
        await Until(() => page.Timeline.OfType<ApprovalItem>().Any());
        var approval = page.Timeline.OfType<ApprovalItem>().Single();
        Assert.False(trip.CanEdit);
        Assert.Contains("Cape Town", approval.Arguments);
        Assert.DoesNotContain("a2uiAction", page.Wire.Last(w => w.IsRequest).Detail);
        (approve ? approval.ApproveCommand : approval.RejectCommand).Execute(null);
        await run;

        AssertClean(page);
        Assert.True(trip.CanEdit);
        Assert.Equal(approve, trip.IsBooked);
        Assert.Contains(approve ? "booked!" : "haven't booked", Reply(page));

        await page.SubmitAsync("Add a day");
        AssertClean(page);
        Assert.Equal(4, trip.Days.Count);

        // Moving the trip to another city leaves the hotel behind.
        await page.SubmitAsync("Plan a 2-day trip to Durban");
        AssertClean(page);
        Assert.Equal("Durban", trip.Destination);
        Assert.Equal(2, trip.Days.Count);
        Assert.False(trip.HasHotel);
    }

    [AvaloniaFact]
    public async Task Concierge_asks_for_what_is_missing()
    {
        await using var harness = Start();
        var page = harness.Page;

        await page.SubmitAsync("Book it");
        Assert.Contains("nothing to book", Reply(page));

        await page.SubmitAsync("Plan a trip");
        Assert.Contains("Where to?", Reply(page));
        AssertClean(page);
    }

    private static A2UIUserAction Choose(SurfaceItem cards, string hotel, decimal price) => new(
        "choose_hotel",
        cards.Surface.SurfaceId,
        "hotel-choose",
        new JsonObject
        {
            ["hotelName"] = hotel,
            ["pricePerNight"] = price,
            ["city"] = cards.Surface.Read("/city")!.ToString(),
        },
        DateTimeOffset.UtcNow.ToString("O"));

    [AvaloniaFact]
    public async Task Tool_calls_stay_rolled_up_and_keep_their_detail()
    {
        await using var harness = Start();
        var page = harness.Page;

        await page.SubmitAsync("What's the weather in Cape Town?");

        var call = Assert.Single(page.Timeline.OfType<ToolCallItem>());
        Assert.False(call.IsExpanded);
        Assert.True(call.IsCompleted);
        Assert.Equal("Weather check", call.Title);
        Assert.Contains("Cape Town", call.Arguments);
        Assert.Contains("temperatureC", call.Result);
        Assert.Equal("", page.Usage);
    }

    [AvaloniaFact]
    public async Task Stop_cancels_a_streaming_run()
    {
        await using var harness = Start();
        var page = harness.Page;

        var run = page.SubmitAsync("hello");
        await Until(() => page.Timeline.OfType<AssistantMessageItem>().Any());
        page.StopCommand.Execute(null);
        await run;

        Assert.Equal("Stopped", page.Status);
        Assert.False(page.IsRunning);
    }

    [AvaloniaFact]
    public async Task Stopping_at_an_approval_leaves_the_thread_usable()
    {
        await using var harness = Start();
        var page = harness.Page;
        await page.SubmitAsync("Plan a trip to Paris");

        var run = page.SubmitAsync("Book it");
        await Until(() => page.Timeline.OfType<ApprovalItem>().Any());
        page.StopCommand.Execute(null);
        await run;
        Assert.Equal("Stopped", page.Status);

        // The booking card says it was stopped, and does not claim to have completed.
        var call = page.Timeline.OfType<ToolCallItem>().Last();
        Assert.Equal("book_trip", call.Name);
        Assert.Equal("stopped", call.Status);
        Assert.True(call.IsAbandoned);
        Assert.False(call.IsCompleted);
        Assert.All(page.Timeline.OfType<ToolCallItem>().SkipLast(1), c => Assert.True(c.IsCompleted));

        await page.SubmitAsync("hello");
        AssertClean(page);
        Assert.Equal("stopped", call.Status);
    }

    [AvaloniaFact]
    public async Task Approval_continuation_uses_the_server_address_from_the_start_of_the_run()
    {
        await using var harness = Start();
        var page = harness.Page;
        await page.SubmitAsync("Plan a trip to Paris");

        var run = page.SubmitAsync("Book it");
        await Until(() => page.Timeline.OfType<ApprovalItem>().Any());
        harness.Main.ServerUrl = "htt";
        page.Timeline.OfType<ApprovalItem>().Single().ApproveCommand.Execute(null);
        await run;

        AssertClean(page);
        Assert.True(page.Surface.IsBooked);
    }

    [AvaloniaFact]
    public async Task Stop_just_before_an_approval_appears_ends_the_run()
    {
        await using var harness = Start();
        var page = harness.Page;
        await page.SubmitAsync("Plan a trip to Paris");

        // The first callback after RUN_FINISHED is the flush that precedes the approval.
        var sent = page.Wire.Count;
        harness.BeforePost = () =>
        {
            if (page.Wire.Count > sent && page.Wire[^1].Type == "RUN_FINISHED")
            {
                harness.BeforePost = null;
                page.StopCommand.Execute(null);
            }
        };
        var run = page.SubmitAsync("Book it");
        await Until(() => run.IsCompleted);

        Assert.Equal("Stopped", page.Status);
        Assert.DoesNotContain(page.Timeline.OfType<ApprovalItem>(), a => a.IsOpen);
        Assert.True(page.Surface.CanEdit);
    }

    [AvaloniaFact]
    public async Task Unreachable_server_is_explained()
    {
        await using var harness = Start();
        harness.Main.ServerUrl = "http://127.0.0.1:1";
        var page = harness.Page;

        await page.SubmitAsync("hello");

        Assert.Equal("Failed", page.Status);
        Assert.Contains(page.Timeline.OfType<NoticeItem>(), n => n.Text.Contains("Cannot reach"));
    }

    [AvaloniaFact]
    public async Task Editing_the_server_address_during_a_failing_run_is_harmless()
    {
        await using var harness = Start();
        harness.Main.ServerUrl = "http://127.0.0.1:1";
        var page = harness.Page;
        harness.BeforePost = () => harness.Main.ServerUrl = "htt";

        await page.SubmitAsync("hello");

        Assert.Equal("Failed", page.Status);
        Assert.Contains(page.Timeline.OfType<NoticeItem>(), n => n.Text.Contains("http://127.0.0.1:1/"));
    }
}
