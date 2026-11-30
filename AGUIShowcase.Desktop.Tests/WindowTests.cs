using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Logging;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AGUIShowcase.Desktop.ViewModels;
using AGUIShowcase.Desktop.Views;
using static AGUIShowcase.Desktop.Tests.Harness;

namespace AGUIShowcase.Desktop.Tests;

/// <summary>
/// Renders the real window through the concierge flow. Set SHOWCASE_SHOTS to a folder to keep the images.
/// </summary>
public class WindowTests
{
    [AvaloniaFact]
    public async Task Concierge_renders_without_binding_errors()
    {
        var shots = Environment.GetEnvironmentVariable("SHOWCASE_SHOTS");
        var previousSink = Logger.Sink;
        var log = new BindingLog();
        Logger.Sink = log;

        try
        {
            await using var harness = Start();
            var window = new MainWindow { DataContext = harness.Main };
            Assert.Equal(1200, window.MinWidth);
            window.Show();
            await harness.Main.CheckConnection();
            Assert.True(harness.Main.IsConnected);

            var page = harness.Page;
            await page.SubmitAsync("Plan a 3-day trip to Cape Town for 2");
            await Capture(window, shots, "plan");

            // The user's own messages stay readable: WCAG AA asks 4.5:1 for normal text.
            var bubble = window.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("user-bubble"));
            var background = Assert.IsAssignableFrom<ISolidColorBrush>(bubble.Background).Color;
            Assert.True(1.05 / (Luminance(background) + 0.05) >= 4.5);

            // A tool call is rolled up until clicked open.
            var rollUp = window.GetVisualDescendants().OfType<Expander>().Single(e => e.Classes.Contains("tool"));
            Assert.False(rollUp.IsExpanded);
            rollUp.IsExpanded = true;
            await Capture(window, shots, "tool-open");
            Assert.True(page.Timeline.OfType<ToolCallItem>().Single().IsExpanded);
            rollUp.IsExpanded = false;

            // A real click on a card button reaches the agent and repaints the cards.
            await page.SubmitAsync("Find me a hotel in Cape Town");
            await Capture(window, shots, "hotels-cards");
            var buttons = window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("a2ui-button")).ToList();
            Assert.Equal(5, buttons.Count);
            buttons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => !page.IsRunning && page.Surface.HasHotel);
            await Capture(window, shots, "hotels-chosen");
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "✓ Chosen");

            var booking = page.SubmitAsync("Book it");
            await Until(() => page.Timeline.OfType<ApprovalItem>().Any());
            await Capture(window, shots, "hotels-approval");

            // The plan cannot be edited while the booking waits for an answer.
            var travellers = window.GetVisualDescendants().OfType<NumericUpDown>().Single();
            var removers = window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("remove")).ToList();
            Assert.NotEmpty(removers);
            Assert.False(travellers.IsEffectivelyEnabled);
            Assert.All(removers, b => Assert.False(b.IsEffectivelyEnabled));

            page.Timeline.OfType<ApprovalItem>().Single().ApproveCommand.Execute(null);
            await booking;
            await Capture(window, shots, "hotels-booked");
            Assert.True(window.GetVisualDescendants().OfType<NumericUpDown>().Single().IsEffectivelyEnabled);
            Assert.All(window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("remove")),
                b => Assert.True(b.IsEffectivelyEnabled));

            // The protocol inspector with an event selected.
            page.SelectedWireEntry = page.Wire[0];
            window.GetVisualDescendants().OfType<TabControl>().Single().SelectedIndex = 1;
            await Capture(window, shots, "wire");

            window.Close();
        }
        finally
        {
            Logger.Sink = previousSink;
        }

        Assert.True(log.Messages.Count == 0, string.Join(Environment.NewLine, log.Messages.Distinct()));
    }

    private static double Luminance(Color color)
    {
        static double Channel(byte value) =>
            value / 255.0 <= 0.04045 ? value / 255.0 / 12.92 : Math.Pow((value / 255.0 + 0.055) / 1.055, 2.4);

        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    private static async Task Capture(Window window, string? folder, string name)
    {
        // Let layout, auto-scroll and the canvas transitions settle.
        for (var i = 0; i < 30; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            await Task.Delay(20);
        }

        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);

        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
            frame.Save(Path.Combine(folder, name + ".png"), new PngBitmapEncoderOptions());
        }
    }

    private sealed class BindingLog : ILogSink
    {
        public List<string> Messages { get; } = [];

        public bool IsEnabled(LogEventLevel level, string area) =>
            level >= LogEventLevel.Warning && area == LogArea.Binding;

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate) =>
            Log(level, area, source, messageTemplate, []);

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues)
        {
            if (IsEnabled(level, area))
            {
                Messages.Add($"{source?.GetType().Name}: {messageTemplate} [{string.Join(", ", propertyValues)}]");
            }
        }
    }
}
