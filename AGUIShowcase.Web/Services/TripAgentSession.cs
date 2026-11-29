using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using AGUI.A2UI.Blazor;
using AGUI.Abstractions;
using Microsoft.AspNetCore.Components.AI;
using Microsoft.Extensions.AI;

namespace AGUIShowcase.Web.Services;

/// <summary>
/// One user's conversation with the trip agent (scoped to the Blazor circuit).
/// Everything here is plain Microsoft.Extensions.AI: the agent is an <see cref="IChatClient"/>
/// (<c>AGUIChatClient</c>), messages are <see cref="ChatMessage"/>s, tools are <see cref="AIFunction"/>s.
/// AG-UI specifics — shared state, interrupts, raw events — surface through
/// <see cref="ChatResponseUpdate.RawRepresentation"/> and well-known content types.
/// </summary>
public sealed class TripAgentSession : IDisposable
{
    private static readonly ActivitySource s_activitySource = new("AGUIShowcase.Web");

    private readonly IServiceProvider _services;
    private readonly Dictionary<string, AIFunction> _frontendTools;
    private readonly HashSet<FunctionApprovalBlock> _cancelledApprovals = [];
    private ChatOptions _options;
    private JsonNode _state = new JsonObject();
    private JsonElement? _pendingForwardedProps;
    private int _eventSeq;
    private AgentContext? _context;

    public TripAgentSession(IServiceProvider services)
    {
        _services = services;

        // Frontend tools: the agent can call these, and they run HERE, in the Blazor app.
        // They're declared on ChatOptions.Tools; AGUIChatClient sends them as RunAgentInput.tools.
        _frontendTools = new AIFunction[]
        {
            AIFunctionFactory.Create(ChangeTheme, "change_theme",
                "Changes the look of the web app: light or dark mode and an optional accent colour."),
            AIFunctionFactory.Create(HighlightDay, "highlight_day",
                "Scrolls to and highlights one day of the itinerary in the UI."),
        }.ToDictionary(f => f.Name);

        _options = CreateOptions();
        Agent = CreateAgent();
    }

    public event Action? Changed;

    public UIAgent Agent { get; private set; }

    public List<AgentEventEntry> Events { get; } = [];

    /// <summary>A2UI surfaces the agent has drawn in this conversation.</summary>
    public A2UISurfaceStore Surfaces { get; } = new();

    public TripView Trip { get; private set; } = new();

    public bool IsBusy { get; private set; }

    public bool UseProtobuf { get; set; }

    public WireStats? LastWire { get; private set; }

    public string ThemeMode { get; private set; } = "light";

    public string? Accent { get; private set; }

    public int? HighlightedDay { get; private set; }

    public int RunCount { get; private set; }

    public string StateJson => _state.ToJsonString(new JsonSerializerOptions { WriteIndented = true });

    // ---- user actions -----------------------------------------------------------------------

    public async Task SendAsync(string text)
    {
        await SendAsync(text, image: null);
    }

