using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

namespace AGUI.A2UI.Avalonia;

/// <summary>Draws an A2UI surface with native controls and redraws it when the surface changes.</summary>
public sealed class A2UISurfaceView : Decorator
{
    public static readonly StyledProperty<A2UISurfaceState?> SurfaceProperty =
        AvaloniaProperty.Register<A2UISurfaceView, A2UISurfaceState?>(nameof(Surface));

    public static readonly StyledProperty<A2UICatalog?> CatalogProperty =
        AvaloniaProperty.Register<A2UISurfaceView, A2UICatalog?>(nameof(Catalog));

    public static readonly StyledProperty<ICommand?> ActionCommandProperty =
        AvaloniaProperty.Register<A2UISurfaceView, ICommand?>(nameof(ActionCommand));

    private A2UISurfaceState? _watched;

    public A2UISurfaceState? Surface
    {
        get => GetValue(SurfaceProperty);
        set => SetValue(SurfaceProperty, value);
    }

    public A2UICatalog? Catalog
    {
        get => GetValue(CatalogProperty);
        set => SetValue(CatalogProperty, value);
    }

    /// <summary>Receives an <see cref="A2UIUserAction"/> when the user interacts with the surface.</summary>
    public ICommand? ActionCommand
    {
        get => GetValue(ActionCommandProperty);
        set => SetValue(ActionCommandProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Watch(Surface);
        Render();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        // The surface outlives the view, so it must not keep it alive.
        Watch(null);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SurfaceProperty || change.Property == CatalogProperty)
        {
            if (TopLevel.GetTopLevel(this) is not null)
            {
                Watch(Surface);
            }

            Render();
        }
    }

    private void Watch(A2UISurfaceState? surface)
    {
        if (_watched is not null)
        {
            _watched.Changed -= OnSurfaceChanged;
        }

        _watched = surface;
        if (surface is not null)
        {
            surface.Changed += OnSurfaceChanged;
        }
    }

    private void OnSurfaceChanged(object? sender, EventArgs e) => Render();

    private void Render()
    {
        Child = Surface is { IsDeleted: false } surface && Catalog is { } catalog
            ? new A2UIRenderPass(surface, catalog, Raise).Build("root", "", 0)
            : null;
    }

    private void Raise(A2UIUserAction action)
    {
        if (ActionCommand?.CanExecute(action) == true)
        {
            ActionCommand.Execute(action);
        }
    }
}
