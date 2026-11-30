using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AGUI.Server;
using Microsoft.Extensions.AI;

namespace AGUIShowcase.AgentServer;

/// <summary>
/// An offline <see cref="IChatClient"/> that behaves like a tool-calling model for the demo script,
/// so the showcase runs with no API key and no network. It streams reasoning and text token by
/// token and emits real <see cref="FunctionCallContent"/>s, so everything downstream (function
/// invocation, approvals, the AG-UI adapter, the client) is exercised exactly as it would
/// be with a hosted model.
/// </summary>
internal sealed partial class ScriptedTripChatClient : IChatClient
{
    private static readonly ChatClientMetadata s_metadata = new("scripted-demo", defaultModelId: "concierge-offline");

    public void Dispose()
    {
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType == typeof(ChatClientMetadata) ? s_metadata
        : serviceKey is null && serviceType.IsInstanceOfType(this) ? this
        : null;

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        await GetStreamingResponseAsync(messages, options, cancellationToken).ToChatResponseAsync(cancellationToken);

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var history = messages.ToList();
        var state = ReadState(options);
        var turn = new Turn(Guid.NewGuid().ToString("N"));

        IAsyncEnumerable<ChatResponseUpdate> script = history.Count > 0 && history[^1].Role == ChatRole.Tool
            ? RespondToToolResultsAsync(turn, history, cancellationToken)
            : RespondToUserAsync(turn, history.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? "", state, options, cancellationToken);

        await foreach (var update in script.WithCancellation(cancellationToken))
        {
            yield return update;
        }
    }

    // ---- user turns -------------------------------------------------------------------------

