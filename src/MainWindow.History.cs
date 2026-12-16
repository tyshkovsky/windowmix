using Microsoft.Web.WebView2.Wpf;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace WindowMix;

public partial class MainWindow
{
    private HistoryPresentation? historyPresentation;

    private void AttachHistoryUI()
    {
        historyPresentation = new HistoryPresentation(history);
        var bindings = new HistoryCommandBindings(this, history);
        Closed += (_, _) =>
        {
            bindings.Dispose();
            historyPresentation?.Close();
        };
    }

    private void OpenHistoryClick(object sender, RoutedEventArgs e) => ShowHistoryFor(this);

    internal void ShowHistoryFor(Window host) => historyPresentation?.Show(host);
}

internal sealed class HistoryCommandBindings : IDisposable
{
    private readonly Window window;
    private readonly EditHistory history;
    private readonly CommandBinding undo;
    private readonly CommandBinding redo;

    internal HistoryCommandBindings(Window window, EditHistory history)
    {
        this.window = window;
        this.history = history;
        undo = new CommandBinding(ApplicationCommands.Undo, ExecuteUndo, CanUndo);
        redo = new CommandBinding(ApplicationCommands.Redo, ExecuteRedo, CanRedo);
        window.CommandBindings.Add(undo);
        window.CommandBindings.Add(redo);
    }

    private void CanUndo(object sender, CanExecuteRoutedEventArgs e) => CanApply(e, history.CanUndo);
    private void CanRedo(object sender, CanExecuteRoutedEventArgs e) => CanApply(e, history.CanRedo);

    private void CanApply(CanExecuteRoutedEventArgs e, bool available)
    {
        if (UsesNativeHistory(e.OriginalSource))
        {
            e.ContinueRouting = true;
            return;
        }
        e.CanExecute = available;
        e.Handled = true;
    }

    private void ExecuteUndo(object sender, ExecutedRoutedEventArgs e) => Apply(e, history.Undo);
    private void ExecuteRedo(object sender, ExecutedRoutedEventArgs e) => Apply(e, history.Redo);

    private void Apply(ExecutedRoutedEventArgs e, Func<bool> step)
    {
        if (UsesNativeHistory(e.OriginalSource)) return;
        e.Handled = true;
        step();
    }

    private bool UsesNativeHistory(object original) =>
        IsNativeInput(original as DependencyObject) ||
        ReferenceEquals(original, window) && Keyboard.FocusedElement is DependencyObject focused &&
        Window.GetWindow(focused) == window && IsNativeInput(focused);

    private static bool IsNativeInput(DependencyObject? element)
    {
        for (var current = element; current is not null;)
        {
            if (current is TextBoxBase or PasswordBox or ComboBox { IsEditable: true }
                or WebView2 or WebView2CompositionControl)
                return true;
            if (current is Window) break;
            current = current switch
            {
                FrameworkContentElement content => content.Parent,
                Visual or Visual3D => VisualTreeHelper.GetParent(current) ??
                    (current as FrameworkElement)?.Parent,
                _ => null
            };
        }
        return false;
    }

    public void Dispose()
    {
        window.CommandBindings.Remove(undo);
        window.CommandBindings.Remove(redo);
    }
}

internal sealed class HistoryPresentation(EditHistory history)
{
    private Window? reader;

    internal void Show(Window owner)
    {
        if (reader is { } current && current.Owner == owner)
        {
            if (current.WindowState == WindowState.Minimized) current.WindowState = WindowState.Normal;
            current.Activate();
            return;
        }
        Close();
        var window = CreateWindow(owner);
        reader = window;
        window.Show();
    }

    internal void Close() => reader?.Close();

    private Window CreateWindow(Window owner)
    {
        var window = new Window
        {
            Name = "EditHistoryWindow",
            Owner = owner,
            Icon = owner.Icon,
            Title = "WindowMix — History",
            FontFamily = owner.FontFamily,
            Width = 475,
            Height = 485,
            MinWidth = 340,
            MinHeight = 280,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };
        window.SetResourceReference(Control.BackgroundProperty, "Wm.Window");
        window.SetResourceReference(Control.ForegroundProperty, "Wm.Text");

        NameScope.SetNameScope(window, new NameScope());
        var layout = new DockPanel { Margin = new Thickness(14) };
        window.Content = layout;
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(toolbar, Dock.Top);
        layout.Children.Add(toolbar);
        var undoButton = new Button
        {
            Name = "HistoryUndoButton",
            Content = "Undo",
            ToolTip = "Undo the most recent applied edit (Ctrl+Z)",
            Command = ApplicationCommands.Undo,
            CommandTarget = window
        };
        var redoButton = new Button
        {
            Name = "HistoryRedoButton",
            Content = "Redo",
            ToolTip = "Apply the next undone edit (Ctrl+Y)",
            Command = ApplicationCommands.Redo,
            CommandTarget = window
        };
        toolbar.Children.Add(undoButton);
        toolbar.Children.Add(redoButton);
        window.RegisterName(undoButton.Name, undoButton);
        window.RegisterName(redoButton.Name, redoButton);
        var summary = new TextBlock { Margin = new Thickness(0, 7, 0, 8), TextWrapping = TextWrapping.Wrap };
        summary.SetResourceReference(TextBlock.ForegroundProperty, "Wm.Subtle");
        AutomationProperties.SetLiveSetting(summary, AutomationLiveSetting.Polite);
        DockPanel.SetDock(summary, Dock.Top);
        layout.Children.Add(summary);
        var actions = new ListBox { Name = "HistoryActions", Padding = new Thickness(5) };
        actions.SetResourceReference(Control.BackgroundProperty, "Wm.Field");
        actions.SetResourceReference(Control.ForegroundProperty, "Wm.Text");
        actions.SetResourceReference(Control.BorderBrushProperty, "Wm.Border");
        AutomationProperties.SetName(actions, "Edit history, oldest first");
        ScrollViewer.SetHorizontalScrollBarVisibility(actions, ScrollBarVisibility.Auto);
        layout.Children.Add(actions);
        window.RegisterName(actions.Name, actions);

        var bindings = new HistoryCommandBindings(window, history);
        history.Changed += Refresh;
        window.Loaded += (_, _) => Refresh();
        window.Closed += (_, _) =>
        {
            history.Changed -= Refresh;
            bindings.Dispose();
            if (ReferenceEquals(reader, window)) reader = null;
        };
        return window;

        void Refresh()
        {
            var labels = history.Labels;
            var position = history.Position;
            var rows = new string[labels.Count];
            for (var index = 0; index < labels.Count; index++)
            {
                var state = index >= position ? "Undone" : index == position - 1 ? "Current" : "";
                rows[index] = state.Length == 0 ? labels[index] : $"{labels[index]}  ·  {state}";
            }
            actions.ItemsSource = rows;
            summary.Text = rows.Length == 0 ? "No edits yet." : $"{position} of {rows.Length} edits applied";
            if (rows.Length > 0) actions.ScrollIntoView(rows[Math.Clamp(position - 1, 0, rows.Length - 1)]);
        }
    }
}