    /// <summary>
    /// Sends a message, optionally with a photo. Multimodal input is plain MEAI: the image is a
    /// <see cref="DataContent"/> next to the <see cref="TextContent"/>, and AGUIChatClient sends it as
    /// an AG-UI image input part (<c>{ "type": "image", "source": { "type": "data", ... } }</c>).
    /// </summary>
    public async Task SendAsync(string text, DataContent? image)
    {
        if (IsBusy || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var message = image is null
            ? new ChatMessage(ChatRole.User, text)
            : new ChatMessage(ChatRole.User, [new TextContent(text), image]);
        _pendingForwardedProps = null;
        await RequireContext().SendMessageAsync(message);
    }

    /// <summary>
    /// A click on an A2UI surface. It goes to the agent as
    /// <c>RunAgentInput.forwardedProps.a2uiAction.userAction</c> — the same shape the TypeScript
    /// A2UI middleware consumes — on a new run.
    /// </summary>
    public async Task SendA2UIActionAsync(A2UIUserAction action)
    {
        if (IsBusy)
        {
            return;
        }

        _pendingForwardedProps = JsonDocument.Parse(action.ToForwardedProps().ToJsonString()).RootElement.Clone();
        var label = action.Context["hotelName"] is { } hotel ? $"Chose {hotel}" : action.Name;
        await RequireContext().SendMessageAsync(label);
    }

    /// <summary>The user edited the shared state; the next run sends it to the agent.</summary>
    public void EditState(Action<JsonObject> edit)
    {
        if (_state is not JsonObject obj)
        {
            obj = new JsonObject();
            _state = obj;
        }

        edit(obj);
        RefreshTrip();
        Notify();
    }

    public void Cancel()
    {
        if (_context is not null)
        {
            foreach (var block in _context.Turns.SelectMany(turn => turn.ResponseBlocks).OfType<FunctionApprovalBlock>()
                .Where(block => block.Status == ApprovalStatus.Pending))
            {
                _cancelledApprovals.Add(block);
            }

            _ = _context.CancelAsync();
            Notify();
        }
    }

    public bool IsApprovalCancelled(FunctionApprovalBlock block) => _cancelledApprovals.Contains(block);

    public void AttachContext(AgentContext context) => _context = context;

    public void UpdateStatus(ConversationStatus status)
    {
        IsBusy = status is ConversationStatus.Streaming or ConversationStatus.AwaitingInput;
        Notify();
    }

    private AgentContext RequireContext() => _context ?? throw new InvalidOperationException("The conversation is not ready.");

    public void Reset()
    {
        Cancel();
        Events.Clear();
        Surfaces.Clear();
        _cancelledApprovals.Clear();
        _pendingForwardedProps = null;
        _state = new JsonObject();
        _options = CreateOptions(); // new thread id
        Agent.Dispose();
        Agent = CreateAgent();
        _context = null;
        HighlightedDay = null;
        LastWire = null;
        RunCount = 0;
        RefreshTrip();
        Notify();
    }

    // ---- the agent loop ---------------------------------------------------------------------

    private UIAgent CreateAgent() => new(new TripStreamingChatClient(this), options =>
    {
        options.ChatOptions = _options;
        options.AddBlockHandler(new A2UIActivityHandler());
        options.AddBlockHandler(new ReasoningBlockHandler());
        options.AddBlockHandler(new PhotoBlockHandler());
    }, _services.GetRequiredService<ILoggerFactory>());

    internal async IAsyncEnumerable<ChatResponseUpdate> StreamForAgentAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        RunCount++;
        using var activity = s_activitySource.StartActivity("trip-agent turn");
        var stats = new WireStats();
        LastWire = stats;
        WireStats.Current.Value = stats;
        var client = _services.GetRequiredKeyedService<IChatClient>(UseProtobuf ? AgentTransports.Protobuf : AgentTransports.Sse);
        try
        {
            await foreach (var update in client.GetStreamingResponseAsync(WithoutCancelledApprovals(messages), options, cancellationToken))
            {
                LogEvent(update);
                Apply(update);
                Notify();
                yield return update;
            }

            _pendingForwardedProps = null;
        }
        finally
        {
            WireStats.Current.Value = null;
        }
    }

    public void Dispose()
    {
        Agent.Dispose();
    }

    private IEnumerable<ChatMessage> WithoutCancelledApprovals(IEnumerable<ChatMessage> messages)
    {
        // The preview agent retains cancelled approval requests in its history; do not resend
        // unmatched calls when the user starts a subsequent turn.
        var callIds = _cancelledApprovals.Select(block => block.Call?.CallId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var message in messages)
        {
            var contents = message.Contents.Where(content => content switch
            {
                ToolApprovalRequestContent { ToolCall: FunctionCallContent call } => !callIds.Contains(call.CallId),
                FunctionCallContent call => !callIds.Contains(call.CallId),
                _ => true,
            }).ToList();
            if (contents.Count == 0 && message.Contents.Count > 0)
            {
                continue;
            }

            if (contents.Count == message.Contents.Count)
            {
                yield return message;
            }
            else
            {
                var copy = message.Clone();
                copy.Contents = contents;
                yield return copy;
            }
        }
    }

