using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using AGUIShowcase.Desktop.ViewModels;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

[assembly: AvaloniaTestApplication(typeof(AGUIShowcase.Desktop.Tests.TestAppBuilder))]

namespace AGUIShowcase.Desktop.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<AGUIShowcase.Desktop.App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont();
}

/// <summary>The shared agent server on a free port plus the app's view models talking to it over HTTP.</summary>
public sealed class Harness : IAsyncDisposable
{
    private readonly WebApplicationFactory<global::Program> _server;
    private readonly HttpClient _http = new();

    private Harness(WebApplicationFactory<global::Program> server)
    {
        _server = server;
        Url = server.ClientOptions.BaseAddress.ToString();
        Main = new MainViewModel(_http, Url, action => Dispatcher.UIThread.Post(() =>
        {
            BeforePost?.Invoke();
            action();
        }));
    }

    /// <summary>Runs on the UI thread ahead of each callback the app posts, to hit exact moments in a run.</summary>
    public Action? BeforePost { get; set; }

    public string Url { get; }

    public MainViewModel Main { get; }

    public ScenarioViewModel Page => Main.Pages[0];

    public static Harness Start()
    {
        var server = new AgentServer();
        server.UseKestrel(0);
        server.StartServer();
        return new Harness(server);
    }

    /// <summary>Waits until a condition driven by the UI thread becomes true.</summary>
    public static async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the UI to reach the expected state.");
            await Task.Delay(10);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        await _server.DisposeAsync();
    }

    private sealed class AgentServer : WebApplicationFactory<global::Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            // Always the offline scripted model, whatever this machine has configured.
            builder.UseSetting("OpenAI:ApiKey", "");
            builder.UseSetting("AzureOpenAI:Endpoint", "");
            builder.ConfigureLogging(logging => logging.ClearProviders());
        }
    }
}
