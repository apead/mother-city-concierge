using System.Text.Json;
using System.Text.Json.Nodes;

namespace AGUI.A2UI.Avalonia;

/// <summary>Wire-level names shared with the A2UI middleware in the other AG-UI SDKs.</summary>
public static class A2UIWire
{
    /// <summary>The <c>activityType</c> of ACTIVITY_SNAPSHOT events that carry A2UI operations.</summary>
    public const string ActivityType = "a2ui-surface";

    /// <summary>The key holding the operations array in the activity content.</summary>
    public const string OperationsKey = "a2ui_operations";
}

/// <summary>The client-side copy of one A2UI v0.9 surface: a flat component map and a data model.</summary>
public sealed class A2UISurfaceState(string surfaceId)
{
    private readonly Dictionary<string, JsonObject> _components = new(StringComparer.Ordinal);

    public string SurfaceId { get; } = surfaceId;

    public JsonNode Data { get; private set; } = new JsonObject();

    public bool IsDeleted { get; private set; }

    /// <summary>Raised once after a batch of operations has changed this surface.</summary>
    public event EventHandler? Changed;

    public JsonObject? GetComponent(string id) => _components.GetValueOrDefault(id);

    /// <summary>Reads the data model at a JSON pointer.</summary>
    public JsonNode? Read(string pointer)
    {
        JsonNode? node = Data;
        foreach (var segment in Segments(pointer))
        {
            node = node switch
            {
                JsonObject obj => obj[segment],
                JsonArray array when int.TryParse(segment, out var i) && i >= 0 && i < array.Count => array[i],
                _ => null,
            };
        }

        return node;
    }

    internal void Reset()
    {
        _components.Clear();
        Data = new JsonObject();
        IsDeleted = false;
    }

    internal void Upsert(JsonArray components)
    {
        foreach (var component in components.OfType<JsonObject>())
        {
            if (A2UIJson.String(component["id"]) is { Length: > 0 } id)
            {
                _components[id] = (JsonObject)component.DeepClone();
            }
        }
    }

    internal void Update(string? pointer, JsonNode? value)
    {
        var segments = Segments(pointer ?? "").ToArray();
        if (segments.Length == 0)
        {
            Data = value?.DeepClone() ?? new JsonObject();
            return;
        }

        var node = Data;
        foreach (var segment in segments[..^1])
        {
            var next = node switch
            {
                JsonObject obj => obj[segment] ?? (obj[segment] = new JsonObject()),
                JsonArray array when int.TryParse(segment, out var i) && i >= 0 && i < array.Count => array[i],
                _ => null,
            };
            if (next is null)
            {
                return;
            }

            node = next;
        }

        var last = segments[^1];
        switch (node)
        {
            case JsonObject obj:
                obj[last] = value?.DeepClone();
                break;
            case JsonArray array when int.TryParse(last, out var i) && i >= 0 && i < array.Count:
                array[i] = value?.DeepClone();
                break;
            case JsonArray array when last == "-":
                array.Add(value?.DeepClone());
                break;
        }
    }

    internal void Delete() => IsDeleted = true;

    internal void NotifyChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private static IEnumerable<string> Segments(string pointer) =>
        (pointer is "" or "/" ? [] : (pointer[0] == '/' ? pointer[1..] : pointer).Split('/'))
            .Select(s => s.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal));
}

/// <summary>All the surfaces of one conversation, keyed by surface id.</summary>
public sealed class A2UISurfaceStore
{
    private readonly Dictionary<string, A2UISurfaceState> _surfaces = new(StringComparer.Ordinal);

    public A2UISurfaceState? Get(string surfaceId) => _surfaces.GetValueOrDefault(surfaceId);

    public void Clear() => _surfaces.Clear();

    /// <summary>
    /// Applies the content of an <c>a2ui-surface</c> activity, <c>{ "a2ui_operations": [...] }</c>.
    /// Malformed operations are skipped: agent output is untrusted.
    /// </summary>
    /// <returns>The surfaces the operations touched.</returns>
    public IReadOnlyList<A2UISurfaceState> Apply(JsonElement content)
    {
        if (content.ValueKind != JsonValueKind.Object ||
            !content.TryGetProperty(A2UIWire.OperationsKey, out var list) ||
            list.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        List<A2UISurfaceState> touched = [];
        foreach (var operation in JsonArray.Create(list)!.OfType<JsonObject>())
        {
            if (Target(operation, "createSurface") is var (_, createdId))
            {
                // Creating an existing surface starts it again from empty, but keeps the same
                // object so whatever is showing it stays connected.
                var surface = GetOrAdd(createdId);
                surface.Reset();
                Track(touched, surface);
            }
            else if (Target(operation, "updateComponents") is var (components, componentsId))
            {
                var surface = GetOrAdd(componentsId);
                surface.Upsert(components["components"] as JsonArray ?? []);
                Track(touched, surface);
            }
            else if (Target(operation, "updateDataModel") is var (data, dataId))
            {
                var surface = GetOrAdd(dataId);
                surface.Update(A2UIJson.String(data["path"]), data["value"]);
                Track(touched, surface);
            }
            else if (Target(operation, "deleteSurface") is var (_, deletedId) && Get(deletedId) is { } deleted)
            {
                deleted.Delete();
                Track(touched, deleted);
            }
        }

        foreach (var surface in touched)
        {
            surface.NotifyChanged();
        }

        return touched;
    }

    private static (JsonObject Body, string SurfaceId)? Target(JsonObject operation, string name) =>
        operation[name] is JsonObject body && A2UIJson.String(body["surfaceId"]) is { Length: > 0 } id
            ? (body, id)
            : null;

    private A2UISurfaceState GetOrAdd(string id) =>
        _surfaces.TryGetValue(id, out var surface) ? surface : _surfaces[id] = new(id);

    private static void Track(List<A2UISurfaceState> touched, A2UISurfaceState surface)
    {
        if (!touched.Contains(surface))
        {
            touched.Add(surface);
        }
    }
}

internal static class A2UIJson
{
    public static string? String(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
