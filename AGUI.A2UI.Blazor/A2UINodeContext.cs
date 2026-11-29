using System.Globalization;
using System.Text.Json.Nodes;

namespace AGUI.A2UI.Blazor;

/// <summary>
/// Everything a catalog component needs to render one A2UI node: its definition, its data scope,
/// and helpers for binding (<c>{ "path": ... }</c>), children (explicit lists and templates),
/// two-way input binding and actions.
/// </summary>
public sealed class A2UINodeContext
{
    internal A2UINodeContext(A2UIRenderScope scope, JsonObject definition, string id, string dataScope, int depth)
    {
        RenderScope = scope;
        Definition = definition;
        Id = id;
        DataScope = dataScope;
        Depth = depth;
    }

    internal A2UIRenderScope RenderScope { get; }

    public A2UISurfaceState Surface => RenderScope.Surface;

    public JsonObject Definition { get; }

    public string Id { get; }

    /// <summary>The component type name, e.g. "Text" or "Row".</summary>
    public string ComponentType => Definition["component"]?.GetValue<string>() ?? "";

    /// <summary>JSON pointer that relative paths resolve against ("" at the surface root, "/hotels/0" inside a template).</summary>
    public string DataScope { get; }

    internal int Depth { get; }

    public bool Disabled => RenderScope.Disabled;

    // ---- binding ------------------------------------------------------------------------------

    /// <summary>
    /// Resolves a property: a literal value, or a data binding <c>{ "path": "/abs" | "rel" }</c>
    /// read from the data model. (v0.8-style <c>literalString</c> etc. are accepted too.)
    /// </summary>
    public JsonNode? Resolve(string property) => ResolveValue(Definition[property]);

    public JsonNode? ResolveValue(JsonNode? value) => value switch
    {
        JsonObject o when o["path"] is JsonValue p && p.TryGetValue<string>(out var path) => Surface.Read(AbsolutePath(path)),
        JsonObject o when o["literalString"] is { } s => s,
        JsonObject o when o["literalNumber"] is { } n => n,
        JsonObject o when o["literalBoolean"] is { } b => b,
        _ => value,
    };

    public string? String(string property) => AsString(Resolve(property));

