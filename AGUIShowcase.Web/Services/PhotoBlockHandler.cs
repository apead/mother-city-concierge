using Microsoft.AspNetCore.Components.AI;
using Microsoft.Extensions.AI;

namespace AGUIShowcase.Web.Services;

internal sealed class PhotoBlock : ActivityContentBlock
{
    public string DataUrl { get; set; } = "";
}

internal sealed class PhotoBlockHandler : ActivityHandler<PhotoBlock>
{
    protected override bool TryCreateBlock(BlockMappingContext context, PhotoBlock state)
    {
        if (context.Update.Role != ChatRole.User)
        {
            return false;
        }

        foreach (var content in context.UnhandledContents)
        {
            if (content is DataContent data && data.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                context.MarkHandled(content);
                state.ActivityType = "photo";
                state.DataUrl = $"data:{data.MediaType};base64,{Convert.ToBase64String(data.Data.Span)}";
                return true;
            }
        }

        return false;
    }

    protected override bool TryUpdateBlock(BlockMappingContext context, PhotoBlock state, out bool isCompleted)
    {
        isCompleted = false;
        return false;
    }
}
