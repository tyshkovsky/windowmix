using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace WindowMix;

// Borrow live controls for a layout session. Restore in reverse order so sibling
// indices, focus order and style inheritance survive repeated switches.
internal sealed class GrooveParts : IDisposable
{
    private readonly Stack<Action> restore = new();
    public void Finally(Action action) => restore.Push(action);
    public void Dispose() { while (restore.TryPop(out var action)) action(); }

    public Border Slot(FrameworkElement element)
    {
        var parent = (Panel)element.Parent;
        int index = parent.Children.IndexOf(element);
        parent.Children.RemoveAt(index);
        var host = new Border { Child = element };
        Finally(() => { host.Child = null; parent.Children.Insert(index,element); });
        return host;
    }

    public void Set(DependencyObject target, DependencyProperty property, object value)
    {
        var previous = target.ReadLocalValue(property);
        target.SetValue(property,value);
        Finally(() =>
        {
            if (previous == DependencyProperty.UnsetValue) target.ClearValue(property);
            else target.SetValue(property,previous);
        });
    }

    public static SolidColorBrush Ink(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    public static TextBlock Text(string text, double size = 12, string color = "#F2E8D8") => new()
    {
        Text = text, FontSize = size, Foreground = Ink(color), VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold
    };

    public static TextBlock Read(TextBlock source, double size = 12, string color = "#F2E8D8")
    {
        var label = Text("",size,color);
        label.SetBinding(TextBlock.TextProperty,new Binding("Text") { Source = source });
        return label;
    }

    public static Grid GridOf(string columns, string rows = "*")
    {
        var grid = new Grid();
        static GridLength Length(string token) => token switch {
            "a" => GridLength.Auto, "*" => new GridLength(1,GridUnitType.Star),
            _ when token.EndsWith('*') => new GridLength(int.Parse(token[..^1]),GridUnitType.Star),
            _ => new GridLength(int.Parse(token)) };
        foreach (var col in columns.Split(' ')) grid.ColumnDefinitions.Add(new() { Width = Length(col) });
        foreach (var row in rows.Split(' ')) grid.RowDefinitions.Add(new() { Height = Length(row) });
        return grid;
    }

    public static void Put(Grid grid, FrameworkElement child, int x = 0, int y = 0, int span = 1)
    {
        Grid.SetColumn(child,x); Grid.SetRow(child,y); Grid.SetColumnSpan(child,span);
        grid.Children.Add(child);
    }

    public static Border Rack(UIElement body) => new()
    {
        Background = new LinearGradientBrush(Ink("#323131").Color,Ink("#1C1C1D").Color,90),
        BorderBrush = Ink("#64605B"), BorderThickness = new Thickness(1), Padding = new Thickness(6),
        Margin = new Thickness(3), CornerRadius = new CornerRadius(8), Child = body
    };

    public static Button Key(string name, string glyph, RoutedEventHandler click, string? caption = null)
    {
        var button = new Button { Content = Icon(glyph,caption), ToolTip = name,
            Margin = new Thickness(2), Padding = new Thickness(3,1,3,1), MinWidth = 30, MinHeight = 28 };
        AutomationProperties.SetName(button,name);
        button.Click += click;
        return button;
    }

    public static StackPanel Icon(string glyph, string? caption = null)
    {
        var stack = new StackPanel { Orientation = Orientation.Horizontal };
        stack.Children.Add(new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 17, VerticalAlignment = VerticalAlignment.Center });
        if (caption != null) stack.Children.Add(new TextBlock { Text = caption, Margin = new Thickness(6,0,0,0),
            VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
        return stack;
    }
}
