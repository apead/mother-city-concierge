using System.Text;
using Microsoft.AspNetCore.Components.AI;
using Microsoft.Extensions.AI;

namespace AGUIShowcase.Web.Services;

internal sealed class ReasoningBlock : ActivityContentBlock
{
    private readonly StringBuilder _text = new();
    public string Text => _text.ToString();
    public void Append(string text) => _text.Append(text);
}

internal sealed class ReasoningBlockHandler : ActivityHandler<ReasoningBlock>
{
    protected override bool TryCreateBlock(BlockMappingContext context, ReasoningBlock state) => Append(context, state);

    protected override bool TryUpdateBlock(BlockMappingContext context, ReasoningBlock state, out bool isCompleted)
    {
        isCompleted = false;
        return Append(context, state);
    }

    private static bool Append(BlockMappingContext context, ReasoningBlock state)
    {
        foreach (var content in context.UnhandledContents)
        {
            if (content is TextReasoningContent { Text.Length: > 0 } reasoning)
            {
                context.MarkHandled(content);
                state.ActivityType = "reasoning";
                state.Append(reasoning.Text);
                return true;
            }
        }

        return false;
    }
}
