using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace WindowMix;

internal sealed class StemClipStrip : FrameworkElement
{
    private const double OverlapBandHeight = 5;
    private const double LabelPadding = 4;
    private static readonly Typeface LabelFont = new("Segoe UI");
    private static readonly DependencyProperty TrackBrushProperty =
        RegisterBrush("TrackBrush", "#1A2330");
    private static readonly DependencyProperty ClipBrushProperty =
        RegisterBrush("ClipBrush", "#2C3B50");
    private static readonly DependencyProperty BoundaryBrushProperty =
        RegisterBrush("BoundaryBrush", "#64748B");
    private static readonly DependencyProperty AccentBrushProperty =
        RegisterBrush("AccentBrush", "#68DCCD");
    private static readonly DependencyProperty TextBrushProperty =
        RegisterBrush("TextBrush", "#F5F7FF");

    private readonly DrawingVisual playhead = new PlayheadVisual();
    private readonly MatrixTransform playheadTransform = new();
    private StemClip[] clips = [];
    private int totalFrames;
    private int? selectedId;
    private double? head;
    private StemClip? pressed;
    private double pressX;
    private int previewStart;
    private bool dragging;

    internal StemClipStrip()
    {
        Height = 26;
        ClipToBounds = true;
        Focusable = true;
        ToolTip = "Click to select. Drag to move. Click the bottom edge to cycle through overlapping clips.";
        SetResourceReference(TrackBrushProperty, "Wm.Wave");
        SetResourceReference(ClipBrushProperty, "Wm.Raised");
        SetResourceReference(BoundaryBrushProperty, "Wm.Subtle");
        SetResourceReference(AccentBrushProperty, "Wm.Accent");
        SetResourceReference(TextBrushProperty, "Wm.Text");
        playhead.Opacity = 0;
        playhead.Transform = playheadTransform;
        using (var context = playhead.RenderOpen())
            context.DrawRectangle(Brushes.White, null, new Rect(0, 0, 1, 1));
        AddVisualChild(playhead);
        SizeChanged += (_, _) => UpdateHead();
        Unloaded += (_, _) => Cancel();
    }

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) =>
        index == 0 ? playhead : throw new ArgumentOutOfRangeException(nameof(index));

    internal event Action<int, int>? Picked;
    internal event Action<int, int>? Moved;

    internal void ShowClips(IReadOnlyList<StemClip> clips, int totalFrames, int? selectedId)
    {
        totalFrames = Math.Max(0, totalFrames);
        var next = clips.ToArray();
        if (this.totalFrames != totalFrames || !this.clips.AsSpan().SequenceEqual(next))
        {
            Cancel();
            this.clips = next;
            this.totalFrames = totalFrames;
        }
        this.selectedId = selectedId;
        UpdateHead();
        InvalidateVisual();
    }

    internal void SetHead(double? normalized)
    {
        double? next = normalized is { } value && double.IsFinite(value) ? Math.Clamp(value, 0, 1) : null;
        if (head == next) return;
        head = next;
        UpdateHead();
    }

    protected override void OnRender(DrawingContext context)
    {
        if (ActualWidth < 1 || ActualHeight < 1) return;
        context.DrawRectangle(GetBrush(TrackBrushProperty), null, new Rect(RenderSize));
        if (totalFrames <= 0 || clips.Length == 0) return;

        var accent = GetBrush(AccentBrushProperty);
        var fill = GetBrush(ClipBrushProperty);
        var text = GetBrush(TextBrushProperty);
        var edge = new Pen(GetBrush(BoundaryBrushProperty), 1);
        var activeEdge = new Pen(accent, 1.5);
        var normalHeight = Math.Max(1, ActualHeight - OverlapBandHeight);
        var activeId = dragging ? pressed?.Id : selectedId;
        foreach (var clip in clips)
        {
            var start = dragging && pressed?.Id == clip.Id ? previewStart : clip.Start;
            var (left, width) = HorizontalBounds(start, clip.Length);
            var active = activeId == clip.Id;
            var bounds = new Rect(left, 1, width, Math.Max(0, normalHeight - 2));
            if (bounds.Height == 0) continue;
            context.DrawRoundedRectangle(fill, null, bounds, 2, 2);
            if (active)
            {
                context.PushOpacity(.23);
                context.DrawRoundedRectangle(accent, null, bounds, 2, 2);
                context.Pop();
            }
            if (width > 1)
            {
                var outline = new Rect(left + .5, bounds.Y + .5, width - 1, Math.Max(0, bounds.Height - 1));
                context.DrawRoundedRectangle(null, active ? activeEdge : edge, outline, 2, 2);
            }
            else
                context.DrawRectangle(active ? accent : edge.Brush, null, bounds);
            if (width >= 17)
                DrawLabel(context, clip.Id, bounds, text);
        }

        // Keep a narrow, selectable indication of lower clips even where the main band is covered.
        if (clips.Length > 1 && ActualHeight > OverlapBandHeight)
        {
            var stripTop = ActualHeight - OverlapBandHeight;
            var stripHeight = OverlapBandHeight - 1;
            var lowerFill = edge.Brush;
            context.PushOpacity(.45);
            foreach (var clip in clips)
            {
                var start = dragging && pressed?.Id == clip.Id ? previewStart : clip.Start;
                var (left, width) = HorizontalBounds(start, clip.Length);
                context.DrawRectangle(lowerFill, null, new Rect(left, stripTop, width, stripHeight));
            }
            context.Pop();
            foreach (var clip in clips)
            {
                if (activeId != clip.Id) continue;
                var (left, width) = HorizontalBounds(dragging ? previewStart : clip.Start, clip.Length);
                context.DrawRectangle(accent, null, new Rect(left, stripTop, width, stripHeight));
                break;
            }
        }
    }

    private void DrawLabel(DrawingContext context, int id, Rect bounds, Brush textBrush)
    {
        var label = bounds.Width >= 37 ? $"Clip {id}" : id.ToString(CultureInfo.CurrentCulture);
        var formatted = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            LabelFont, 10.5, textBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = bounds.Width - 2 * LabelPadding,
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis
        };
        context.DrawText(formatted, new Point(bounds.X + LabelPadding, bounds.Y + Math.Max(0, (bounds.Height - formatted.Height) / 2)));
    }

    private void UpdateHead()
    {
        if (head is not { } position || totalFrames <= 0 || ActualWidth < 1 || ActualHeight < 1)
        {
            playhead.Opacity = 0;
            return;
        }
        var width = Math.Min(1.5, ActualWidth);
        var x = Math.Clamp(position * ActualWidth, 0, ActualWidth - width);
        playheadTransform.Matrix = new Matrix(width, 0, 0, ActualHeight, x, 0);
        playhead.Opacity = 1;
    }

    private (double Left, double Width) HorizontalBounds(int start, int length)
    {
        var left = start * ActualWidth / totalFrames;
        var width = Math.Max(1, length * ActualWidth / totalFrames);
        return (Math.Min(left, ActualWidth - width), width);
    }

    private StemClip? Hit(double x, bool pickCovered)
    {
        if (!IsEnabled || totalFrames <= 0 || ActualWidth < 1 || !double.IsFinite(x) || x < 0 || x > ActualWidth)
            return null;
        StemClip? top = null;
        var nextUnderSelection = false;
        for (var index = clips.Length - 1; index >= 0; index--)
        {
            var clip = clips[index];
            var (left, width) = HorizontalBounds(clip.Start, clip.Length);
            if (x < left || x > left + width) continue;
            if (!pickCovered || nextUnderSelection) return clip;
            top ??= clip;
            nextUnderSelection = clip.Id == (selectedId ?? top.Value.Id);
        }
        return top;
    }

    internal bool Begin(double x) => Begin(x, pickCovered: false);

    internal bool Begin(double x, bool pickCovered)
    {
        if (pressed is not null) Cancel();
        if (Hit(x, pickCovered) is not { } clip) return false;
        pressed = clip;
        pressX = x;
        previewStart = clip.Start;
        dragging = false;
        return true;
    }

    internal void Move(double x)
    {
        if (pressed is not { } clip || ActualWidth < 1 || !double.IsFinite(x)) return;
        if (!dragging && Math.Abs(x - pressX) < SystemParameters.MinimumHorizontalDragDistance) return;
        var delta = (x - pressX) / ActualWidth * totalFrames;
        var start = (int)Math.Clamp(Math.Round(clip.Start + delta), 0, totalFrames - clip.Length);
        if (!dragging || previewStart != start)
        {
            dragging = true;
            previewStart = start;
            InvalidateVisual();
        }
    }

    internal void Complete(double x)
    {
        if (pressed is not { } clip) return;
        Move(x);
        var newStart = previewStart;
        var didDrag = dragging;
        Cancel();
        if (didDrag)
        {
            if (newStart != clip.Start) Moved?.Invoke(clip.Id, newStart);
        }
        else if (double.IsFinite(x) && ActualWidth >= 1)
        {
            var frame = (int)Math.Clamp(Math.Round(x / ActualWidth * totalFrames), 0, totalFrames - 1);
            Picked?.Invoke(clip.Id, frame);
        }
    }

    internal void Cancel()
    {
        if (pressed is null) return;
        pressed = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (dragging) InvalidateVisual();
        dragging = false;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var point = e.GetPosition(this);
        if (!Begin(point.X, point.Y >= ActualHeight - OverlapBandHeight)) return;
        if (!CaptureMouse())
        {
            Cancel();
            return;
        }
        Focus();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (pressed is null) return;
        if (e.LeftButton == MouseButtonState.Pressed)
            Move(e.GetPosition(this).X);
        else
            Cancel();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (pressed is null) return;
        e.Handled = true;
        Complete(e.GetPosition(this).X);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        Cancel();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key != Key.Escape || pressed is null) return;
        Cancel();
        e.Handled = true;
    }

    protected override void OnQueryCursor(QueryCursorEventArgs e)
    {
        base.OnQueryCursor(e);
        var point = e.GetPosition(this);
        if (pressed is null && Hit(point.X, point.Y >= ActualHeight - OverlapBandHeight) is null) return;
        e.Cursor = Cursors.SizeWE;
        e.Handled = true;
    }

    private Brush GetBrush(DependencyProperty property) => (Brush)GetValue(property);

    private static DependencyProperty RegisterBrush(string name, string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)!);
        brush.Freeze();
        return DependencyProperty.Register(name, typeof(Brush), typeof(StemClipStrip),
            new FrameworkPropertyMetadata(brush, FrameworkPropertyMetadataOptions.AffectsRender));
    }

    private sealed class PlayheadVisual : DrawingVisual
    {
        protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters) => null;
        protected override GeometryHitTestResult? HitTestCore(GeometryHitTestParameters hitTestParameters) => null;
    }
}
