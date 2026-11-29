using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using AGUI.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.AI;
using AGUI.A2UI.Avalonia;
using AGUIShowcase.Desktop.Services;
using AGUIShowcase.Desktop.Model;

namespace AGUIShowcase.Desktop.ViewModels;

/// <summary>One line of the protocol inspector.</summary>
public sealed record WireEntry(string Direction, string Type, string Summary, string Detail)
{
    public bool IsRequest => Direction == "▲";
}

/// <summary>
/// A scenario's conversation. Turns the ordered stream of AG-UI events into timeline items,
/// surface updates and inspector entries.
/// </summary>
public sealed partial class ScenarioViewModel : ObservableObject, IRunObserver
{
    private static readonly JsonSerializerOptions Json = AgentProtocol.CreateJsonOptions();
    private static readonly JsonSerializerOptions Indented = new(Json) { WriteIndented = true };

    private readonly AgentSession _session;
    private readonly Func<Uri> _server;
    private readonly Action<Action> _post;

    private readonly Dictionary<string, AssistantMessageItem> _messages = [];
    private readonly Dictionary<string, ReasoningItem> _reasoning = [];
    private readonly Dictionary<string, ToolCallItem> _toolCalls = [];
    private readonly A2UISurfaceStore _surfaces = new();
    private readonly HashSet<string> _shownSurfaces = [];
    private JsonNode? _state;
    private CancellationTokenSource? _run;
    private long _inputTokens;
    private long _outputTokens;

    /// <param name="post">Runs an action on the UI thread, preserving order.</param>
    public ScenarioViewModel(Scenario scenario, HttpClient http, Func<Uri> server, Action<Action> post)
    {
        Info = scenario;
        _session = new AgentSession(http);
        _server = server;
        _post = post;
        ThreadId = _session.ThreadId;
    }

    public Scenario Info { get; }

    /// <summary>The itinerary panel beside the conversation.</summary>
    public TripSurface Surface { get; } = new();

    public ObservableCollection<TimelineItem> Timeline { get; } = [];

    public ObservableCollection<WireEntry> Wire { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    public partial string Draft { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand), nameof(SuggestCommand), nameof(StopCommand), nameof(ClearCommand))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial WireEntry? SelectedWireEntry { get; set; }

    [ObservableProperty]
    public partial string StateText { get; set; } = "No state has been exchanged.";

    [ObservableProperty]
    public partial string Status { get; set; } = "Ready";

    [ObservableProperty]
    public partial string Usage { get; set; } = "";

    [ObservableProperty]
    public partial string ThreadId { get; set; }

    partial void OnIsRunningChanged(bool value) => Surface.CanEdit = !value;

    private bool CanSend => !IsRunning && !string.IsNullOrWhiteSpace(Draft);

    private bool IsIdle => !IsRunning;

