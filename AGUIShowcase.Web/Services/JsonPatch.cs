using System.Text.Json;
using System.Text.Json.Nodes;

namespace AGUIShowcase.Web.Services;

/// <summary>
/// A small RFC 6902 applier (add / replace / remove) for AG-UI STATE_DELTA events. Enough for
/// object members and array indices, which is what agents send in practice.
/// </summary>
public static class JsonPatch
{
    public static JsonNode Apply(JsonNode document, JsonElement patch)
    {
        foreach (var op in patch.EnumerateArray())
        {
            var kind = op.GetProperty("op").GetString();
            var path = op.GetProperty("path").GetString() ?? "";
            var value = op.TryGetProperty("value", out var v) ? JsonNode.Parse(v.GetRawText()) : null;

            if (path.Length == 0)
            {
                document = value ?? new JsonObject();
                continue;
            }

            var segments = path.TrimStart('/').Split('/').Select(s => s.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal)).ToArray();
            var parent = document;
            foreach (var segment in segments[..^1])
            {
                parent = parent is JsonArray arr ? arr[int.Parse(segment, System.Globalization.CultureInfo.InvariantCulture)]! : parent[segment]!;
            }

            var last = segments[^1];
            switch (parent, kind)
            {
                case (JsonObject obj, "add" or "replace"):
                    obj[last] = value;
                    break;
                case (JsonObject obj, "remove"):
                    obj.Remove(last);
                    break;
                case (JsonArray arr, "add"):
                    if (last == "-")
                    {
                        arr.Add(value);
                    }
                    else
                    {
                        arr.Insert(int.Parse(last, System.Globalization.CultureInfo.InvariantCulture), value);
                    }

                    break;
                case (JsonArray arr, "replace"):
                    arr[int.Parse(last, System.Globalization.CultureInfo.InvariantCulture)] = value;
                    break;
                case (JsonArray arr, "remove"):
                    arr.RemoveAt(int.Parse(last, System.Globalization.CultureInfo.InvariantCulture));
                    break;
            }
        }

        return document;
    }
}
