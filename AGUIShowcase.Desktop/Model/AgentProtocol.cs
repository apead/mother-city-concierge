using System.Text.Json;
using AGUI.Abstractions;
using Microsoft.Extensions.AI;

namespace AGUIShowcase.Desktop.Model;

/// <summary>How to reach the agent that the web app and this client share.</summary>
public static class AgentProtocol
{
    /// <summary>The agent's http launch profile, for running outside Aspire.</summary>
    public const string LocalServerUrl = "http://localhost:5240";

    /// <summary>Resolved by Aspire service discovery; "agent" is the resource name in the AppHost.</summary>
    public const string AspireServerUrl = "https+http://agent";

    /// <summary>Route of the AG-UI endpoint, relative to the server root.</summary>
    public const string AgentPath = "agent";

    /// <summary>
    /// Creates serializer options that understand AG-UI payloads, Microsoft.Extensions.AI content
    /// and the AG-UI interrupt content types.
    /// </summary>
    public static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(AIJsonUtilities.DefaultOptions);
        options.TypeInfoResolverChain.Insert(0, AGUIJsonUtilities.DefaultTypeInfoResolver);
        AGUIJsonUtilities.RegisterInterruptContentTypes(options);
        return options;
    }
}
