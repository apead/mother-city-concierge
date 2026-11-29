using System.Text.Json;
using System.Text.Json.Nodes;

namespace AGUI.A2UI.Blazor;

/// <summary>
/// The client-side state of one A2UI surface: its catalog, its flat component map and its
/// data model. Operations (<c>createSurface</c>, <c>updateComponents</c>, <c>updateDataModel</c>,
/// <c>deleteSurface</c>) are applied in order as they arrive.
/// </summary>
public sealed class A2UISurfaceState
{
    private readonly Dictionary<string, JsonObject> _components = new(StringComparer.Ordinal);

    public A2UISurfaceState(string surfaceId)
    {
        SurfaceId = surfaceId;
    }

    public string SurfaceId { get; }

    public string? CatalogId { get; internal set; }

    public JsonNode Data { get; private set; } = new JsonObject();

    public bool IsDeleted { get; internal set; }

    /// <summary>Incremented on every change so components can cheaply tell that something moved.</summary>
    public int Version { get; private set; }

    public IReadOnlyDictionary<string, JsonObject> Components => _components;

    public JsonObject? GetComponent(string id) => _components.GetValueOrDefault(id);

    internal void UpsertComponents(JsonArray components)
    {
        foreach (var node in components)
        {
            if (node is JsonObject component && component["id"]?.GetValue<string>() is { Length: > 0 } id)
            {
                // A component with an existing id replaces the old definition.
                _components[id] = (JsonObject)component.DeepClone();
            }
        }

        Version++;
    }

    internal void UpdateData(string? path, JsonNode? value)
    {
        if (string.IsNullOrEmpty(path) || path == "/")
        {
            Data = value?.DeepClone() ?? new JsonObject();
        }
        else
        {
            A2UIJsonPointer.Set(Data, path, value?.DeepClone());
        }

        Version++;
    }

    /// <summary>Two-way binding from input components writes back here.</summary>
    public void Write(string absolutePath, JsonNode? value)
    {
        if (absolutePath is "" or "/")
        {
            Data = value ?? new JsonObject();
        }
        else
        {
            A2UIJsonPointer.Set(Data, absolutePath, value);
        }

        Version++;
    }

    public JsonNode? Read(string absolutePath) => A2UIJsonPointer.Get(Data, absolutePath);
}

/// <summary>All surfaces known to one conversation, keyed by surface id.</summary>
public sealed class A2UISurfaceStore
{
    private readonly Dictionary<string, A2UISurfaceState> _surfaces = new(StringComparer.Ordinal);

    public event Action? Changed;

    public IReadOnlyDictionary<string, A2UISurfaceState> Surfaces => _surfaces;

    public A2UISurfaceState? Get(string surfaceId) => _surfaces.GetValueOrDefault(surfaceId);

    /// <summary>
    /// Applies a batch of A2UI operations and returns the ids of the surfaces they touched.
    /// Unknown or malformed operations are skipped rather than thrown: agent output is untrusted.
    /// </summary>
    public IReadOnlyList<string> Apply(IEnumerable<JsonNode?> operations)
    {
        var touched = new List<string>();
        foreach (var op in operations.OfType<JsonObject>())
        {
            if (op["createSurface"] is JsonObject create && SurfaceIdOf(create) is { } createId)
            {
                var surface = new A2UISurfaceState(createId) { CatalogId = create["catalogId"]?.GetValue<string>() };
                _surfaces[createId] = surface;
                Track(touched, createId);
            }
            else if (op["updateComponents"] is JsonObject update && SurfaceIdOf(update) is { } updateId)
            {
                GetOrCreate(updateId).UpsertComponents(update["components"] as JsonArray ?? []);
                Track(touched, updateId);
            }
            else if (op["updateDataModel"] is JsonObject data && SurfaceIdOf(data) is { } dataId)
            {
                GetOrCreate(dataId).UpdateData(data["path"]?.GetValue<string>(), data["value"]);
                Track(touched, dataId);
            }
            else if (op["deleteSurface"] is JsonObject delete && SurfaceIdOf(delete) is { } deleteId
                     && _surfaces.TryGetValue(deleteId, out var deleted))
            {
                deleted.IsDeleted = true;
                Track(touched, deleteId);
            }
        }

        if (touched.Count > 0)
        {
            Changed?.Invoke();
        }

        return touched;
    }

