using System.Runtime.CompilerServices;
using System.Text.Json;
using AGUI.Abstractions;
using Microsoft.Extensions.AI;

namespace AGUIShowcase.AgentServer;

/// <summary>
/// Works around a bug in AGUI.Server 1.0.1: when the client declares any frontend tool (the web
/// app declares <c>change_theme</c> and <c>highlight_day</c>), a server tool approval such as
/// <c>book_trip</c> ends the run with <c>RUN_FINISHED { outcome: "success" }</c> instead of
/// <c>"interrupt"</c>. The client then never shows Approve/Deny, and the next message fails because
/// the history holds a tool call with no result.
/// </summary>
/// <remarks>
/// Fixed upstream in ag-ui-protocol/ag-ui (commit aa4f037fd, "keep server approval interrupts when
/// client tools are declared") but not released as of 1.0.1. Delete this class once the AGUI
/// packages move past 1.0.1.
/// </remarks>
internal sealed class ApprovalInterruptWorkaround(IReadOnlyCollection<string> clientToolNames)
{
    private static readonly JsonElement s_approvalSchema = JsonDocument.Parse("""
        { "type": "object", "properties": { "approved": { "type": "boolean" } }, "required": ["approved"] }
        """).RootElement.Clone();

    private readonly List<AGUIInterrupt> _approvals = [];

    /// <summary>Records server tool approvals as the model's updates stream past.</summary>
    public async IAsyncEnumerable<ChatResponseUpdate> ObserveAsync(
        IAsyncEnumerable<ChatResponseUpdate> updates,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var update in updates.WithCancellation(cancellationToken))
        {
            foreach (var content in update.Contents)
            {
#pragma warning disable MEAI001 // RequiresConfirmation is experimental in Microsoft.Extensions.AI.
                if (content is ToolApprovalRequestContent { ToolCall: FunctionCallContent call, RequiresConfirmation: true } request
                    && !clientToolNames.Contains(call.Name))
#pragma warning restore MEAI001
                {
                    // The same shape AGUI.Server builds for an approval interrupt.
                    _approvals.Add(new AGUIInterrupt
                    {
                        Id = request.RequestId,
                        Reason = "tool_call",
                        ToolCallId = call.CallId,
                        Message = $"Approval required for tool call: {call.Name}",
                        ResponseSchema = s_approvalSchema,
                    });
                }
            }

            yield return update;
        }
    }

    /// <summary>Turns a run that wrongly finished with success into the interrupt it should have been.</summary>
    public async IAsyncEnumerable<BaseEvent> FixAsync(
        IAsyncEnumerable<BaseEvent> events,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var evt in events.WithCancellation(cancellationToken))
        {
            if (evt is RunFinishedEvent { Outcome: RunFinishedSuccessOutcome } finished && _approvals.Count > 0)
            {
                yield return new RunFinishedEvent
                {
                    ThreadId = finished.ThreadId,
                    RunId = finished.RunId,
                    Outcome = new RunFinishedInterruptOutcome { Interrupts = [.. _approvals] },
                    Usage = finished.Usage,
                };
                continue;
            }

            yield return evt;
        }
    }
}
