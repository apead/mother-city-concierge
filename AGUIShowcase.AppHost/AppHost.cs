var builder = DistributedApplication.CreateBuilder(args);

// The agent backend: any IChatClient exposed as an AG-UI endpoint. With no model configured
// it runs a scripted, offline model so the demo works on a plane. To use a real model, set
// (e.g. via `dotnet user-secrets` on this AppHost):
//   OpenAI:ApiKey + OpenAI:Model                       -> OpenAI
//   AzureOpenAI:Endpoint + AzureOpenAI:Deployment      -> Azure OpenAI (Entra ID, or AzureOpenAI:ApiKey)
var agent = builder.AddProject<Projects.AGUIShowcase_AgentServer>("agent")
    .WithHttpHealthCheck("/health");

foreach (var key in new[] { "OpenAI:ApiKey", "OpenAI:Model", "OpenAI:Endpoint", "OpenAI:Api","AzureOpenAI:Endpoint", "AzureOpenAI:Deployment", "AzureOpenAI:ApiKey" })
{
    if (builder.Configuration[key] is { Length: > 0 } value)
    {
        agent.WithEnvironment(key.Replace(":", "__", StringComparison.Ordinal), value);
    }
}

// The Blazor front end talks to the agent through AGUIChatClient — a plain IChatClient.
builder.AddProject<Projects.AGUIShowcase_Web>("web")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(agent)
    .WaitFor(agent);

// The Avalonia desktop client talks to the same agent resource. Closing its window stops the
// resource; start it again from the dashboard.
builder.AddProject<Projects.AGUIShowcase_Desktop>("desktop")
    .WithReference(agent)
    .WaitFor(agent);

builder.Build().Run();
