using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AGUI.A2UI.Avalonia;

/// <summary>
/// The components an agent may use, each mapped to a native Avalonia control. Cards and buttons
/// carry <c>a2ui-*</c> style classes so the host application can theme them.
/// </summary>
public sealed class A2UICatalog
{
    private readonly Dictionary<string, Func<A2UINodeContext, Control>> _components = new(StringComparer.Ordinal);

    /// <summary>Adds or replaces a component.</summary>
    public A2UICatalog Add(string component, Func<A2UINodeContext, Control> factory)
    {
        _components[component] = factory;
        return this;
    }

    internal Func<A2UINodeContext, Control>? Find(string component) => _components.GetValueOrDefault(component);

    /// <summary>Part of the A2UI basic catalog: Text, Column, Row, Card, Button and Divider.</summary>
    public static A2UICatalog CreateBasic() => new A2UICatalog()
        .Add("Text", Text)
        .Add("Column", Column)
        .Add("Row", Row)
        .Add("Card", Card)
        .Add("Button", Button)
        .Add("Divider", _ => new Separator());

    private static Control Text(A2UINodeContext node)
    {
        var text = new TextBlock { Text = node.Text("text"), TextWrapping = TextWrapping.Wrap };
        (text.FontSize, text.FontWeight, text.Opacity) = node.Text("variant") switch
        {
            "h4" => (17, FontWeight.SemiBold, 1),
            "h5" => (14, FontWeight.SemiBold, 1),
            "caption" => (11.5, FontWeight.Normal, 0.65),
            _ => (13, FontWeight.Normal, 1d),
        };
        return text;
    }

    private static Control Column(A2UINodeContext node)
    {
        var panel = new StackPanel { Spacing = node.Number("gap") ?? 8 };
        panel.Children.AddRange(node.Children());
        return panel;
    }

    private static Control Row(A2UINodeContext node)
    {
        var gap = node.Number("gap") ?? 8;
        var children = node.Children();
        if (node.Text("align") == "center")
        {
            foreach (var child in children)
            {
                child.VerticalAlignment = VerticalAlignment.Center;
            }
        }

        if (node.Text("justify") != "spaceBetween")
        {
            var wrap = new WrapPanel { ItemSpacing = gap, LineSpacing = gap };
            wrap.Children.AddRange(children);
            return wrap;
        }

        // Children at their natural width, with the spare room shared between them.
        var grid = new Grid();
        for (var i = 0; i < children.Count; i++)
        {
            if (i > 0)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MinWidth = gap });
            }

            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            Grid.SetColumn(children[i], i * 2);
            grid.Children.Add(children[i]);
        }

        return grid;
    }

    private static Control Card(A2UINodeContext node)
    {
        var card = new Border { Child = node.Child(), Width = 210 };
        card.Classes.Add("a2ui-card");
        return card;
    }

    private static Control Button(A2UINodeContext node)
    {
        var button = new Button
        {
            Content = node.Child(),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        button.Classes.Add("a2ui-button");
        if (node.Text("variant") == "primary")
        {
            button.Classes.Add("accent");
        }

        button.Click += (_, _) => node.Dispatch();
        return button;
    }
}
