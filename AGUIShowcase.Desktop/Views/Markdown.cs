using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MarkdownInline = Markdig.Syntax.Inlines.Inline;

namespace AGUIShowcase.Desktop.Views;

/// <summary>
/// Shows the agent's Markdown replies in a text block: paragraphs, lists, bold, italics and code.
/// Anything else appears as its plain text.
/// </summary>
public static class Markdown
{
    private const string CodeFont = "Cascadia Mono,Consolas,monospace";

    public static readonly AttachedProperty<string?> TextProperty =
        AvaloniaProperty.RegisterAttached<SelectableTextBlock, string?>("Text", typeof(Markdown));

    static Markdown() => TextProperty.Changed.AddClassHandler<SelectableTextBlock>(Render);

    public static string? GetText(SelectableTextBlock target) => target.GetValue(TextProperty);

    public static void SetText(SelectableTextBlock target, string? value) => target.SetValue(TextProperty, value);

    private static void Render(SelectableTextBlock target, AvaloniaPropertyChangedEventArgs change)
    {
        var inlines = new InlineCollection();
        foreach (var block in Markdig.Markdown.Parse(change.GetNewValue<string?>() ?? ""))
        {
            if (inlines.Count > 0)
            {
                inlines.Add(new Run("\n\n"));
            }

            Add(inlines, block);
        }

        target.Inlines = inlines;
    }

    private static void Add(InlineCollection target, Block block)
    {
        switch (block)
        {
            case ListBlock list:
                var number = int.TryParse(list.OrderedStart, out var start) ? start : 1;
                var first = true;
                foreach (var item in list.OfType<ListItemBlock>())
                {
                    if (!first)
                    {
                        target.Add(new Run("\n"));
                    }

                    target.Add(new Run(list.IsOrdered ? $"{number}. " : "•  "));
                    number++;
                    first = false;
                    AddBlocks(target, item);
                }

                break;
            case LeafBlock { Inline: { } content }:
                foreach (var inline in content)
                {
                    Add(target, inline, FontWeight.Normal, FontStyle.Normal);
                }

                break;
            case LeafBlock code:
                target.Add(new Run(code.Lines.ToString()) { FontFamily = new FontFamily(CodeFont) });
                break;
            case ContainerBlock container:
                AddBlocks(target, container);
                break;
        }
    }

    private static void AddBlocks(InlineCollection target, IEnumerable<Block> blocks)
    {
        var first = true;
        foreach (var child in blocks)
        {
            if (!first)
            {
                target.Add(new Run("\n\n"));
            }

            Add(target, child);
            first = false;
        }
    }

    private static void Add(InlineCollection target, MarkdownInline inline, FontWeight weight, FontStyle style)
    {
        switch (inline)
        {
            case LiteralInline literal:
                target.Add(Styled(literal.Content.ToString(), weight, style));
                break;
            case CodeInline code:
                var run = Styled(code.Content, weight, style);
                run.FontFamily = new FontFamily(CodeFont);
                target.Add(run);
                break;
            case LineBreakInline:
                target.Add(new Run("\n"));
                break;
            case EmphasisInline emphasis:
                foreach (var child in emphasis)
                {
                    Add(target, child,
                        emphasis.DelimiterCount >= 2 ? FontWeight.SemiBold : weight,
                        emphasis.DelimiterCount == 1 ? FontStyle.Italic : style);
                }

                break;
            case ContainerInline container:
                foreach (var child in container)
                {
                    Add(target, child, weight, style);
                }

                break;
            default:
                var text = new StringBuilder().Append(inline).ToString();
                target.Add(Styled(text, weight, style));
                break;
        }
    }

    private static Run Styled(string text, FontWeight weight, FontStyle style) =>
        new(text) { FontWeight = weight, FontStyle = style };
}
