using System.Text.Json;
using System.Text.Json.Nodes;

namespace AGUIShowcase.Desktop.Services;

/// <summary>RFC 6902 JSON Patch, as used by STATE_DELTA.</summary>
public static class JsonPatch
{
    /// <summary>Returns a patched copy; the input is left untouched if any operation fails.</summary>
    /// <exception cref="InvalidOperationException">An operation does not apply.</exception>
    public static JsonNode? Apply(JsonNode? document, JsonElement operations)
    {
        if (operations.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("A JSON Patch must be an array.");
        }

        var root = document?.DeepClone();
        foreach (var operation in operations.EnumerateArray())
        {
            var op = Text(operation, "op");
            var path = Text(operation, "path");
            switch (op)
            {
                case "add":
                    root = Add(root, path, Value(operation));
                    break;
                case "remove":
                    if (path.Length == 0)
                    {
                        root = null;
                    }
                    else
                    {
                        Remove(root, path);
                    }

                    break;
                case "replace":
                    if (path.Length > 0)
                    {
                        Remove(root, path);
                    }

                    root = Add(root, path, Value(operation));
                    break;
                case "move":
                    var from = Text(operation, "from");
                    var moved = Get(root, from)?.DeepClone();
                    // Moving a value onto itself changes nothing, the root included.
                    if (from != path)
                    {
                        Remove(root, from);
                        root = Add(root, path, moved);
                    }

                    break;
                case "copy":
                    root = Add(root, path, Get(root, Text(operation, "from"))?.DeepClone());
                    break;
                case "test":
                    if (!JsonNode.DeepEquals(Get(root, path), Value(operation)))
                    {
                        throw new InvalidOperationException($"Test failed at '{path}'.");
                    }

                    break;
                default:
                    throw new InvalidOperationException($"Unknown operation '{op}'.");
            }
        }

        return root;
    }

    private static string Text(JsonElement operation, string name) =>
        operation.ValueKind == JsonValueKind.Object &&
        operation.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : throw new InvalidOperationException($"Operation is missing '{name}'.");

    private static JsonNode? Value(JsonElement operation) =>
        operation.TryGetProperty("value", out var value)
            ? JsonNode.Parse(value.GetRawText())
            : throw new InvalidOperationException("Operation is missing 'value'.");

    private static string[] Segments(string path) =>
        path.StartsWith('/')
            ? [.. path[1..].Split('/').Select(s => s.Replace("~1", "/").Replace("~0", "~"))]
            : throw new InvalidOperationException($"Invalid path '{path}'.");

    private static JsonNode? Child(JsonNode? node, string key) => node switch
    {
        JsonObject o when o.TryGetPropertyValue(key, out var value) => value,
        JsonArray a => a[Index(key, a.Count - 1)],
        _ => throw new InvalidOperationException($"Nothing at '{key}'."),
    };

    private static JsonNode? Get(JsonNode? root, string path) =>
        path.Length == 0 ? root : Segments(path).Aggregate(root, Child);

    private static (JsonNode? Parent, string Key) Locate(JsonNode? root, string path)
    {
        var segments = Segments(path);
        return (segments[..^1].Aggregate(root, Child), segments[^1]);
    }

    private static int Index(string key, int max) =>
        int.TryParse(key, out var index) && index >= 0 && index <= max
            ? index
            : throw new InvalidOperationException($"Index '{key}' is out of range.");

    private static JsonNode? Add(JsonNode? root, string path, JsonNode? value)
    {
        if (path.Length == 0)
        {
            return value;
        }

        var (parent, key) = Locate(root, path);
        switch (parent)
        {
            case JsonObject o:
                o[key] = value;
                break;
            case JsonArray a:
                a.Insert(key == "-" ? a.Count : Index(key, a.Count), value);
                break;
            default:
                throw new InvalidOperationException($"Cannot add at '{path}'.");
        }

        return root;
    }

    private static void Remove(JsonNode? root, string path)
    {
        var (parent, key) = Locate(root, path);
        switch (parent)
        {
            case JsonObject o when o.Remove(key):
                break;
            case JsonArray a:
                a.RemoveAt(Index(key, a.Count - 1));
                break;
            default:
                throw new InvalidOperationException($"Nothing to remove at '{path}'.");
        }
    }
}
