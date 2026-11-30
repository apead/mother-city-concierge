using System.Text.Json;
using System.Text.Json.Nodes;
using AGUIShowcase.Desktop.Services;

namespace AGUIShowcase.Desktop.Tests;

public class JsonPatchTests
{
    private static JsonElement Element(string json) => JsonSerializer.Deserialize<JsonElement>(json);

    [Fact]
    public void Patch_applies_the_operations_in_order()
    {
        var result = JsonPatch.Apply(
            JsonNode.Parse("""{"a":[1,2],"b":{"c/d":1}}"""),
            Element("""
                [{"op":"add","path":"/a/-","value":3},
                 {"op":"remove","path":"/a/0"},
                 {"op":"replace","path":"/b/c~1d","value":2},
                 {"op":"copy","from":"/a/0","path":"/e"},
                 {"op":"move","from":"/e","path":"/f"},
                 {"op":"test","path":"/f","value":2}]
                """));

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"a":[2,3],"b":{"c/d":2},"f":2}"""), result));
    }

    [Fact]
    public void The_empty_path_addresses_the_whole_document()
    {
        var document = JsonNode.Parse("""{"a":1}""");

        Assert.Null(JsonPatch.Apply(document, Element("""[{"op":"remove","path":""}]""")));

        var moved = JsonPatch.Apply(document, Element("""[{"op":"move","from":"","path":""}]"""));
        Assert.True(JsonNode.DeepEquals(document, moved));
    }

    [Theory]
    [InlineData("""[{"op":"move","from":"","path":"/b"}]""")]
    [InlineData("""[{"op":"move","from":"/missing","path":"/missing"}]""")]
    [InlineData("""[{"op":"replace","path":"/missing","value":1}]""")]
    [InlineData("""[{"op":"add","path":"/a/5","value":1}]""")]
    [InlineData("""[{"op":"add","path":"/a/-","value":9},{"op":"test","path":"/a/0","value":0}]""")]
    public void Failed_patch_throws_and_leaves_the_input_alone(string patch)
    {
        var document = JsonNode.Parse("""{"a":[1]}""");

        Assert.Throws<InvalidOperationException>(() => JsonPatch.Apply(document, Element(patch)));
        Assert.Equal("""{"a":[1]}""", document!.ToJsonString());
    }
}