    private static async IAsyncEnumerable<ChatResponseUpdate> RespondToUserAsync(
        Turn turn, string text, TripState? state, ChatOptions? options,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var lower = text.ToLowerInvariant();
        var city = FindCity(text) ?? state?.Destination;
        var wantsWeather = lower.Contains("weather", StringComparison.Ordinal) || lower.Contains("forecast", StringComparison.Ordinal);
        var wantsPlan = PlanWords().IsMatch(lower);
        var hasPlan = state?.Days.Count > 0;

        // A click on an A2UI surface, appended by the endpoint as "A2UI user action:\n{json}".
        if (text.StartsWith("A2UI user action:", StringComparison.Ordinal))
        {
            var action = JsonNode.Parse(text["A2UI user action:".Length..]);
            if (action?["name"]?.GetValue<string>() == "choose_hotel" && action["context"] is JsonObject ctx)
            {
                var hotelName = ctx["hotelName"]?.ToString() ?? "";
                await foreach (var u in turn.ReasoningAsync($"The user tapped Choose on {hotelName} in the hotel cards. That's an A2UI action, so I'll record it with select_hotel.", ct))
                {
                    yield return u;
                }

                yield return turn.Call(TripTools.SelectHotel, new()
                {
                    ["hotelName"] = hotelName,
                    ["pricePerNight"] = ctx["pricePerNight"]?.GetValue<decimal>() ?? 0m,
                    ["city"] = ctx["city"]?.ToString() ?? city ?? "",
                    ["surfaceId"] = action["surfaceId"]?.ToString(),
                });
                yield break;
            }

            await foreach (var u in turn.TextAsync("Got it.", ct))
            {
                yield return u;
            }

            yield break;
        }

        if (HotelWords().IsMatch(lower) && city is not null)
        {
            await foreach (var u in turn.ReasoningAsync($"They want somewhere to stay in {city}. search_hotels returns an A2UI surface, so the options appear as cards they can tap.", ct))
            {
                yield return u;
            }

            yield return turn.Call(TripTools.SearchHotels, new() { ["city"] = city });
            yield break;
        }

        if (lower.Contains("book", StringComparison.Ordinal))
        {
            if (!hasPlan)
            {
                await foreach (var u in turn.TextAsync("Happy to book — but there's nothing to book yet! Ask me to **plan a trip** first and I'll fill in the itinerary.", ct))
                {
                    yield return u;
                }

                yield break;
            }

            await foreach (var u in turn.ReasoningAsync($"The user wants to book the {state!.Destination} trip. I have {state.Days.Count} days for {state.Travelers} travellers at about {Money.Format(state.EstimatedBudget)}. Booking needs their approval, so I'll request it via book_trip.", ct))
            {
                yield return u;
            }

            yield return turn.Call(TripTools.BookTrip, new()
            {
                ["destination"] = state.Destination,
                ["travelers"] = state.Travelers,
                ["nights"] = state.Days.Count,
                ["estimatedTotal"] = state.EstimatedBudget,
            });
            yield break;
        }

        if (HasTool(options, TripTools.ChangeTheme) && ThemeWords().IsMatch(lower))
        {
            var mode = lower.Contains("light", StringComparison.Ordinal) ? "light" : "dark";
            var accent = FindAccent(lower);
            await foreach (var u in turn.ReasoningAsync($"They want a different look. change_theme is a frontend tool, so the browser will apply it: mode={mode}{(accent is null ? "" : $", accent={accent}")}.", ct))
            {
                yield return u;
            }

            var args = new Dictionary<string, object?> { ["mode"] = mode };
            if (accent is not null)
            {
                args["accent"] = accent;
            }

            yield return turn.Call(TripTools.ChangeTheme, args);
            yield break;
        }

        if (HasTool(options, TripTools.HighlightDay) && DayNumber().Match(lower) is { Success: true } dayMatch && hasPlan
            && (lower.Contains("show", StringComparison.Ordinal) || lower.Contains("highlight", StringComparison.Ordinal) || lower.Contains("what", StringComparison.Ordinal)))
        {
            yield return turn.Call(TripTools.HighlightDay, new() { ["day"] = int.Parse(dayMatch.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) });
            yield break;
        }

        var isEdit = hasPlan && EditWords().IsMatch(lower);
        if ((wantsPlan || isEdit) && city is not null)
        {
            var days = ParseDays(lower)
                ?? (isEdit && lower.Contains("add a day", StringComparison.Ordinal) ? state!.Days.Count + 1 : (int?)null)
                ?? (isEdit ? state!.Days.Count : 3);
            var travelers = ParseTravelers(lower) ?? state?.Travelers ?? 2;
            var plan = Itineraries.Build(city, Math.Clamp(days, 1, 7), Math.Clamp(travelers, 1, 12));

            await foreach (var u in turn.ReasoningAsync(
                isEdit
                    ? $"They want to change the existing {state!.Destination} plan. I'll rebuild it as {plan.Days.Count} days for {plan.Travelers} and push the whole itinerary through update_itinerary so the panel updates."
                    : $"Planning {plan.Days.Count} days in {plan.Destination} for {plan.Travelers}. I'll mix landmarks, food and one slower day, then write it to the shared itinerary." + (wantsWeather ? " They also asked about the weather, so I'll call get_weather in parallel." : ""),
                ct))
            {
                yield return u;
            }

            var calls = new List<AIContent> { turn.CallContent(TripTools.UpdateItinerary, new() { ["itinerary"] = JsonSerializer.SerializeToElement(plan, ShowcaseJsonContext.Default.TripState) }) };
            if (wantsWeather)
            {
                calls.Add(turn.CallContent(TripTools.GetWeather, new() { ["city"] = plan.Destination }));
            }

            yield return turn.Calls(calls);
            yield break;
        }

        if (wantsWeather && city is not null)
        {
            yield return turn.Call(TripTools.GetWeather, new() { ["city"] = city });
            yield break;
        }

        if (wantsPlan)
        {
            await foreach (var u in turn.TextAsync("I'd love to plan that! **Where to?** Try something like *\"Plan a 3-day trip to Cape Town for 2\"* — I know Cape Town, Durban, Lisbon, Tokyo, Seattle and Paris especially well.", ct))
            {
                yield return u;
            }

            yield break;
        }

        // Only the web app declares the theme tool, so only it hears about it.
        var themeLine = HasTool(options, TripTools.ChangeTheme)
            ? "- 🎨 **Frontend tools** — *\"Switch to dark mode with a purple accent\"*"
            : "";

        await foreach (var u in turn.TextAsync(
            $$"""
            Hi, I'm **Mother City Concierge** 👋 — a travel agent built on **AG-UI for .NET**.

            Here's what I can show you:
            - 🌦️ **Backend tools** — *"What's the weather in Cape Town?"*
            - 🗺️ **Shared state** — *"Plan a 3-day trip to Cape Town for 2"*, then edit the panel on the right
            - ✋ **Human in the loop** — *"Book it"*
            - 🏨 **Generative UI (A2UI)** — *"Find me a hotel in Cape Town"*
            {{themeLine}}
            """, ct))
        {
            yield return u;
        }
    }

    // ---- continuation turns (after tools ran) -----------------------------------------------