    public double? Number(string property) => Resolve(property) switch
    {
        JsonValue v when v.TryGetValue<double>(out var d) => d,
        JsonValue v when v.TryGetValue<string>(out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null,
    };

    public bool? Bool(string property) => Resolve(property) switch
    {
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<string>(out var s) && bool.TryParse(s, out var parsed) => parsed,
        _ => null,
    };

    /// <summary>The absolute data path a property is bound to, or null if it holds a literal.</summary>
    public string? BoundPath(string property) =>
        Definition[property] is JsonObject o && o["path"] is JsonValue p && p.TryGetValue<string>(out var path)
            ? AbsolutePath(path)
            : null;

    /// <summary>Two-way binding: writes an input's value to the data path its property is bound to.</summary>
    public void Write(string property, JsonNode? value)
    {
        if (BoundPath(property) is { } path)
        {
            Surface.Write(path, value);
            RenderScope.NotifyChanged();
        }
    }

    public string AbsolutePath(string path) =>
        path.StartsWith('/') ? path : $"{DataScope.TrimEnd('/')}/{path}";

    // ---- children -----------------------------------------------------------------------------

    /// <summary>The single child id held in <paramref name="property"/> (e.g. Card.child, Button.child).</summary>
    public string? ChildId(string property = "child") => Definition[property] is JsonValue v && v.TryGetValue<string>(out var id) ? id : null;

    /// <summary>
    /// Children: either an explicit list of ids, or a template
    /// <c>{ "componentId": "...", "path": "/items" }</c> repeated once per array item, with each
    /// repetition scoped to its item (so relative paths bind to that item).
    /// </summary>
    public IReadOnlyList<A2UIChildRef> Children(string property = "children")
    {
        switch (Definition[property])
        {
            case JsonArray list:
                return [.. list.Select(n => n is JsonValue v && v.TryGetValue<string>(out var id) ? new A2UIChildRef(id, DataScope) : null)
                    .OfType<A2UIChildRef>()];

            case JsonObject { } template when template["componentId"]?.GetValue<string>() is { } componentId:
                var path = template["path"]?.GetValue<string>();
                var itemsPath = path is null ? DataScope : AbsolutePath(path);
                return Surface.Read(itemsPath) is JsonArray items
                    ? [.. Enumerable.Range(0, items.Count).Select(i => new A2UIChildRef(componentId, $"{itemsPath.TrimEnd('/')}/{i}"))]
                    : [];

            // v0.8 shape: { "explicitList": [...] } / { "template": { "componentId", "dataBinding" } }
            case JsonObject legacy when legacy["explicitList"] is JsonArray explicitList:
                return [.. explicitList.Select(n => new A2UIChildRef(n!.GetValue<string>(), DataScope))];

            default:
                return [];
        }
    }

    // ---- actions ------------------------------------------------------------------------------

    public bool HasAction(string property = "action") => Definition[property] is JsonObject;

    /// <summary>
    /// Resolves the action's context (bindings are read at click time, so form values are current)
    /// and raises it as an <see cref="A2UIUserAction"/>.
    /// </summary>
    public Task DispatchActionAsync(string property = "action")
    {
        if (Definition[property] is not JsonObject action)
        {
            return Task.CompletedTask;
        }

        // v0.9: { "event": { "name", "context": { key: literal | { path } } } }; v0.8: { "name", "context": [...] }
        var evt = action["event"] as JsonObject ?? action;
        var name = evt["name"]?.GetValue<string>() ?? "action";
        var context = new JsonObject();
        switch (evt["context"])
        {
            case JsonObject map:
                foreach (var (key, value) in map)
                {
                    context[key] = ResolveValue(value)?.DeepClone();
                }

                break;
            case JsonArray pairs:
                foreach (var pair in pairs.OfType<JsonObject>())
                {
                    if (pair["key"]?.GetValue<string>() is { } key)
                    {
                        context[key] = ResolveValue(pair["value"])?.DeepClone();
                    }
                }

                break;
        }

        return RenderScope.RaiseActionAsync(new A2UIUserAction(
            name,
            Surface.SurfaceId,
            Id,
            context,
            DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)));
    }

    private static string? AsString(JsonNode? node) => node switch
    {
        null => null,
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        JsonValue v when v.TryGetValue<double>(out var d) => d.ToString(CultureInfo.InvariantCulture),
        JsonValue v when v.TryGetValue<bool>(out var b) => b ? "true" : "false",
        _ => node.ToJsonString(),
    };
}

/// <summary>A child to render: the component id and the data scope it binds against.</summary>
public sealed record A2UIChildRef(string Id, string DataScope);

/// <summary>
/// A user interaction on a surface, in the shape the AG-UI A2UI middleware expects under
/// <c>RunAgentInput.forwardedProps.a2uiAction.userAction</c>.
/// </summary>
public sealed record A2UIUserAction(
    string Name,
    string SurfaceId,
    string SourceComponentId,
    JsonObject Context,
    string Timestamp)
{
    /// <summary>Serializes to <c>{ "a2uiAction": { "userAction": { ... } } }</c> for forwardedProps.</summary>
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

/// <summary>Shared by every node of one rendered surface (cascaded by <see cref="A2UISurface"/>).</summary>
internal sealed class A2UIRenderScope(
    A2UISurfaceState surface,
    A2UICatalog catalog,
    Func<A2UIUserAction, Task> onAction,
    Action onChanged,
    bool disabled)
{
    public const int MaxDepth = 32;

    public A2UISurfaceState Surface { get; } = surface;

    public A2UICatalog Catalog { get; } = catalog;

    public bool Disabled { get; } = disabled;

    public Task RaiseActionAsync(A2UIUserAction action) => onAction(action);

    public void NotifyChanged() => onChanged();
}
