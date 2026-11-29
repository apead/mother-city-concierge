using System.Runtime.CompilerServices;
using System.Text.Json;
using AGUI.Abstractions;
using AGUI.Client;
using Microsoft.Extensions.AI;
using AGUIShowcase.Desktop.Model;

namespace AGUIShowcase.Desktop.Services;

/// <summary>Receives everything that happens during a run, in order.</summary>
public interface IRunObserver
{
    /// <summary>A request is about to be posted to the agent.</summary>
    void OnRequest(RunAgentInput input);

    /// <summary>An AG-UI event arrived.</summary>
    void OnEvent(BaseEvent protocolEvent);
}

/// <summary>
/// One AG-UI conversation: owns the thread id and message history and drives
/// <see cref="AGUIChatClient"/>. Has no UI dependencies.
/// </summary>
public sealed class AgentSession(HttpClient http)
{
    private static readonly JsonSerializerOptions Json = AgentProtocol.CreateJsonOptions();

    private readonly List<ChatMessage> _history = [];

    public string ThreadId { get; private set; } = NewThreadId();

    public IReadOnlyList<ChatMessage> History => _history;

    public void Reset()
    {
        _history.Clear();
        ThreadId = NewThreadId();
    }

    /// <summary>Forgets every message after the first <paramref name="count"/>.</summary>
    public void Truncate(int count) => _history.RemoveRange(count, Math.Max(0, _history.Count - count));

    /// <summary>
    /// Appends <paramref name="message"/> to the conversation and runs the agent.
    /// </summary>
    /// <returns>The tool approvals that paused the run and need an answer.</returns>
    public async Task<IReadOnlyList<ToolApprovalRequestContent>> RunAsync(
        Uri server,
        ChatMessage message,
        JsonElement? state,
        JsonElement? forwardedProps,
        IRunObserver observer,
        CancellationToken cancellationToken)
    {
        var defaults = new AGUIChatClientOptions(http, new Uri(server, AgentProtocol.AgentPath).ToString());
        using var client = new AGUIChatClient(new AGUIChatClientOptions
        {
            // Wrap the SDK's HTTP transport so the app can show the protocol traffic.
            Transport = new ObservingTransport(defaults.Transport, observer),
            JsonSerializerOptions = Json,
        });

        var options = new ChatOptions { ConversationId = ThreadId };

        // AG-UI fields with no Microsoft.Extensions.AI equivalent travel on the raw request.
        if (state is not null || forwardedProps is not null)
        {
            options.RawRepresentationFactory = _ => new RunAgentInput
            {
                State = state,
                ForwardedProperties = forwardedProps,
            };
        }

        List<ChatMessage> request = [.. _history, message];
        List<ChatResponseUpdate> updates = [];

        await foreach (var update in client.GetStreamingResponseAsync(request, options, cancellationToken))
        {
            updates.Add(update);
        }

        cancellationToken.ThrowIfCancellationRequested();

        // Only completed runs join the history, so a cancelled or failed one can simply be retried.
        if (!updates.SelectMany(u => u.Contents).OfType<ErrorContent>().Any())
        {
            _history.Add(message);
            _history.AddMessages(updates);
        }

        return [.. updates.SelectMany(u => u.Contents).OfType<ToolApprovalRequestContent>()];
    }

    private static string NewThreadId() => $"thread_{Guid.NewGuid():N}";

    private sealed class ObservingTransport(IAGUITransport inner, IRunObserver observer) : IAGUITransport
    {
        public async IAsyncEnumerable<BaseEvent> SendAsync(
            RunAgentInput input, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            observer.OnRequest(input);
            await foreach (var item in inner.SendAsync(input, cancellationToken))
            {
                observer.OnEvent(item);
                yield return item;
            }
        }
    }
}
