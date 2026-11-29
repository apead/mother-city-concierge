using AGUI.Client;
using AGUI.Formatting;
using AGUI.Protobuf;
using AGUIShowcase.Web.Components;
using AGUIShowcase.Web.Services;
using Microsoft.Extensions.AI;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddRazorComponents().AddInteractiveServerComponents();

// Two HttpClients to the same agent, resolved by Aspire service discovery ("agent" is the
// resource name in the AppHost). The only difference is the wire format they ask for.
const string AgentBaseAddress = "https+http://agent";

builder.Services.AddTransient<WireStatsHandler>();

builder.Services.AddHttpClient(AgentTransports.Sse, c => c.BaseAddress = new(AgentBaseAddress))
    .AddHttpMessageHandler<WireStatsHandler>();

builder.Services.AddHttpClient(AgentTransports.Protobuf, c => c.BaseAddress = new(AgentBaseAddress))
    // Advertise protobuf first on the Accept header; the server negotiates, the client decodes.
    .AddHttpMessageHandler(() => new AGUIEventStreamHandler(
        [new ProtobufEventStreamFormatter(), new SseEventStreamFormatter()]))
    .AddHttpMessageHandler<WireStatsHandler>();

// AGUIChatClient IS an IChatClient — so the usual MEAI middleware (here OpenTelemetry) just works.
builder.Services.AddKeyedSingleton<IChatClient>(AgentTransports.Sse, (sp, key) => CreateAgentClient(sp, (string)key!));
builder.Services.AddKeyedSingleton<IChatClient>(AgentTransports.Protobuf, (sp, key) => CreateAgentClient(sp, (string)key!));

builder.Services.AddScoped<TripAgentSession>();

var app = builder.Build();

app.MapDefaultEndpoints();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();

static IChatClient CreateAgentClient(IServiceProvider sp, string transport)
{
    var http = sp.GetRequiredService<IHttpClientFactory>().CreateClient(transport);
    return new AGUIChatClient(new(http, $"{AgentBaseAddress}/agent"))
        .AsBuilder()
        .UseOpenTelemetry()
        .Build(sp);
}
