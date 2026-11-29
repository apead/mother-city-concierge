using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia.Controls;

namespace AGUI.A2UI.Avalonia;

/// <summary>
/// A user interaction on a surface, in the shape the AG-UI A2UI middleware expects under
/// <c>RunAgentInput.forwardedProps.a2uiAction.userAction</c>.
/// </summary>
public sealed record A2UIUserAction(
    string Name, string SurfaceId, string SourceComponentId, JsonObject Context, string Timestamp)
{
    public JsonObject ToForwardedProps() => new()
    {
        ["a2uiAction"] = new JsonObject
        {
            ["userAction"] = new JsonObject
            {
                ["name"] = Name,
                ["surfaceId"] = SurfaceId,
                ["sourceComponentId"] = SourceComponentId,
                ["timestamp"] = Timestamp,
                ["context"] = Context.DeepClone(),
            },
        },
    };
}

/// <summary>
/// What a catalog component needs to build one node: its definition, the data it is scoped to,
/// and helpers for bindings, children and actions.
/// </summary>
public sealed class A2UINodeContext
{
    private readonly A2UIRenderPass _pass;
    private readonly int _depth;

    internal A2UINodeContext(A2UIRenderPass pass, JsonObject definition, string id, string dataScope, int depth)
    {
        _pass = pass;
        Definition = definition;
        Id = id;
        DataScope = dataScope;
        _depth = depth;
    }

    public JsonObject Definition { get; }

    public string Id { get; }

    /// <summary>JSON pointer that relative paths resolve against, such as <c>/hotels/0</c>.</summary>
    public string DataScope { get; }

    /// <summary>A literal property, or the data a <c>{ "path": ... }</c> binding points to.</summary>
    public JsonNode? Resolve(string property) => ResolveValue(Definition[property]);

    public string? Text(string property) => Resolve(property) switch
    {
        null => null,
        JsonValue value when value.TryGetValue<string>(out var text) => text,
        var node => node.ToJsonString(),
    };

    public double? Number(string property) =>
        Resolve(property) is JsonValue value &&
        double.TryParse(value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? number
            : null;

    /// <summary>Builds the component whose id is held in <paramref name="property"/>.</summary>
    public Control? Child(string property = "child") =>
        A2UIJson.String(Definition[property]) is { } id ? _pass.Build(id, DataScope, _depth + 1) : null;

    /// <summary>
    /// Builds the children: a list of ids, or a template <c>{ "componentId", "path" }</c> repeated
    /// for each item of an array, with each copy scoped to its item.
    /// </summary>
    public IReadOnlyList<Control> Children()
    {
        IEnumerable<(string? Id, string Scope)> references = Definition["children"] switch
        {
            JsonArray ids => ids.Select(n => (A2UIJson.String(n), DataScope)),
            JsonObject template when A2UIJson.String(template["componentId"]) is { } componentId =>
                Items(componentId, Absolute(A2UIJson.String(template["path"]) ?? "")),
            _ => [],
        };

        return [.. references
            .Select(r => r.Id is null ? null : _pass.Build(r.Id, r.Scope, _depth + 1))
            .OfType<Control>()];
    }

    /// <summary>Raises the node's action. Its context is read now, so it reflects the clicked item.</summary>
    public void Dispatch()
    {
        if (Definition["action"] is not JsonObject action || action["event"] is not JsonObject raised)
        {
            return;
        }

        var context = new JsonObject();
        foreach (var (key, value) in raised["context"] as JsonObject ?? [])
        {
            context[key] = ResolveValue(value)?.DeepClone();
        }

        _pass.Raise(new A2UIUserAction(
            A2UIJson.String(raised["name"]) ?? "action",
            _pass.Surface.SurfaceId,
            Id,
            context,
            DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)));
    }

    private JsonNode? ResolveValue(JsonNode? value) =>
        value is JsonObject binding && A2UIJson.String(binding["path"]) is { } path
            ? _pass.Surface.Read(Absolute(path))
            : value;

    private string Absolute(string path) =>
        path.StartsWith('/') ? path : $"{DataScope.TrimEnd('/')}/{path}";

    private IEnumerable<(string?, string)> Items(string componentId, string path) =>
        _pass.Surface.Read(path) is JsonArray items
            ? Enumerable.Range(0, items.Count).Select(i => ((string?)componentId, $"{path.TrimEnd('/')}/{i}"))
            : [];
}

/// <summary>One drawing of a surface. Limits how much a faulty or hostile surface can create.</summary>
internal sealed class A2UIRenderPass(A2UISurfaceState surface, A2UICatalog catalog, Action<A2UIUserAction> raise)
{
    private const int MaxDepth = 32;
    private int _budget = 2000;

    public A2UISurfaceState Surface { get; } = surface;

    public Action<A2UIUserAction> Raise { get; } = raise;

    public Control? Build(string id, string dataScope, int depth)
    {
        if (depth > MaxDepth || _budget-- <= 0 || Surface.GetComponent(id) is not { } definition)
        {
            return null;
        }

        var type = A2UIJson.String(definition["component"]) ?? "";
        var node = new A2UINodeContext(this, definition, id, dataScope, depth);
        return catalog.Find(type) is { } factory
            ? factory(node)
            : new TextBlock { Text = $"[unsupported component: {type}]", Opacity = 0.6 };
    }
}
