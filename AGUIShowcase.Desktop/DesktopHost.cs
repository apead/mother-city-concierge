using AGUIShowcase.Desktop.Model;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace AGUIShowcase.Desktop;

/// <summary>
/// The non-visual services: Aspire service discovery for the agent's address, and OpenTelemetry so
/// a click in the desktop app shows up in the dashboard as one trace through the agent.
/// </summary>
public sealed class DesktopHost : IDisposable
{
    private readonly IHost _host;

    private DesktopHost(IHost host, string serverUrl)
    {
        _host = host;
        ServerUrl = serverUrl;
        Http = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient("agent");
    }

    public HttpClient Http { get; }

    public string ServerUrl { get; }

    /// <summary>
    /// The agent's address is the first argument, then AGUI_SERVER, then the Aspire resource when
    /// the AppHost started this app, then the local default.
    /// </summary>
    public static DesktopHost Start(string[] args)
    {
        var builder = Host.CreateApplicationBuilder();

        builder.Services.AddServiceDiscovery();
        // Streaming responses can outlive the default 100 second timeout.
        builder.Services.AddHttpClient("agent", client => client.Timeout = Timeout.InfiniteTimeSpan)
            .AddServiceDiscovery();

        builder.Logging.AddOpenTelemetry(logging => logging.IncludeFormattedMessage = true);
        builder.Services.AddOpenTelemetry()
            .WithTracing(tracing => tracing
                .AddSource("Experimental.AGUI.Client")
                .AddHttpClientInstrumentation());
        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            builder.Services.AddOpenTelemetry().UseOtlpExporter();
        }

        var underAspire = builder.Configuration.GetSection("services:agent").GetChildren().Any();
        var url = args.FirstOrDefault()
                  ?? builder.Configuration["AGUI_SERVER"]
                  ?? (underAspire ? AgentProtocol.AspireServerUrl : AgentProtocol.LocalServerUrl);

        var host = builder.Build();
        host.Start();
        return new DesktopHost(host, url);
    }

    public void Dispose()
    {
        Http.Dispose();
        // Stopping flushes the telemetry still in memory.
        _host.StopAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
        _host.Dispose();
    }
}
