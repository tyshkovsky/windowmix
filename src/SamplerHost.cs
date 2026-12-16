using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace WindowMix;

internal sealed class SamplerHost : IDisposable
{
    private readonly Window owner;
    private readonly ContentControl dock;
    private readonly SamplerView view;
    private readonly CommandBinding undo;
    private readonly HistoryCommandBindings? standaloneOwnerHistory;
    private HistoryPresentation? standaloneHistory;
    private HistoryCommandBindings? popOutHistory;
    private Window? popOut;
    private bool dockHasFocus;
    private bool preferPopOut;
    private bool disposed;

    internal SamplerHost(Window owner, ContentControl dock, SamplerView view)
    {
        this.owner = owner;
        this.dock = dock;
        this.view = view;
        view.HostToggleRequested += ToggleHost;
        undo = new CommandBinding(ApplicationCommands.Undo, UndoTake, CanUndoTake);
        if (owner is not MainWindow && view.History is { } history)
            standaloneOwnerHistory = new HistoryCommandBindings(owner, history);
        AttachKeys(owner);
        owner.AddHandler(UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler(TrackDockClick), true);
        owner.AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(TrackDockFocus), true);
    }

    internal bool IsPoppedOut => popOut is not null;
    internal SamplerView View => view;

    internal void ToggleVisibility()
    {
        if (popOut is { } window) { window.Activate(); return; }
        if (preferPopOut) { PopOut(); return; }
        if (dock.Visibility == Visibility.Visible)
        {
            view.StopRolling();
            dockHasFocus = false;
            dock.Visibility = Visibility.Collapsed;
        }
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
        dockHasFocus = true;
        view.Focus();
    }

    internal void PopOut()
    {
        if (popOut is not null) return;
        preferPopOut = true;
        dockHasFocus = false;
        dock.Content = null;
        dock.Visibility = Visibility.Collapsed;
        var window = new Window
        {
            Owner = owner,
            Icon = owner.Icon,
            Title = "WindowMix - Sampler",
            Width = 660,
            Height = 605,
            MinWidth = 365,
            MinHeight = 385,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };
        window.Content = PopOutContent(window);
        window.SetResourceReference(Window.BackgroundProperty, "Wm.Window");
        popOut = window;
        window.Closed += OnPopOutClosed;
        window.AddHandler(UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler(FocusOnPassiveClick), true);
        AttachKeys(window);
        view.SetPoppedOut(true);
        window.Show();
        view.Focus();
    }

    private UIElement PopOutContent(Window window)
    {
        if (view.History is not { } history) return view;
        popOutHistory = new HistoryCommandBindings(window, history);
        var layout = new DockPanel();
        var historyButton = new Button
        {
            Name = "SamplerHistoryButton",
            Content = "History",
            ToolTip = "See edits and use Undo or Redo.",
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 7, 14, 0)
        };
        historyButton.Click += (_, _) =>
        {
            if (owner is MainWindow main) main.ShowHistoryFor(window);
            else (standaloneHistory ??= new HistoryPresentation(history)).Show(window);
        };
        NameScope.SetNameScope(window, new NameScope());
        window.RegisterName(historyButton.Name, historyButton);
        DockPanel.SetDock(historyButton, System.Windows.Controls.Dock.Top);
        layout.Children.Add(historyButton);
        layout.Children.Add(view);
        return layout;
    }

    private void OnPopOutClosed(object? sender, EventArgs e)
    {
        if (sender is not Window window || !ReferenceEquals(popOut, window)) return;
        view.StopRolling();
        popOut = null;
        DetachFloatingKeys(window);
        ClearFloatingContent(window);
    }

    private void ClosePopOut()
    {
        if (popOut is not { } window) return;
        popOut = null;
        window.Closed -= OnPopOutClosed;
        DetachFloatingKeys(window);
        ClearFloatingContent(window);
        window.Close();
    }

    private void AttachKeys(Window window)
    {
        window.PreviewKeyDown += PlayShortcut;
        if (view.History is null) window.CommandBindings.Add(undo);
    }

    private void DetachKeys(Window window)
    {
        window.PreviewKeyDown -= PlayShortcut;
        window.CommandBindings.Remove(undo);
    }

    private void DetachFloatingKeys(Window window)
    {
        window.RemoveHandler(UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler(FocusOnPassiveClick));
        DetachKeys(window);
        popOutHistory?.Dispose();
        popOutHistory = null;
    }

    private void ClearFloatingContent(Window window)
    {
        if (window.Content is DockPanel layout) layout.Children.Remove(view);
        window.Content = null;
    }

    private bool HasSamplerContext(Window window) => window.IsActive &&
        (ReferenceEquals(window, popOut) ||
            ReferenceEquals(window, owner) && popOut is null && dock.IsVisible && dockHasFocus);

    private void TrackDockClick(object sender, MouseButtonEventArgs e)
    {
        if (popOut is not null || !dock.IsVisible) return;
        dockHasFocus = IsInsideSampler(e.OriginalSource as DependencyObject);
        if (dockHasFocus) FocusOnPassiveClick(sender, e);
    }

    private void TrackDockFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (popOut is null && dock.IsVisible)
            dockHasFocus = IsInsideSampler(e.NewFocus as DependencyObject);
    }

    private void FocusOnPassiveClick(object sender, MouseButtonEventArgs e)
    {
        if (!IsInteractive(e.OriginalSource as DependencyObject, undoOnly: false)) view.Focus();
    }

    private void PlayShortcut(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || Keyboard.Modifiers != ModifierKeys.None || !HasSamplerContext((Window)sender) ||
            !view.CanTogglePreview || IsInteractive(e.OriginalSource as DependencyObject, undoOnly: false))
            return;
        e.Handled = true;
        if (!e.IsRepeat) view.TogglePreviewFromKey();
    }

    private void CanUndoTake(object sender, CanExecuteRoutedEventArgs e)
    {
        if (!HasSamplerContext((Window)sender) || IsInteractive(e.OriginalSource as DependencyObject, undoOnly: true)) return;
        e.CanExecute = view.CanUndoActiveClip || view.CanRestorePreviousTake;
        e.Handled = true;
    }

    private void UndoTake(object sender, ExecutedRoutedEventArgs e)
    {
        if (!HasSamplerContext((Window)sender) || IsInteractive(e.OriginalSource as DependencyObject, undoOnly: true)) return;
        if (view.CanUndoActiveClip) { view.UndoActiveClip(); e.Handled = true; }
        else e.Handled = view.RestorePreviousTake();
    }

    private bool IsInsideSampler(DependencyObject? element)
    {
        for (var current = element; current is not null; current = Parent(current))
            if (ReferenceEquals(current, view)) return true;
        return false;
    }

    private bool IsInteractive(DependencyObject? element, bool undoOnly)
    {
        for (var current = element; current is not null && !ReferenceEquals(current, view); current = Parent(current))
        {
            if (current is TextBoxBase or PasswordBox or ComboBox { IsEditable: true }) return true;
            if (!undoOnly && current is ButtonBase or Selector or MenuItem or Hyperlink) return true;
            if (ReferenceEquals(current, owner) || ReferenceEquals(current, popOut)) break;
        }
        return false;
    }

    private static DependencyObject? Parent(DependencyObject element) => element switch
    {
        FrameworkContentElement content => content.Parent,
        Visual or Visual3D => VisualTreeHelper.GetParent(element) ??
            (element as FrameworkElement)?.Parent,
        _ => null
    };

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        view.HostToggleRequested -= ToggleHost;
        owner.RemoveHandler(UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler(TrackDockClick));
        owner.RemoveHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(TrackDockFocus));
        DetachKeys(owner);
        standaloneOwnerHistory?.Dispose();
        standaloneHistory?.Close();
        ClosePopOut();
        dock.Content = null;
        view.Dispose();
    }
}
