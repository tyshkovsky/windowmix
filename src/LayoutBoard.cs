using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace WindowMix;

public sealed class LayoutBoard : Canvas
{
    public List<LayoutTile> Tiles { get; } = [];
    public LayoutTile? Selected { get; private set; }
    public bool Editing { get; private set; }
    public bool Snap { get; set; } = true;
    public event Action? Changed;
    public LayoutTile Add(string id, string title, FrameworkElement content, LayoutRect rectangle, double minWidth = 72, double minHeight = 56)
    {
        var tile = new LayoutTile(this, id, title, content, rectangle, minWidth, minHeight);
        Tiles.Add(tile); Children.Add(tile); tile.Place(rectangle, false); return tile;
    }
    public void SetEditing(bool editing)
    {
        Editing = editing;
        foreach (var tile in Tiles) tile.SetEditing(editing);
        if (editing && Tiles.Count > 0) Select(Selected ?? Tiles[0]);
        Changed?.Invoke();
    }
    public void Select(LayoutTile tile)
    {
        Selected = tile;
        foreach (var item in Tiles) item.Highlight(item == tile && Editing);
        // Keep selection reachable above overlapping controls while editing.
        if (Editing) SetZIndex(tile, 10001);
        foreach (var item in Tiles.Where(t => t != tile)) SetZIndex(item, item.Rectangle.Z);
        Changed?.Invoke();
    }
    public void Notify()
    {
        Width = Math.Max(1360, Tiles.Select(t => t.Rectangle.X + t.Rectangle.Width + 16).DefaultIfEmpty().Max());
        Height = Math.Max(800, Tiles.Select(t => t.Rectangle.Y + t.Rectangle.Height + 16).DefaultIfEmpty().Max());
        Changed?.Invoke();
    }
    public void Reset()
    {
        foreach (var tile in Tiles) tile.Place(tile.DefaultRectangle, false);
        Notify();
    }
    public Dictionary<string, LayoutRect> Snapshot() => Tiles.ToDictionary(t => t.Id, t => t.Rectangle);
    public void Restore(Dictionary<string, LayoutRect>? saved, bool resetMissing = false)
    {
        if (saved == null) return;
        foreach (var tile in Tiles)
        {
            if (saved.TryGetValue(tile.Id, out var rectangle) && rectangle != null) tile.Place(rectangle, false);
            else if (resetMissing) tile.Place(tile.DefaultRectangle, false);
        }
        Notify();
    }
}

