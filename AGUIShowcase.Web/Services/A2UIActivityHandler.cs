using AGUI.A2UI.Blazor;
using AGUI.Abstractions;
using Microsoft.AspNetCore.Components.AI;

namespace AGUIShowcase.Web.Services;

internal sealed class A2UIActivityBlock : ActivityContentBlock
{
    public string SurfaceId { get; set; } = "";
}

internal sealed class A2UIActivityHandler : ActivityHandler<A2UIActivityBlock>
{
    private readonly HashSet<string> _shownSurfaces = new(StringComparer.Ordinal);

    protected override bool TryCreateBlock(BlockMappingContext context, A2UIActivityBlock state)
    {
        if (context.Update.RawRepresentation is not ActivitySnapshotEvent { ActivityType: A2UIWire.ActivityType } activity ||
            !activity.Content.TryGetProperty("a2ui_operations", out var operations))
        {
            return false;
        }

        foreach (var operation in operations.EnumerateArray())
        {
            if (operation.TryGetProperty("createSurface", out var create) &&
                create.TryGetProperty("surfaceId", out var id) && id.GetString() is { Length: > 0 } surfaceId)
            {
                context.MarkUpdateHandled();
                if (!_shownSurfaces.Add(surfaceId))
                {
                    return false;
                }

                state.SurfaceId = surfaceId;
                state.ActivityType = A2UIWire.ActivityType;
                return true;
            }
        }

        return false;
    }

    protected override bool TryUpdateBlock(BlockMappingContext context, A2UIActivityBlock state, out bool isCompleted)
    {
        isCompleted = false;
        return false;
    }
}
