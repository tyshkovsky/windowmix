using System.Windows;
using System.Windows.Controls;

namespace WindowMix;

internal sealed class SamplerHost : IDisposable
{
    private readonly Window owner;
    private readonly ContentControl dock;
    private readonly SamplerView view;
    private Window? popOut;
    private bool preferPopOut;
    private bool disposed;

    internal SamplerHost(Window owner, ContentControl dock, SamplerView view)
    {
        this.owner = owner;
        this.dock = dock;
        this.view = view;
        view.HostToggleRequested += ToggleHost;
    }

    internal bool IsPoppedOut => popOut is not null;
    internal SamplerView View => view;

    internal void ToggleVisibility()
    {
        if (popOut is { } window) { window.Activate(); return; }
        if (preferPopOut) { PopOut(); return; }
        if (dock.Visibility == Visibility.Visible)
            dock.Visibility = Visibility.Collapsed;
        else
            Dock();
    }

    private void ToggleHost()
    {
        if (IsPoppedOut) Dock();
        else PopOut();
    }

    internal void Dock()
    {
        preferPopOut = false;
        ClosePopOut();
        dock.Content = view;
        dock.Visibility = Visibility.Visible;
        view.SetPoppedOut(false);
    }

    internal void PopOut()
    {
        if (popOut is not null) return;
        preferPopOut = true;
        dock.Content = null;
        dock.Visibility = Visibility.Collapsed;
        var window = new Window
        {
            Owner = owner,
            Title = "WindowMix - Sampler",
            Width = 660,
            Height = 605,
            MinWidth = 365,
            MinHeight = 385,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Content = view
        };
        window.SetResourceReference(Window.BackgroundProperty, "Wm.Window");
        popOut = window;
        window.Closed += OnPopOutClosed;
        view.SetPoppedOut(true);
        window.Show();
    }

    private void OnPopOutClosed(object? sender, EventArgs e)
    {
        if (sender is not Window window || !ReferenceEquals(popOut, window)) return;
        popOut = null;
        window.Content = null;
    }

    private void ClosePopOut()
    {
        if (popOut is not { } window) return;
        popOut = null;
        window.Closed -= OnPopOutClosed;
        window.Content = null;
        window.Close();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        view.HostToggleRequested -= ToggleHost;
        ClosePopOut();
        dock.Content = null;
        view.Dispose();
    }
}