    [RelayCommand(CanExecute = nameof(CanSend))]
    private Task Send()
    {
        var text = Draft.Trim();
        Draft = "";
        return SubmitAsync(text);
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task Suggest(string text) => SubmitAsync(text);

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Stop()
    {
        _run?.Cancel();
        foreach (var pending in Timeline.OfType<PendingRequestItem>())
        {
            pending.Abandon();
        }
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void Clear()
    {
        _session.Reset();
        ThreadId = _session.ThreadId;
        Timeline.Clear();
        Wire.Clear();
        _messages.Clear();
        _reasoning.Clear();
        _toolCalls.Clear();
        _surfaces.Clear();
        _shownSurfaces.Clear();
        _state = null;
        _inputTokens = _outputTokens = 0;
        Usage = "";
        Status = "Ready";
        StateText = "No state has been exchanged.";
        Surface.Reset();
    }

    /// <summary>
    /// A click on an A2UI surface. It goes to the agent on a new run, as
    /// <c>forwardedProps.a2uiAction.userAction</c>.
    /// </summary>
    private Task ActOnSurfaceAsync(A2UIUserAction action)
    {
        var label = action.Context["hotelName"] is { } hotel ? $"Chose {hotel}" : action.Name;
        return SubmitAsync(label, JsonSerializer.SerializeToElement(action.ToForwardedProps()));
    }

    /// <summary>Runs a prompt to completion, including any questions the agent asks along the way.</summary>
    public async Task SubmitAsync(string text, JsonElement? forwardedProps = null)
    {
        if (IsRunning)
        {
            return;
        }

        IsRunning = true;
        using var run = new CancellationTokenSource();
        _run = run;
        Timeline.Add(new UserMessageItem(text));
        var message = new ChatMessage(ChatRole.User, text);
        var checkpoint = _session.History.Count;
        var completed = false;
        Uri? server = null;

        try
        {
            while (true)
            {
                Status = "Running…";
                var state = Surface.CaptureState();
                _state = JsonNode.Parse(state.GetRawText());
                ShowState();

                server = _server();
                var token = run.Token;

                // Stream off the UI thread; observer callbacks are posted back in order.
                var address = server;
                var forwarded = forwardedProps;
                var requests = await Task.Run(
                    () => _session.RunAsync(address, message, state, forwarded, this, token), token);
                await FlushAsync();
                // Stop may have been clicked meanwhile, with no approval on screen yet to abandon.
                token.ThrowIfCancellationRequested();
                forwardedProps = null; // Delivered: a resumed run must not repeat the click.

                if (requests.Count == 0)
                {
                    break;
                }

                Status = "Waiting for you";
                var pending = requests.Select(r => new ApprovalItem(r)).ToList();
                foreach (var item in pending)
                {
                    Timeline.Add(item);
                }

                var responses = await Task.WhenAll(pending.Select(p => p.Response));
                run.Token.ThrowIfCancellationRequested();
                message = new ChatMessage(ChatRole.User, [.. responses]);
            }

            if (Status != "Failed")
            {
                Status = "Ready";
                completed = true;
            }
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested)
        {
            Post(() =>
            {
                Status = "Stopped";
                Timeline.Add(new NoticeItem("⏹", "Run stopped."));
            });
        }
        catch (Exception ex)
        {
            Post(() =>
            {
                Status = "Failed";
                var hint = ex is HttpRequestException { StatusCode: null }
                    ? $"Cannot reach the agent server at {server}. Is the agent server running?"
                    : ex.Message;
                Timeline.Add(new NoticeItem("⚠", hint, isError: true));
            });
        }
        finally
        {
            // A turn abandoned part-way (say, at an approval) must not stay in the history.
            if (!completed)
            {
                _session.Truncate(checkpoint);
                Post(AbandonUnfinished);
            }

            await FlushAsync();
            _run = null;
            IsRunning = false;
        }
    }

    /// <summary>Nothing more is coming for the cards still waiting on this turn.</summary>
    private void AbandonUnfinished()
    {
        var status = Status == "Stopped" ? "stopped" : "failed";
        foreach (var call in _toolCalls.Values)
        {
            call.Abandon(status);
        }

        foreach (var thought in _reasoning.Values)
        {
            thought.Header = "Thought process";
        }
    }

    /// <summary>Completes once every callback posted so far has run.</summary>
    private Task FlushAsync()
    {
        var done = new TaskCompletionSource();
        Post(done.SetResult);
        return done.Task;
    }

    // Everything below handles the run's callbacks.

    private void Post(Action action) => _post(action);

    void IRunObserver.OnRequest(RunAgentInput input)
    {
        var detail = JsonSerializer.Serialize(input, Indented);
        var summary = $"{input.Messages?.Count ?? 0} messages, {input.Tools?.Count ?? 0} tools" +
                      (input.Resume is { Count: > 0 } ? ", resume" : "") +
                      (input.State is { ValueKind: JsonValueKind.Object } ? ", state" : "");
        Post(() => Wire.Add(new WireEntry("▲", "RunAgentInput", summary, detail)));
    }

    void IRunObserver.OnEvent(BaseEvent protocolEvent)
    {
        var node = JsonSerializer.SerializeToNode(protocolEvent, Json)!.AsObject();
        var type = node["type"]?.GetValue<string>() ?? protocolEvent.GetType().Name;
        var summary = string.Join("  ", node
            .Where(p => p.Key is "delta" or "toolCallName" or "stepName" or "name" or "message" or "activityType")
            .Select(p => p.Value is JsonValue v && v.TryGetValue<string>(out var s) ? s.ReplaceLineEndings(" ") : p.Value?.ToJsonString()));
        var entry = new WireEntry("▼", type, summary, node.ToJsonString(Indented));

        Post(() =>
        {
            Wire.Add(entry);
            Reduce(protocolEvent);
        });
    }

    private void Reduce(BaseEvent protocolEvent)
    {
        switch (protocolEvent)
        {
            case RunStartedEvent:
                // Tool calls are kept: a resumed run repeats the one it paused on.
                _messages.Clear();
                _reasoning.Clear();
                break;

            case TextMessageStartEvent e:
                Message(e.MessageId).Text = "";
                break;
            case TextMessageContentEvent e:
                Message(e.MessageId).Text += e.Delta;
                break;

            case ReasoningMessageContentEvent e:
                Reasoning(e.MessageId).Text += e.Delta;
                break;
            case ReasoningMessageEndEvent e when _reasoning.TryGetValue(e.MessageId ?? "", out var thought):
                thought.Header = "Thought process";
                thought.IsExpanded = false;
                break;

            case ToolCallStartEvent e:
                if (_toolCalls.TryGetValue(e.ToolCallId ?? "", out var repeated))
                {
                    repeated.Arguments = "";
                }
                else
                {
                    var call = new ToolCallItem(e.ToolCallName ?? "tool");
                    _toolCalls[e.ToolCallId ?? ""] = call;
                    Timeline.Add(call);
                }

                break;
            case ToolCallArgsEvent e when _toolCalls.TryGetValue(e.ToolCallId ?? "", out var streaming):
                streaming.Arguments += e.Delta;
                break;
            case ToolCallEndEvent e when _toolCalls.TryGetValue(e.ToolCallId ?? "", out var ended) && !ended.IsCompleted:
                ended.Status = "waiting for result";
                break;
            case ToolCallResultEvent e:
                CompleteToolCall(e.ToolCallId ?? "", e.Content.ToString() ?? "");
                break;

            case StateSnapshotEvent e when e.Snapshot is { } snapshot:
                _state = JsonNode.Parse(snapshot.GetRawText());
                PublishState();
                break;
            case StateDeltaEvent e when e.Delta is { } delta:
                try
                {
                    _state = JsonPatch.Apply(_state, delta);
                    PublishState();
                }
                catch (InvalidOperationException ex)
                {
                    Timeline.Add(new NoticeItem("⚠", $"Ignored a state delta: {ex.Message}", isError: true));
                }

                break;

            case ActivitySnapshotEvent { ActivityType: A2UIWire.ActivityType, Content: { } operations }:
                ShowSurfaces(operations);
                break;
            case RunFinishedEvent e:
                foreach (var usage in e.Usage ?? [])
                {
                    _inputTokens += (long)(usage.InputTokens ?? 0);
                    _outputTokens += (long)(usage.OutputTokens ?? 0);
                }

                // Not every model reports usage; the offline scripted one does not.
                Usage = _inputTokens + _outputTokens > 0 ? $"Tokens  ↑ {_inputTokens}  ↓ {_outputTokens}" : "";
                break;
            case RunErrorEvent e:
                Status = "Failed";
                Timeline.Add(new NoticeItem("⚠", $"RUN_ERROR {e.Code}: {e.Message}", isError: true));
                break;
        }
    }

    /// <summary>Adds new A2UI surfaces to the conversation; known ones redraw where they are.</summary>
    private void ShowSurfaces(JsonElement operations)
    {
        foreach (var surface in _surfaces.Apply(operations))
        {
            if (_shownSurfaces.Add(surface.SurfaceId))
            {
                Timeline.Add(new SurfaceItem(surface, ActOnSurfaceAsync));
            }
        }
    }

    private AssistantMessageItem Message(string? id) =>
        GetOrAdd(_messages, id ?? "", () => new AssistantMessageItem());

    private ReasoningItem Reasoning(string? id) =>
        GetOrAdd(_reasoning, id ?? "", () => new ReasoningItem());

    private T GetOrAdd<T>(Dictionary<string, T> items, string id, Func<T> create) where T : TimelineItem
    {
        if (!items.TryGetValue(id, out var item))
        {
            items[id] = item = create();
            Timeline.Add(item);
        }

        return item;
    }

    private void CompleteToolCall(string callId, string result)
    {
        if (!_toolCalls.TryGetValue(callId, out var call))
        {
            return;
        }

        result = Unquote(result);
        if (result.Contains(A2UIWire.OperationsKey, StringComparison.Ordinal))
        {
            result = "Returned an A2UI surface, drawn below.";
        }

        call.Result = result;
        call.Status = "completed";
        call.IsCompleted = true;
    }

    /// <summary>A tool that returns text arrives as a JSON string; show the text itself.</summary>
    private static string Unquote(string result)
    {
        if (result.StartsWith('"'))
        {
            try
            {
                return JsonSerializer.Deserialize<string>(result) ?? "";
            }
            catch (JsonException)
            {
            }
        }

        return result;
    }

    private void PublishState()
    {
        ShowState();
        if (_state is null)
        {
            Surface.Reset();
        }
        else
        {
            Surface.ApplyState(JsonSerializer.SerializeToElement(_state));
        }
    }

    private void ShowState() => StateText = _state?.ToJsonString(Indented) ?? "null";

}
