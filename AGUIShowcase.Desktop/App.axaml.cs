using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using AGUIShowcase.Desktop.ViewModels;
using AGUIShowcase.Desktop.Views;

namespace AGUIShowcase.Desktop;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var host = DesktopHost.Start(desktop.Args ?? []);

            var viewModel = new MainViewModel(host.Http, host.ServerUrl, action => Dispatcher.UIThread.Post(action));
            desktop.MainWindow = new MainWindow { DataContext = viewModel };
            desktop.Exit += (_, _) => host.Dispose();
            _ = viewModel.CheckConnection();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
