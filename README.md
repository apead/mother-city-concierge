# Mother City Concierge: AG-UI for .NET, end to end (Blazor + Avalonia + Aspire)

> [!NOTE]
> **Demo for .NET Conf 2026 Cape Town.** This is a conference demo, not production code. It uses
> prerelease packages, and its prices, ratings and bookings are illustrative.

A travel-planning agent with two front ends, **Blazor** on the web and **Avalonia** on the desktop,
sharing one **ASP.NET Core** agent back end, with the **AG-UI .NET SDK** in between and everything
orchestrated by **Aspire**. All sides are plain `Microsoft.Extensions.AI`:

- **Server:** any `IChatClient` → `RunAgentInput.ToChatRequestContext()` → `AsAGUIEventStreamAsync()` → SSE or protobuf.
- **Client:** `AGUIChatClient` *is* an `IChatClient`, wrapped by the experimental Blazor AI
  `UIAgent`, `AgentBoundary`, `MessageList` and custom `BlockRenderer` components.
  The desktop app uses the same `AGUIChatClient` with Avalonia view models.

It runs **offline by default**. A scripted model (`ScriptedTripChatClient`) streams reasoning, text
and real tool calls, so there's no API key or network to fail on stage. Plug in a real model whenever you like.

```
┌──────────────────────────── Aspire AppHost ─────────────────────────────┐
│  web (Blazor Server) ──┐                                                │
│                        ├── POST /agent ──▶  agent (ASP.NET Core)        │
│  desktop (Avalonia) ───┘ ◀─ AG-UI events ─  IChatClient + backend tools │
│                          SSE (web: or protobuf)   + AGUIStreamOptions   │
└──────────────────── OpenTelemetry → Aspire dashboard ───────────────────┘
```

## Run it

Requires a .NET 11 (or newer) SDK. Run from this folder:

```powershell
dotnet run --project AGUIShowcase.AppHost
```

The Aspire dashboard opens and the **desktop** app starts in its own window. Click the **web**
endpoint to open the web app. Closing the desktop window stops that resource; start it again from the
dashboard.

To run the desktop app without Aspire, start the agent and then the app, each in its own terminal:

```powershell
dotnet run --project AGUIShowcase.AgentServer
```

```powershell
dotnet run --project AGUIShowcase.Desktop
```

It connects to `http://localhost:5240`. Pass another address as the first argument or set `AGUI_SERVER`.

### Test

```powershell
dotnet test AGUIShowcase.slnx
```

The tests drive the desktop app headlessly against the real agent server with the offline model.
Set `SHOWCASE_SHOTS` to a folder to keep screenshots.

The Blazor AI components are a prerelease package. The custom A2UI renderer remains responsible
for interactive hotel cards; it is hosted inside a Blazor AI content block.

### Use a real model (optional)

Set user secrets on the AppHost; it forwards them to the agent:

```powershell
dotnet user-secrets --project AGUIShowcase.AppHost set OpenAI:ApiKey "<key>"
dotnet user-secrets --project AGUIShowcase.AppHost set OpenAI:Model "gpt-4o"
```

For an **Azure AI Foundry** model on its OpenAI-compatible endpoint, for example `gpt-6-astra`, also set the endpoint:

```powershell
dotnet user-secrets --project AGUIShowcase.AppHost set OpenAI:Endpoint "https://<resource>.services.ai.azure.com/openai/v1"
dotnet user-secrets --project AGUIShowcase.AppHost set OpenAI:Model "gpt-6-astra"
dotnet user-secrets --project AGUIShowcase.AppHost set OpenAI:ApiKey "<key>"
```

The OpenAI path uses the **Responses API** by default. Reasoning models such as `gpt-6-astra` only allow
function tools together with reasoning there (Chat Completions rejects the combination), and their reasoning
summaries stream to the UI as `REASONING_*` events. Set `OpenAI:Api` to `chat` to force Chat Completions.

For Azure OpenAI, set `AzureOpenAI:Endpoint` and `AzureOpenAI:Deployment` instead. This uses Entra ID through
`DefaultAzureCredential`, or `AzureOpenAI:ApiKey` if you set one.