    private static async IAsyncEnumerable<ChatResponseUpdate> RespondToToolResultsAsync(
        Turn turn, List<ChatMessage> history, [EnumeratorCancellation] CancellationToken ct)
    {
        var callNames = history
            .SelectMany(m => m.Contents.OfType<FunctionCallContent>())
            .GroupBy(c => c.CallId)
            .ToDictionary(g => g.Key, g => g.Last().Name);

        var results = history[^1].Contents.OfType<FunctionResultContent>().ToList();
        var reply = new StringBuilder();

        foreach (var result in results)
        {
            var name = callNames.GetValueOrDefault(result.CallId, "");
            var json = ToJson(result.Result);
            switch (name)
            {
                case TripTools.GetWeather when json is { ValueKind: JsonValueKind.Object } w:
                    reply.Append(CultureInvariant($"It's **{w.GetProperty("temperatureC").GetInt32()}°C** and {w.GetProperty("conditions").GetString()!.ToLowerInvariant()} in {w.GetProperty("city").GetString()} right now (high {w.GetProperty("highC").GetInt32()}°, low {w.GetProperty("lowC").GetInt32()}°). "));
                    var conditions = w.GetProperty("conditions").GetString()!;
                    reply.Append(conditions.Contains("rain", StringComparison.OrdinalIgnoreCase) || conditions.Contains("shower", StringComparison.OrdinalIgnoreCase)
                        ? "Pack a light jacket! ☔\n\n"
                        : "Great sightseeing weather. 😎\n\n");
                    break;

                case TripTools.UpdateItinerary when json is { ValueKind: JsonValueKind.Object } plan:
                    reply.Append(CultureInvariant($"Your **{plan.GetProperty("days").GetArrayLength()}-day {plan.GetProperty("destination").GetString()}** itinerary is in the panel → (about **{Money.Format(plan.GetProperty("estimatedBudget").GetDecimal())}** for {plan.GetProperty("travelers").GetInt32()}). Edit anything you like, or say **\"book it\"** when you're ready.\n\n"));
                    break;

                case TripTools.BookTrip when json is { ValueKind: JsonValueKind.Object } booking && booking.TryGetProperty("confirmationCode", out var code):
                    reply.Append(CultureInvariant($"🎉 **You're booked!** Confirmation `{code.GetString()}` — {booking.GetProperty("nights").GetInt32()} nights in {booking.GetProperty("destination").GetString()} for {booking.GetProperty("travelers").GetInt32()}. Bon voyage!\n\n"));
                    break;

                case TripTools.BookTrip:
                    reply.Append("No problem — I **haven't booked anything**. Want me to tweak the plan first?\n\n");
                    break;

                case TripTools.SearchHotels:
                    reply.Append("Here are some places to stay — these cards are **A2UI**: the agent described them, your app rendered them natively. Tap **Choose** on one. 🏨\n\n");
                    break;

                case TripTools.SelectHotel when json is { ValueKind: JsonValueKind.Object } hotel:
                    reply.Append(CultureInvariant($"Great pick — **{hotel.GetProperty("name").GetString()}** is in your itinerary at {Money.Format(hotel.GetProperty("pricePerNight").GetDecimal())} a night. Your click travelled back to me as an A2UI user action. ✅\n\n"));
                    break;

                case TripTools.ChangeTheme:
                    reply.Append("Done — the browser applied the new theme. That was a **frontend tool**: I asked, your Blazor app executed it and sent me the result. ✨\n\n");
                    break;

                case TripTools.HighlightDay:
                    reply.Append("Highlighted that day in your itinerary. 👉\n\n");
                    break;

                default:
                    reply.Append("All done.\n\n");
                    break;
            }
        }

        await foreach (var u in turn.TextAsync(reply.ToString().TrimEnd(), ct))
        {
            yield return u;
        }
    }

    // ---- helpers ----------------------------------------------------------------------------