    private void Apply(ChatResponseUpdate update)
    {
        switch (update.RawRepresentation)
        {
            case StateSnapshotEvent snapshot:
                _state = JsonNode.Parse(snapshot.Snapshot.GetRawText()) ?? new JsonObject();
                RefreshTrip();
                break;

            case StateDeltaEvent delta:
                _state = JsonPatch.Apply(_state, delta.Delta);
                RefreshTrip();
                break;

            case ActivitySnapshotEvent { ActivityType: A2UIWire.ActivityType } activity:
                Surfaces.ApplyActivityContent(activity.Content);
                break;
        }
    }

    private void LogEvent(ChatResponseUpdate update)
    {
        if (update.RawRepresentation is not BaseEvent evt)
        {
            return;
        }

        string json;
        try
        {
            json = JsonSerializer.Serialize(evt, AGUIJsonSerializerContext.Default.BaseEvent);
        }
        catch (NotSupportedException)
        {
            json = "{}";
        }

        Events.Add(new AgentEventEntry(++_eventSeq, RunCount, evt.Type, json, DateTimeOffset.Now));
        if (Events.Count > 600)
        {
            Events.RemoveRange(0, Events.Count - 600);
        }
    }

    // ---- frontend tool implementations ------------------------------------------------------

    private string ChangeTheme(
        [Description("\"light\" or \"dark\".")] string mode,
        [Description("Optional CSS accent colour, e.g. \"#7c3aed\".")] string? accent = null)
    {
        ThemeMode = string.Equals(mode, "dark", StringComparison.OrdinalIgnoreCase) ? "dark" : "light";
        if (!string.IsNullOrWhiteSpace(accent))
        {
            Accent = accent;
        }

        Notify();
        return $"Theme set to {ThemeMode}{(Accent is null ? "" : $" with accent {Accent}")}.";
    }

    private string HighlightDay([Description("The 1-based day number.")] int day)
    {
        HighlightedDay = day;
        Notify();
        return $"Day {day} highlighted.";
    }

    // ---- helpers ----------------------------------------------------------------------------

    private ChatOptions CreateOptions() => new()
    {
        Tools = [.. _frontendTools.Values],
        // AG-UI wire fields with no MEAI equivalent go through RawRepresentationFactory: here the
        // shared state rides along on every run as RunAgentInput.state.
        RawRepresentationFactory = _ => new RunAgentInput
        {
            State = JsonDocument.Parse(_state.ToJsonString()).RootElement.Clone(),
            ForwardedProperties = _pendingForwardedProps,
        },
    };

    private void RefreshTrip()
    {
        try
        {
            Trip = _state.Deserialize<TripView>(JsonSerializerOptions.Web) ?? new TripView();
        }
        catch (JsonException)
        {
            Trip = new TripView();
        }
    }

    private void Notify() => Changed?.Invoke();
}

public sealed record AgentEventEntry(int Seq, int Run, string Type, string Json, DateTimeOffset At);

public sealed class TripView
{
    public string? Destination { get; set; }
    public string? Summary { get; set; }
    public int Travelers { get; set; }
    public decimal EstimatedBudget { get; set; }
    public List<TripDayView> Days { get; set; } = [];
    public BookingView? Booking { get; set; }
    public HotelView? Hotel { get; set; }
}

public sealed class HotelView
{
    public string Name { get; set; } = "";
    public string City { get; set; } = "";
    public decimal PricePerNight { get; set; }
}

public sealed class TripDayView
{
    public int Day { get; set; }
    public string Title { get; set; } = "";
    public List<string> Activities { get; set; } = [];
}

public sealed class BookingView
{
    public string ConfirmationCode { get; set; } = "";
    public int Nights { get; set; }
    public decimal Total { get; set; }
}