## Demo script (about 5 minutes)

| # | Say / click | What it shows | AG-UI events |
|---|---|---|---|
| 1 | **"Plan a 3-day trip to Cape Town for 2"** | Reasoning streams, then the agent writes the itinerary panel through a backend tool | `REASONING_*`, `TOOL_CALL_*`, `STATE_SNAPSHOT`, `TEXT_MESSAGE_*` |
| 2 | **"What's the weather in Cape Town?"** | A backend tool result rendered as a rich Blazor component (weather card) | `TOOL_CALL_RESULT` |
| 3 | Bump **Travellers** to 4 and remove an activity, then say **"update the budget"** | State flows both ways: the UI edit travels back as `RunAgentInput.state` and the agent re-plans | `RunAgentInput.state` → `STATE_SNAPSHOT` |
| 3b | **"Find me a hotel in Cape Town"** → tap **Choose** | **Generative UI (A2UI):** the agent describes the hotel cards as A2UI and Blazor renders them with native Razor components. The click goes back to the agent, which records the choice; the panel updates and the cards repaint with "✓ Chosen" | `ACTIVITY_SNAPSHOT` (`a2ui-surface`) → `forwardedProps.a2uiAction` → `STATE_DELTA` + `ACTIVITY_SNAPSHOT` |
| 4 | **"Book it"** → **Approve** | Human in the loop: the run stops with an interrupt, the UI approves, the run resumes | `RUN_FINISHED{outcome: interrupt}` → resume → `STATE_DELTA` (JSON Patch) |
| 5 | Flip **SSE → Protobuf**, then say **"Switch to dark mode with a purple accent"** | Frontend tool: the agent calls a C# function in the *Blazor app*. The same conversation now runs over binary protobuf, and the badge shows the negotiated format and its size | `TOOL_CALL_*` (client-executed), `RUN_FINISHED` |
| 6 | Aspire dashboard → **Traces** → `Event onsubmit` | One distributed trace from the Blazor click through `POST /agent`, `agui.run`, tool orchestration and the model calls | OpenTelemetry |

Try **"Plan a 4-day trip to Seattle and check the weather"** to see parallel tool calls.

The offline hotel picker includes real hotel names for Cape Town, Durban, Lisbon, Tokyo, Seattle and Paris;
other cities use fictional placeholder hotels. Prices and ratings are illustrative, not live, and
the booking tool only simulates a booking.

The right-hand **AG-UI events** panel shows every protocol event as it arrives
(from `ChatResponseUpdate.RawRepresentation`). Click an event to see its JSON. The **State** tab shows
the live shared state.

## The desktop client

[`AGUIShowcase.Desktop`](AGUIShowcase.Desktop) is a second AG-UI client for the same `/agent` endpoint.
It supports streamed reasoning and replies, rolled-up tool calls, the shared itinerary (including your
edits), A2UI hotel cards, booking approval, and a **Wire** tab with every protocol event.

It declares no frontend tools, so the theme and day-highlight steps of the demo script work only in the
web app. It speaks SSE only, and has no photo input or weather card. Each app keeps its own
conversation and itinerary; they share the agent, not the session.

## Where to look in the code

