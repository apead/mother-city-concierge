using Avalonia.Controls;
using Avalonia.Threading;

namespace AGUIShowcase.Desktop.Views;

public partial class ScenarioView : UserControl
{
    private bool _follow = true;

    public ScenarioView()
    {
        InitializeComponent();

        // Keep the newest output in view unless the user has scrolled up to read.
        TimelineScroller.ScrollChanged += (_, e) =>
        {
            if (e.ExtentDelta.Y == 0 && e.ViewportDelta.Y == 0)
            {
                _follow = TimelineScroller.Offset.Y >= TimelineScroller.Extent.Height - TimelineScroller.Viewport.Height - 24;
            }
            else if (_follow)
            {
                Dispatcher.UIThread.Post(TimelineScroller.ScrollToEnd, DispatcherPriority.Background);
            }
        };
    }
}
