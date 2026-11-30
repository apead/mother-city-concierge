using System.Text.Json;
using AGUI.A2UI.Avalonia;

namespace AGUIShowcase.Desktop.Tests;

public class A2UISurfaceStateTests
{
    [Fact]
    public void Read_and_update_preserve_empty_json_pointer_tokens()
    {
        var store = new A2UISurfaceStore();
        using var create = JsonDocument.Parse("""
            {"a2ui_operations":[
              {"createSurface":{"surfaceId":"trip"}},
              {"updateDataModel":{"surfaceId":"trip","path":"/","value":{"a":{"":{"b":{"":1}}}}}}
            ]}
            """);
        store.Apply(create.RootElement);

        var surface = store.Get("trip")!;
        Assert.Equal("1", surface.Read("/a//b/")!.ToJsonString());

        using var update = JsonDocument.Parse("""
            {"a2ui_operations":[
              {"updateDataModel":{"surfaceId":"trip","path":"a//b/","value":2}}
            ]}
            """);
        store.Apply(update.RootElement);

        Assert.Equal("2", surface.Read("/a//b/")!.ToJsonString());
    }
}