| Feature | File |
|---|---|
| The whole agent endpoint (about 20 lines of real code) | [AGUIShowcase.AgentServer/TripAgentEndpoint.cs](AGUIShowcase.AgentServer/TripAgentEndpoint.cs) |
| Backend tools, approval-gated `book_trip`, result → `STATE_SNAPSHOT` / `STATE_DELTA` mapping | [AGUIShowcase.AgentServer/TripTools.cs](AGUIShowcase.AgentServer/TripTools.cs) |
| SSE + protobuf negotiation, the `AGUIChatClient` registration | [AGUIShowcase.Web/Program.cs](AGUIShowcase.Web/Program.cs) |
| Client adapter: AG-UI events, shared state and frontend tools | [AGUIShowcase.Web/Services/TripAgentSession.cs](AGUIShowcase.Web/Services/TripAgentSession.cs) |
| UI | [AGUIShowcase.Web/Components](AGUIShowcase.Web/Components) |
| Telemetry: AG-UI and MEAI activity sources | [AGUIShowcase.ServiceDefaults/Extensions.cs](AGUIShowcase.ServiceDefaults/Extensions.cs) |
| Offline demo model | [AGUIShowcase.AgentServer/ScriptedTripChatClient.cs](AGUIShowcase.AgentServer/ScriptedTripChatClient.cs) |
| Desktop client adapter | [AGUIShowcase.Desktop/Services/AgentSession.cs](AGUIShowcase.Desktop/Services/AgentSession.cs) |
| Desktop service discovery and telemetry | [AGUIShowcase.Desktop/DesktopHost.cs](AGUIShowcase.Desktop/DesktopHost.cs) |
| **A2UI renderer for Avalonia** (reusable library: Text, Row, Column, Card, Button, Divider) | [AGUI.A2UI.Avalonia](AGUI.A2UI.Avalonia) |
| **A2UI renderer for Blazor** (reusable library) | [AGUI.A2UI.Blazor](AGUI.A2UI.Blazor) |
| The hotel picker, authored as an A2UI surface | [AGUIShowcase.AgentServer/HotelSurface.cs](AGUIShowcase.AgentServer/HotelSurface.cs) |
| Mother City Concierge's A2UI catalog (basic components + `StarRating`) | [AGUIShowcase.Web/Components/A2UI](AGUIShowcase.Web/Components/A2UI) |

## A2UI: the native Blazor renderer

[`AGUI.A2UI.Blazor`](AGUI.A2UI.Blazor) renders [A2UI](https://a2ui.org) v0.9 surfaces with Razor components.
It depends only on `Microsoft.AspNetCore.Components.Web`, so the same components can run in Blazor Server,
WebAssembly and Blazor Hybrid (.NET MAUI, WPF, WinForms). The Hybrid hosts haven't been tested yet.

```razor
<A2UISurface Surface="surface" Catalog="catalog" OnAction="SendToAgent" />
```

- **Operations:** `createSurface`, `updateComponents`, `updateDataModel`, `deleteSurface`, applied in order by `A2UISurfaceStore`.
- **Binding:** literals, absolute (`/title`) and relative (`name`) paths, and **template children**
  (`{ "componentId", "path" }`, repeated per array item, with each item as its own binding scope).
- **Basic catalog:** Text, Image (http/https only), Icon, Row, Column, List, Card, Button, Divider, TextField and
  CheckBox. TextField and CheckBox write edits back to the data model.
- **Your design system:** `A2UICatalog.CreateBasic().Add<StarRating>("StarRating")`. Components not in the
  catalog render as a placeholder, never as markup.
- **Wire compatibility with the TypeScript A2UI middleware:** surfaces arrive as `ACTIVITY_SNAPSHOT` with
  `activityType: "a2ui-surface"` and `content.a2ui_operations`. Clicks go back as
  `forwardedProps.a2uiAction.userAction`, and the agent endpoint turns them into an `"A2UI user action:"` user message,
  as `A2UIMiddleware` does.

Not yet supported: progressive rendering of streamed `render_a2ui` arguments (needed for model-designed layouts
via `generate_a2ui`), and the remaining basic-catalog components (Tabs, Modal, Slider, DateTimeInput, ChoicePicker,
Video, AudioPlayer).

## Notes

- This folder targets .NET 11 and has its own `global.json` (`rollForward: latestMajor`),
  and its own `AGUIShowcase.slnx`, kept out of the SDK's `AGUI.slnx` so Aspire stays out of SDK CI.
- The ASP.NET glue (`AddAGUI`, `AGUIResults.Events`) comes from `samples/AGUI.Samples.Shared`, as in the
  GettingStarted samples. The SDK packages themselves have no ASP.NET dependency.
- The same `/agent` endpoint works with any AG-UI client, for example the TypeScript Dojo or CopilotKit.