    /// <summary>
    /// Applies the content of an AG-UI <c>ACTIVITY_SNAPSHOT</c> whose activity type is
    /// <see cref="A2UIWire.ActivityType"/> (content: <c>{ "a2ui_operations": [...] }</c>).
    /// </summary>
    public IReadOnlyList<string> ApplyActivityContent(JsonElement content) =>
        A2UIWire.TryReadOperations(content, out var ops) ? Apply(ops) : [];

    public void Clear()
    {
        _surfaces.Clear();
        Changed?.Invoke();
    }

    private A2UISurfaceState GetOrCreate(string surfaceId)
    {
        if (!_surfaces.TryGetValue(surfaceId, out var surface))
        {
            surface = new A2UISurfaceState(surfaceId);
            _surfaces[surfaceId] = surface;
        }

        return surface;
    }

    private static string? SurfaceIdOf(JsonObject op) =>
        op["surfaceId"] is JsonValue v && v.TryGetValue<string>(out var id) && id.Length > 0 ? id : null;

    private static void Track(List<string> touched, string id)
    {
        if (!touched.Contains(id))
        {
            touched.Add(id);
        }
    }
}

/// <summary>Wire-level constants shared with the AG-UI A2UI middleware in the other SDKs.</summary>
public static class A2UIWire
{
    /// <summary>The <c>activityType</c> of ACTIVITY_SNAPSHOT events that carry A2UI operations.</summary>
    public const string ActivityType = "a2ui-surface";

    /// <summary>The key holding the operations array, in activity content and in tool results.</summary>
    public const string OperationsKey = "a2ui_operations";

    /// <summary>Reads <c>{ "a2ui_operations": [...] }</c> from a JSON element (object or JSON string).</summary>
    public static bool TryReadOperations(JsonElement element, out JsonArray operations)
    {
        operations = [];
        try
        {
            if (element.ValueKind == JsonValueKind.String)
            {
                element = JsonDocument.Parse(element.GetString() ?? "{}").RootElement;
            }

            if (element.ValueKind == JsonValueKind.Object
                && element.TryGetProperty(OperationsKey, out var ops)
                && ops.ValueKind == JsonValueKind.Array
                && JsonNode.Parse(ops.GetRawText()) is JsonArray array)
            {
                operations = array;
                return true;
            }
        }
        catch (JsonException)
        {
        }

        return false;
    }
}

internal static class A2UIJsonPointer
{
    public static JsonNode? Get(JsonNode? root, string pointer)
    {
        var node = root;
        foreach (var segment in Segments(pointer))
        {
            node = node switch
            {
                JsonObject obj => obj[segment],
                JsonArray arr when int.TryParse(segment, out var i) && i >= 0 && i < arr.Count => arr[i],
                _ => null,
            };

            if (node is null)
            {
                return null;
            }
        }

        return node;
    }

    public static void Set(JsonNode root, string pointer, JsonNode? value)
    {
        var segments = Segments(pointer).ToArray();
        if (segments.Length == 0)
        {
            return;
        }

        var node = root;
        for (var i = 0; i < segments.Length - 1; i++)
        {
            var next = node switch
            {
                JsonObject obj => obj[segments[i]],
                JsonArray arr when int.TryParse(segments[i], out var idx) && idx >= 0 && idx < arr.Count => arr[idx],
                _ => null,
            };

            if (next is null && node is JsonObject parent)
            {
                next = new JsonObject();
                parent[segments[i]] = next;
            }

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
                obj[last] = value;
                break;
            case JsonArray arr when int.TryParse(last, out var idx) && idx >= 0 && idx < arr.Count:
                arr[idx] = value;
                break;
            case JsonArray arr when last == "-" || (int.TryParse(last, out var end) && end == arr.Count):
                arr.Add(value);
                break;
        }
    }

    private static IEnumerable<string> Segments(string pointer) =>
        pointer.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal));
}
