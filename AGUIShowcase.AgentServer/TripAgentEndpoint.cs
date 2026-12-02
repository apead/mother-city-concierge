using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AGUI.Abstractions;
using AGUI.Samples.Shared;
using AGUI.Server;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

using JsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace AGUIShowcase.AgentServer;

internal static class TripAgentEndpoint
{
    private const string SystemPrompt = """
        You are Mother City Concierge, an upbeat Cape Town travel-planning agent embedded in a travel-planning app.

        Tools you can use:
        - get_weather: current weather for a city. Use it whenever weather is mentioned.
        - update_itinerary: replace the shared itinerary panel. Call it with the COMPLETE itinerary
          (destination, summary, travelers, estimatedBudget, and every day with 3-4 activities)
          whenever you create or change a plan. Do not paste the itinerary into chat afterwards;
          reply with one or two sentences instead.
        - book_trip: books the current itinerary. Only call it when the user explicitly asks to book.
          A human approval step gates it, so do not ask for confirmation yourself.
        - search_hotels: shows hotels in a city as interactive cards (generative UI). Use it whenever the
          user asks about hotels or where to stay. Don't repeat the hotel list in chat; one sentence is enough.
          Hotel prices and ratings are demo data, not live; unlisted cities use fictional hotels.
        - select_hotel: when you receive "A2UI user action:" with name "choose_hotel", call select_hotel
          with the hotelName, pricePerNight and city from the action's context and the action's surfaceId,
          then confirm briefly.
        - change_theme (frontend): switches the app between "light" and "dark" mode and/or sets an
          accent colour (a CSS colour such as "#7c3aed").
        - highlight_day (frontend): scrolls to and highlights one day of the itinerary.

        All prices and budgets are in South African rand (ZAR). Write amounts like "R12 500";
        never use dollars or another currency.

        If the user sends a photo, say in one sentence what kind of place it shows, suggest a destination
        with the same feel, and plan it with update_itinerary if they asked for a trip.

        Keep answers short, friendly and formatted with Markdown.
        """;

    public static IEndpointConventionBuilder MapTripAgent(this IEndpointRouteBuilder endpoints, string pattern)
    {
        return endpoints.MapPost(pattern, (
            [FromBody] RunAgentInput input,
            [FromServices] IChatClient chatClient,
            [FromServices] IOptions<JsonOptions> jsonOptions,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            // 0. A2UI: a click on a rendered surface arrives as forwardedProps.a2uiAction.userAction.
            //    Like the TypeScript A2UI middleware, append it as a user message the model can act on.
            AppendA2UIUserAction(input);

            // 1. RunAgentInput -> MEAI messages + ChatOptions (client tools are already installed).
            var ctx = input.ToChatRequestContext(jsonOptions.Value.SerializerOptions, TripTools.CreateStreamOptions());

            // 2. Ground the model in the shared state the UI sent with this run.
            ctx.Messages.Insert(0, new ChatMessage(ChatRole.System, SystemPrompt));
            if (input.State is { ValueKind: JsonValueKind.Object } state)
            {
                ctx.Messages.Insert(1, new ChatMessage(ChatRole.System,
                    $"Current shared itinerary state (JSON):\n{state.GetRawText()}"));
            }

            // Ask reasoning models for a summary of their thinking; it streams to the UI as
            // REASONING_* events. Models without reasoning (and the scripted model) ignore it.
            ctx.ChatOptions.Reasoning ??= new ReasoningOptions { Effort = ReasoningEffort.Low, Output = ReasoningOutput.Summary };

            // 3. Add the backend tools next to the frontend tools the client declared. They're built
            //    per run from the shared state the client sent, so update_itinerary can keep the
            //    hotel the user already picked when the model doesn't repeat it.
            ctx.ChatOptions.Tools ??= [];
            foreach (var tool in TripTools.Create(ReadState(input)))
            {
                ctx.ChatOptions.Tools.Add(tool);
            }

            // 4. Stream: IChatClient updates -> AG-UI events -> SSE or protobuf (negotiated).
            //    The workaround restores approval interrupts that AGUI.Server 1.0.1 drops when the
            //    client declares frontend tools; remove it once the packages move past 1.0.1.
            var approvals = new ApprovalInterruptWorkaround([.. input.Tools?.Select(t => t.Name) ?? []]);
            var updates = approvals.ObserveAsync(
                chatClient.GetStreamingResponseAsync(ctx.Messages, ctx.ChatOptions, cancellationToken), cancellationToken);
            var events = approvals.FixAsync(updates.AsAGUIEventStreamAsync(ctx, cancellationToken), cancellationToken);
            return AGUIResults.Events(events, httpContext, cancellationToken);
        });
    }

    private static TripState? ReadState(RunAgentInput input)
    {
        if (input.State is not { ValueKind: JsonValueKind.Object } state)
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

    /// <summary>
    /// Mirrors <c>A2UIMiddleware.processUserAction</c> in the TypeScript SDK: the action becomes a
    /// user message "A2UI user action:\n{json}" with a deterministic id, so a retry of the same run
    /// is not appended twice.
    /// </summary>
    private static void AppendA2UIUserAction(RunAgentInput input)
    {
        if (input.ForwardedProperties is not { ValueKind: JsonValueKind.Object } props
            || !props.TryGetProperty("a2uiAction", out var a2uiAction)
            || a2uiAction.ValueKind != JsonValueKind.Object
            || !a2uiAction.TryGetProperty("userAction", out var userAction)
            || userAction.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var messageId = "a2ui-action-user-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input.RunId ?? "")));
        if (input.Messages.Any(m => m.Id == messageId))
        {
            return;
        }

        input.Messages.Add(new AGUIUserMessage
        {
            Id = messageId,
            Content = "A2UI user action:\n" + userAction.GetRawText(),
        });
    }
}
