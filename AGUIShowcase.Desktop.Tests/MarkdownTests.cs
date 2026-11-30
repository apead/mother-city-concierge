using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless.XUnit;
using AGUIShowcase.Desktop.Views;

namespace AGUIShowcase.Desktop.Tests;

public class MarkdownTests
{
    [AvaloniaFact]
    public void Ordered_lists_keep_their_starting_number()
    {
        var text = new SelectableTextBlock();
        Markdown.SetText(text, "3. First\n4. Second");

        Assert.Equal("3. First\n4. Second", string.Concat(text.Inlines!.OfType<Run>().Select(run => run.Text)));
    }

    [AvaloniaFact]
    public void Nested_and_container_blocks_have_separating_whitespace()
    {
        var nested = new SelectableTextBlock();
        Markdown.SetText(nested, "- Outer\n  - Inner");
        Assert.Equal("•  Outer\n\n•  Inner", string.Concat(nested.Inlines!.OfType<Run>().Select(run => run.Text)));

        var quote = new SelectableTextBlock();
        Markdown.SetText(quote, "> First\n>\n> Second");
        Assert.Equal("First\n\nSecond", string.Concat(quote.Inlines!.OfType<Run>().Select(run => run.Text)));
    }
}
