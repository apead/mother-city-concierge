using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.AI;
using AGUI.A2UI.Avalonia;

namespace AGUIShowcase.Desktop.ViewModels;

/// <summary>Something shown in the conversation column.</summary>
public abstract class TimelineItem : ObservableObject;

public sealed class UserMessageItem(string text) : TimelineItem
{
    public string Text { get; } = text;
}

public sealed partial class AssistantMessageItem : TimelineItem
{
    [ObservableProperty]
    public partial string Text { get; set; } = "";
}

public sealed partial class ReasoningItem : TimelineItem
{
    [ObservableProperty]
    public partial string Text { get; set; } = "";

    [ObservableProperty]
    public partial bool IsExpanded { get; set; } = true;

    [ObservableProperty]
    public partial string Header { get; set; } = "Thinking…";
}

/// <summary>A tool call, shown rolled up until the user opens it.</summary>
public sealed partial class ToolCallItem(string name) : TimelineItem
{
    public string Name { get; } = name;

    /// <summary>What the call does, in words.</summary>
    public string Title => Name switch
    {
        "update_itinerary" => "Itinerary update",
        "search_hotels" => "Hotel search",
        "select_hotel" => "Hotel choice",
        "book_trip" => "Trip booking",
        "get_weather" => "Weather check",
        _ => Name,
    };

    [ObservableProperty]
    public partial string Arguments { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    public partial string? Result { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Icon))]
    public partial bool IsCompleted { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "calling…";

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    /// <summary>The turn ended before a result arrived.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Icon))]
    public partial bool IsAbandoned { get; private set; }

    public string Icon => IsCompleted ? "✓" : IsAbandoned ? "✕" : "…";

    /// <summary>Settles a call that will never get its result.</summary>
    public void Abandon(string status)
    {
        if (!IsCompleted && !IsAbandoned)
        {
            Status = status;
            IsAbandoned = true;
        }
    }

    public bool HasResult => Result is not null;
}

/// <summary>A banner for lifecycle information, such as a stopped or failed run.</summary>
public sealed class NoticeItem(string icon, string text, bool isError = false) : TimelineItem
{
    public string Icon { get; } = icon;

    public string Text { get; } = text;

    public bool IsError { get; } = isError;
}

/// <summary>Interface drawn by the agent as an A2UI surface.</summary>
public sealed class SurfaceItem(A2UISurfaceState surface, Func<A2UIUserAction, Task> act) : TimelineItem
{
    public A2UISurfaceState Surface { get; } = surface;

    public IAsyncRelayCommand<A2UIUserAction> ActCommand { get; } =
        new AsyncRelayCommand<A2UIUserAction>(action => action is null ? Task.CompletedTask : act(action));
}

/// <summary>A request that paused the run and waits for the user.</summary>
public abstract partial class PendingRequestItem : TimelineItem
{
    private readonly TaskCompletionSource<AIContent> _response = new();

    public Task<AIContent> Response => _response.Task;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen))]
    public partial string? Outcome { get; set; }

    public bool IsOpen => Outcome is null;

    protected void Complete(AIContent content, string outcome)
    {
        if (_response.TrySetResult(content))
        {
            Outcome = outcome;
        }
    }

    public void Abandon()
    {
        if (_response.TrySetCanceled())
        {
            Outcome = "Abandoned";
        }
    }
}

public sealed partial class ApprovalItem(ToolApprovalRequestContent request) : PendingRequestItem
{
    public string ToolName => (request.ToolCall as FunctionCallContent)?.Name ?? "tool";

    public string Arguments => (request.ToolCall as FunctionCallContent)?.Arguments is { } arguments
        ? string.Join(Environment.NewLine, arguments.Select(a => $"{a.Key}: {a.Value}"))
        : "";

    [RelayCommand]
    private void Approve() => Complete(request.CreateResponse(true), "✔ Approved");

    [RelayCommand]
    private void Reject() => Complete(request.CreateResponse(false, "Rejected by the user"), "✖ Rejected");
}
