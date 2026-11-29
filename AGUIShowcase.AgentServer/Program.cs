using AGUI.Formatting;
using AGUI.Protobuf;
using AGUIShowcase.AgentServer;
using Microsoft.Extensions.AI;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// AG-UI serialization + the SSE formatter, plus protobuf so clients can negotiate the binary
// transport through the Accept header.
builder.Services.AddAGUI();
builder.Services.AddSingleton<IAGUIEventStreamFormatter, ProtobufEventStreamFormatter>();

// Any IChatClient works. The whole Microsoft.Extensions.AI middleware stack applies unchanged:
// function invocation runs the backend tools, OpenTelemetry emits GenAI spans.
builder.Services.AddChatClient(sp => ModelFactory.Create(sp.GetRequiredService<IConfiguration>(), sp.GetRequiredService<ILoggerFactory>()))
    .UseFunctionInvocation()
    .UseOpenTelemetry(configure: otel => otel.EnableSensitiveData = builder.Environment.IsDevelopment());

var app = builder.Build();

app.MapDefaultEndpoints();
app.MapTripAgent("/agent");
app.MapGet("/", () => Results.Text("AG-UI trip planner agent. POST a RunAgentInput to /agent."));

app.Run();