public sealed class LayoutTile : Border
{
    private readonly LayoutBoard board;
    private readonly Grid body;
    private readonly Thumb move, resize;
    private readonly FrameworkElement content;
    private LayoutRect dragStart;
    private Point dragPointer;
    public string Id { get; }
    public string Title { get; }
    public LayoutRect DefaultRectangle { get; }
    public LayoutRect Rectangle { get; private set; }
    public double MinimumWidth { get; }
    public double MinimumHeight { get; }
    public LayoutTile(LayoutBoard board, string id, string title, FrameworkElement content, LayoutRect rectangle, double minWidth, double minHeight)
    {
        this.board = board; Id = id; Title = title; this.content = content;
        DefaultRectangle = Rectangle = dragStart = rectangle; MinimumWidth = minWidth; MinimumHeight = minHeight;
        SetResourceReference(BackgroundProperty, TileSurface(id));
        SetResourceReference(BorderBrushProperty, "Wm.Border");
        BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(8); Padding = new Thickness(7);
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });
        root.RowDefinitions.Add(new RowDefinition());
        Child = root;
        var rim = new Border
        {
            Margin = new Thickness(-5),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false
        };
        rim.SetResourceReference(BorderBrushProperty, "Wm.PanelRim");
        Grid.SetRowSpan(rim, 2);
        root.Children.Add(rim);
        var heading = new Grid();
        var label = new TextBlock { Text = title, FontSize = 10, TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Wm.Subtle");
        heading.Children.Add(label);
        move = Grip(Cursors.SizeAll, Brushes.Transparent); heading.Children.Add(move); root.Children.Add(heading);
        if (content is Button button) button.Padding = new Thickness(3, 0, 3, 0); if (content is TextBox addressBox) addressBox.Padding = new Thickness(3, 0, 3, 0); content.Margin = new Thickness(0); content.Width = double.NaN; content.Height = double.NaN;
        content.HorizontalAlignment = HorizontalAlignment.Stretch; content.VerticalAlignment = VerticalAlignment.Stretch;
        body = new Grid(); body.Children.Add(content); Grid.SetRow(body, 1); root.Children.Add(body);
        resize = Grip(Cursors.SizeNWSE, Brushes.Transparent);
        resize.SetResourceReference(Control.BackgroundProperty, "Wm.Focus");
        resize.Width = 14; resize.Height = 14; resize.HorizontalAlignment = HorizontalAlignment.Right; resize.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetRowSpan(resize, 2); root.Children.Add(resize);
        move.DragStarted += (_, _) => BeginDrag();
        resize.DragStarted += (_, _) => BeginDrag();
        move.DragDelta += (_, e) => { var offset = Mouse.GetPosition(board) - dragPointer; var dx = offset.X; var dy = offset.Y; Place(dragStart with { X = dragStart.X + dx, Y = dragStart.Y + dy }, board.Snap); };
        resize.DragDelta += (_, e) => { var offset = Mouse.GetPosition(board) - dragPointer; var dx = offset.X; var dy = offset.Y; Place(dragStart with { Width = dragStart.Width + dx, Height = dragStart.Height + dy }, board.Snap); };
        PreviewMouseDown += (_, _) => { if (board.Editing) board.Select(this); };
        SizeChanged += (_, _) => {
            if (content is Slider slider) slider.FontSize = Math.Clamp((ActualHeight - 36) * .4, 14, 64); if (content is Control control && content is not Slider)
                control.FontSize = Math.Clamp(13 * Math.Min(ActualWidth / DefaultRectangle.Width, ActualHeight / DefaultRectangle.Height), 9, 44);
        };
        SetEditing(false);
    }
    private void BeginDrag() { board.Select(this); dragStart = Rectangle; dragPointer = Mouse.GetPosition(board); }
    public void Place(LayoutRect rectangle, bool snap)
    {
        Rectangle = LayoutGeometry.Normalize(rectangle, DefaultRectangle, MinimumWidth, MinimumHeight, snap);
        Width = Rectangle.Width; Height = Rectangle.Height;
        Canvas.SetLeft(this, Rectangle.X); Canvas.SetTop(this, Rectangle.Y); Panel.SetZIndex(this, board.Editing && board.Selected == this ? 10001 : Rectangle.Z);
        board.Notify();
    }
    public void SetEditing(bool editing)
    {
        move.IsHitTestVisible = editing; resize.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        body.IsHitTestVisible = !editing;
        body.IsEnabled = !editing; // Prevent keyboard activation as well as mouse activation.
        Highlight(editing && board.Selected == this);
        Panel.SetZIndex(this, Rectangle.Z);
    }
    public void Highlight(bool selected) => SetResourceReference(BorderBrushProperty, selected ? "Wm.Focus" : "Wm.Border");

    private static string TileSurface(string id)
    {
        if (id is "crossfader" or "master" or "cut-a" or "cut-b" or "center" or "auto-fade" or "curve" or "level-a" or "level-b" or "mute-a" or "mute-b")
            return "Wm.MixerPanel";
        if (id.StartsWith("a-", StringComparison.Ordinal) || id.StartsWith("b-", StringComparison.Ordinal)
            || id.EndsWith("-a", StringComparison.Ordinal) || id.EndsWith("-b", StringComparison.Ordinal))
            return "Wm.DeckPanel";
        return "Wm.Panel";
    }

    private static Thumb Grip(Cursor cursor, Brush brush)
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        return new Thumb { Cursor = cursor, Background = brush, Template = new ControlTemplate(typeof(Thumb)) { VisualTree = border }, Focusable = false };
    }
}