    private static TripState? ReadState(ChatOptions? options)
    {
        if (options is null || !options.TryGetRunAgentInput(out var input)
            || input.State is not { ValueKind: JsonValueKind.Object } state)
        {
            return null;
        }

        try
        {
            return state.Deserialize(ShowcaseJsonContext.Default.TripState);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool HasTool(ChatOptions? options, string name) =>
        options?.Tools?.Any(t => string.Equals(t.Name, name, StringComparison.Ordinal)) == true;

    private static JsonElement? ToJson(object? value) => value switch
    {
        null => null,
        JsonElement e => e,
        string s when s.TrimStart().StartsWith('{') => JsonDocument.Parse(s).RootElement.Clone(),
        string s => JsonSerializer.SerializeToElement(s, ShowcaseJsonContext.Default.String),
        _ => JsonSerializer.SerializeToElement(value, AIJsonUtilities.DefaultOptions.GetTypeInfo(value.GetType())),
    };

    private static string CultureInvariant(FormattableString s) => FormattableString.Invariant(s);

    private static string? FindCity(string text)
    {
        foreach (var city in Itineraries.KnownCities)
        {
            if (text.Contains(city, StringComparison.OrdinalIgnoreCase))
            {
                return city;
            }
        }

        var match = ToCity().Match(text);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static string? FindAccent(string lower) =>
        lower.Contains("purple", StringComparison.Ordinal) || lower.Contains("violet", StringComparison.Ordinal) ? "#7c3aed"
        : lower.Contains("green", StringComparison.Ordinal) ? "#059669"
        : lower.Contains("orange", StringComparison.Ordinal) ? "#ea580c"
        : lower.Contains("pink", StringComparison.Ordinal) ? "#db2777"
        : lower.Contains("blue", StringComparison.Ordinal) ? "#2563eb"
        : lower.Contains("red", StringComparison.Ordinal) ? "#dc2626"
        : null;

    private static int? ParseDays(string lower) =>
        DaysCount().Match(lower) is { Success: true } m ? int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : null;

    private static int? ParseTravelers(string lower) =>
        TravelerCount().Match(lower) is { Success: true } m ? int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : null;

    [GeneratedRegex(@"\b(hotels?|stay|accommodation|where to sleep|place to sleep)\b")]
    private static partial Regex HotelWords();

    [GeneratedRegex(@"\b(plan|trip|itinerary|getaway|visit|holiday|vacation)\b")]
    private static partial Regex PlanWords();

    [GeneratedRegex(@"\b(change|update|add|make it|instead|swap|travell?ers|people|budget|longer|shorter)\b")]
    private static partial Regex EditWords();

    [GeneratedRegex(@"\b(theme|dark|light|accent|colou?r|purple|green|orange|pink|mode)\b")]
    private static partial Regex ThemeWords();

    [GeneratedRegex(@"\bday\s+(\d)\b")]
    private static partial Regex DayNumber();

    [GeneratedRegex(@"(\d+)[\s-]*(day|night)s?\b")]
    private static partial Regex DaysCount();

    [GeneratedRegex(@"(?:for|with)\s+(\d+)(?:\s+(?:people|travell?ers|adults|friends|of us))?\b|(\d+)\s+(?:people|travell?ers|adults)")]
    private static partial Regex TravelerCount();

    [GeneratedRegex(@"\b(?:to|in|for)\s+([A-Z][a-zA-Z]+(?:\s[A-Z][a-zA-Z]+)?)")]
    private static partial Regex ToCity();

    /// <summary>Builds the updates of one assistant response, sharing a message id.</summary>
    private sealed class Turn(string responseId)
    {
        private readonly string _messageId = "msg_" + responseId;
        private int _calls;

        public async IAsyncEnumerable<ChatResponseUpdate> TextAsync(string text, [EnumeratorCancellation] CancellationToken ct)
        {
            foreach (var chunk in Chunks(text))
            {
                await Task.Delay(18, ct);
                yield return new ChatResponseUpdate(ChatRole.Assistant, chunk)
                {
                    MessageId = _messageId,
                    ResponseId = responseId,
                    ModelId = "concierge-offline",
                };
            }

            yield return new ChatResponseUpdate
            {
                Role = ChatRole.Assistant,
                MessageId = _messageId,
                ResponseId = responseId,
                FinishReason = ChatFinishReason.Stop,
                ModelId = "concierge-offline",
            };
        }

        public async IAsyncEnumerable<ChatResponseUpdate> ReasoningAsync(string text, [EnumeratorCancellation] CancellationToken ct)
        {
            foreach (var chunk in Chunks(text))
            {
                await Task.Delay(12, ct);
                yield return new ChatResponseUpdate
                {
                    Role = ChatRole.Assistant,
                    MessageId = "rsn_" + responseId,
                    ResponseId = responseId,
                    ModelId = "concierge-offline",
                    Contents = [new TextReasoningContent(chunk)],
                };
            }
        }

        public FunctionCallContent CallContent(string name, Dictionary<string, object?> args) =>
            new($"call_{responseId[..8]}_{_calls++}", name, args);

        public ChatResponseUpdate Call(string name, Dictionary<string, object?> args) => Calls([CallContent(name, args)]);

        public ChatResponseUpdate Calls(IList<AIContent> calls) => new()
        {
            Role = ChatRole.Assistant,
            MessageId = _messageId,
            ResponseId = responseId,
            ModelId = "concierge-offline",
            FinishReason = ChatFinishReason.ToolCalls,
            Contents = calls,
        };

        private static IEnumerable<string> Chunks(string text)
        {
            // Word-ish chunks (keeping whitespace) so the stream looks like real tokens.
            var start = 0;
            for (var i = 1; i <= text.Length; i++)
            {
                if (i == text.Length || (char.IsWhiteSpace(text[i - 1]) && !char.IsWhiteSpace(text[i])))
                {
                    yield return text[start..i];
                    start = i;
                }
            }
        }
    }
}
