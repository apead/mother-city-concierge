using AGUI.A2UI.Blazor.Components;
using Microsoft.AspNetCore.Components;

namespace AGUI.A2UI.Blazor;

/// <summary>
/// Maps A2UI component names to Razor components. Every component receives a single
/// <c>[Parameter] A2UINodeContext Node</c>. Agents can only render what the catalog contains:
/// unknown component names render as a visible placeholder, never as arbitrary markup.
/// </summary>
public sealed class A2UICatalog
{
    private readonly Dictionary<string, Type> _components = new(StringComparer.Ordinal);

    /// <summary>The A2UI v0.9 basic catalog id.</summary>
    public const string BasicCatalogId = "https://a2ui.org/specification/v0_9/basic_catalog.json";

    /// <summary>A catalog with the basic A2UI components: layout, text, media, buttons and inputs.</summary>
    public static A2UICatalog CreateBasic() => new A2UICatalog()
        .Add<A2UIText>("Text")
        .Add<A2UIImage>("Image")
        .Add<A2UIIcon>("Icon")
        .Add<A2UIFlex>("Row")
        .Add<A2UIFlex>("Column")
        .Add<A2UIFlex>("List")
        .Add<A2UICard>("Card")
        .Add<A2UIButton>("Button")
        .Add<A2UIDivider>("Divider")
        .Add<A2UITextField>("TextField")
        .Add<A2UICheckBox>("CheckBox");

    /// <summary>Registers (or replaces) a component — this is how an app plugs in its own design system.</summary>
    public A2UICatalog Add<TComponent>(string name)
        where TComponent : IComponent
    {
        _components[name] = typeof(TComponent);
        return this;
    }

    public bool TryGet(string name, out Type componentType) => _components.TryGetValue(name, out componentType!);

    public IEnumerable<string> Names => _components.Keys;
}
