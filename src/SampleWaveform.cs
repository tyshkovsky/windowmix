using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace WindowMix;

public sealed class SampleWaveform : FrameworkElement
{
    internal Brush? LaneInk { get; set; }
    private static readonly Brush Selected = CreateBrush("#24394C");
    private static readonly Brush WaveColor = CreateBrush("#68DCCD");
    private static readonly Brush UnselectedWave = CreateBrush("#52647D");
    private static readonly Brush EndColor = CreateBrush("#B2A2FF");
    private static readonly Brush RecordHead = CreateBrush("#F294A9");
    private static readonly Brush PreviewHead = CreateBrush("#F5F7FF");
    private static readonly Brush CenterLine = CreateBrush("#304057");
    private static readonly (Brush Selected, Brush Dimmed)[,] BandColors = CreateBandColors();
    private const int BlendSteps = 20;
    private const double GripWidth = 6;
    private const double PreviewHeadWidth = 2;

    private readonly DrawingVisual previewHead = new PreviewHeadVisual();
    private readonly MatrixTransform previewHeadTransform = new();
    private SamplePeak[] peaks = [];
    private double start;
    private double end = 1;
    private double minimumFraction;
    private bool selectionEnabled;
    private bool live;
    private double capturedSeconds;
    private Gesture gesture;
    private Point origin;
    private (double Left, double Right) dragRange;
    private bool hasMoved;
    private bool hasSlid;

    public SampleWaveform()
    {
        previewHead.Opacity = 0;
        previewHead.Transform = previewHeadTransform;
        using (var drawing = previewHead.RenderOpen())
            drawing.DrawRectangle(PreviewHead, null, new Rect(0, 0, 1, 1));
        AddVisualChild(previewHead);
        SizeChanged += (_, _) => UpdatePreviewHead();
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) =>
        index == 0 ? previewHead : throw new ArgumentOutOfRangeException(nameof(index));

    internal event Action<double, double>? SelectionChanged;
    internal event Action? ExportRequested;
    internal event Action<double>? CueRequested;

    internal double CapturedSeconds => live ? capturedSeconds : 0;
    internal bool HasLiveSignal => live && Array.Exists(peaks, peak => peak.Minimum != 0 || peak.Maximum != 0);
    internal double LiveWaveformWidth => ActualWidth * CapturedSeconds / (CapturedSeconds + 8);
    internal double? PreviewPosition { get; private set; }

    internal void SetPreviewPosition(double? position)
    {
        var next = position.HasValue ? Math.Clamp(position.Value, 0, 1) : (double?)null;
        if (PreviewPosition == next) return;
        PreviewPosition = next;
        UpdatePreviewHead();
    }

    private void UpdatePreviewHead()
    {
        if (live || peaks.Length == 0 || PreviewPosition is not { } position || ActualWidth < 1 || ActualHeight < 1)
        {
            previewHead.Opacity = 0;
            return;
        }

        // Move the retained overlay without redrawing or hit-testing every spectrum bar.
        var width = Math.Min(PreviewHeadWidth, ActualWidth);
        var x = Math.Clamp(position * ActualWidth, 0, ActualWidth - width);
        previewHeadTransform.Matrix = new Matrix(width, 0, 0, ActualHeight, x, 0);
        previewHead.Opacity = 1;
    }

    internal void SetPeaks(SamplePeak[] values)
    {
        peaks = values;
        live = false;
        UpdatePreviewHead();
        InvalidateVisual();
    }

    internal void SetLivePeaks(SamplePeak[] values, double elapsedSeconds)
    {
        peaks = values;
        live = true;
        capturedSeconds = elapsedSeconds;
        UpdatePreviewHead();
        InvalidateVisual();
    }

    internal void SetSelectionEnabled(bool enabled)
    {
        if (selectionEnabled == enabled) return;
        selectionEnabled = enabled;
        if (!enabled) EndGesture();
        Mouse.UpdateCursor();
        InvalidateVisual();
    }

    internal void SetSelection(double inPoint, double outPoint, double minimumWidth = 0)
    {
        start = Math.Clamp(inPoint, 0, 1);
        end = Math.Clamp(outPoint, start, 1);
        minimumFraction = minimumWidth;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext context)
    {
        if (ActualWidth < 1 || ActualHeight < 1 || (!live && peaks.Length == 0)) return;

        context.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var left = start * ActualWidth;
        var right = end * ActualWidth;
        var middle = ActualHeight / 2;
        var amplitude = middle * .92;
        // Leave visible room for new audio as the timeline expands.
        var plottedWidth = live ? LiveWaveformWidth : ActualWidth;
        if (live)
            context.DrawRectangle(CenterLine, null, new Rect(0, middle, ActualWidth, 1));
        else
            context.DrawRectangle(Selected, null, new Rect(left, 0, right - left, ActualHeight));
        var step = plottedWidth / Math.Max(1, peaks.Length);
        var barWidth = Math.Max(.7, step * .7);
        for (var index = 0; index < peaks.Length; index++)
        {
            var x = index * step;
            var peak = peaks[index];
            var top = middle - peak.Maximum * amplitude;
            var bottom = middle - peak.Minimum * amplitude;
            context.DrawRectangle(LaneInk ?? GetBandBrush(peak.Bands, live || (x >= left && x <= right)), null,
                new Rect(x, top, barWidth, Math.Max(1, bottom - top)));
        }
        if (live)
        {
            context.DrawRectangle(RecordHead, null, new Rect(plottedWidth, 0, 2, ActualHeight));
        }
        else
        {
            DrawGrip(context, left, WaveColor);
            DrawGrip(context, right, EndColor);
        }
    }

    private static Brush GetBandBrush(WaveformBands bands, bool selected)
    {
        var total = bands.Bass + bands.Mid + bands.Treble;
        if (total <= 0) return selected ? WaveColor : UnselectedWave;
        var bass = Math.Clamp((int)Math.Round(bands.Bass / total * BlendSteps), 0, BlendSteps);
        var mid = Math.Clamp((int)Math.Round(bands.Mid / total * BlendSteps), 0, BlendSteps - bass);
        var colors = BandColors[bass, mid];
        return selected ? colors.Selected : colors.Dimmed;
    }

    private static (Brush, Brush)[,] CreateBandColors()
    {
        var colors = new (Brush, Brush)[BlendSteps + 1, BlendSteps + 1];
        for (var bass = 0; bass <= BlendSteps; bass++)
        {
            for (var mid = 0; mid <= BlendSteps - bass; mid++)
            {
                var treble = BlendSteps - bass - mid;
                // Bass red, mids amber, treble blue. Cache blends for both selection states.
                var red = (244 * bass + 255 * mid + 106 * treble) / BlendSteps;
                var green = (91 * bass + 194 * mid + 163 * treble) / BlendSteps;
                var blue = (101 * bass + 91 * mid + 255 * treble) / BlendSteps;
                colors[bass, mid] = (FromRgb(red, green, blue, 1), FromRgb(red, green, blue, .66));
            }
        }
        return colors;
    }

    private static Brush FromRgb(int red, int green, int blue, double brightness)
    {
        var brush = new SolidColorBrush(Color.FromRgb((byte)(red * brightness), (byte)(green * brightness),
            (byte)(blue * brightness)));
        brush.Freeze();
        return brush;
    }

    private void DrawGrip(DrawingContext context, double x, Brush color)
    {
        context.DrawRectangle(color, null, new Rect(Math.Clamp(x - 1, 0, Math.Max(0, ActualWidth - 2)), 0, 2, ActualHeight));
        var width = Math.Min(GripWidth, ActualWidth);
        var gripX = Math.Clamp(x - width / 2, 0, ActualWidth - width);
        var height = Math.Min(7, ActualHeight / 2);
        context.DrawRectangle(color, null, new Rect(gripX, 0, width, height));
        context.DrawRectangle(color, null, new Rect(gripX, ActualHeight - height, width, height));
    }

    protected override void OnQueryCursor(QueryCursorEventArgs e)
    {
        base.OnQueryCursor(e);
        var action = gesture != Gesture.None ? gesture : GetGesture(e.GetPosition(this).X, Keyboard.Modifiers);
        e.Cursor = action switch
        {
            Gesture.TrimStart or Gesture.TrimEnd => Cursors.SizeWE,
            Gesture.Select => Cursors.Cross,
            Gesture.Slide => Cursors.SizeAll,
            _ => Cursors.Arrow
        };
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!BeginPointerGesture(e.GetPosition(this), Keyboard.Modifiers)) return;
        if (CaptureMouse()) e.Handled = true;
        else EndGesture();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (MovePointerGesture(e.GetPosition(this), e.LeftButton == MouseButtonState.Pressed, Keyboard.Modifiers))
            e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (CompletePointerGesture(e.GetPosition(this))) e.Handled = true;
    }

    internal EditHistory? History { get; set; }
    internal bool BeginPointerGesture(Point point, ModifierKeys modifiers)
    {
        if (!ContainsPoint(point)) return false;
        gesture = GetGesture(point.X, modifiers);
        if (gesture == Gesture.None) return false;
        History?.BeginGesture(this);
        origin = point;
        dragRange = (start, end);
        hasMoved = hasSlid = false;
        return true;
    }

    internal bool MovePointerGesture(Point point, bool leftButtonPressed, ModifierKeys modifiers)
    {
        if (gesture == Gesture.None) return false;
        if (!leftButtonPressed)
        {
            EndGesture();
            return false;
        }
        hasMoved |= MovedFromOrigin(point);
        if (!hasMoved) return false;

        if (gesture != Gesture.Slide)
        {
            ApplySelectionGesture(gesture, origin.X, point.X);
        }
        else if (ContainsPoint(point))
        {
            ApplySlide(point.X);
        }
        else if (modifiers == ModifierKeys.None && BeyondExportBoundary(point))
        {
            // Keep the last in-bounds edit and finish mouse capture before entering the native drag loop.
            EndGesture();
            ExportRequested?.Invoke();
        }
        return true;
    }

    internal bool CompletePointerGesture(Point point)
    {
        if (gesture == Gesture.None) return false;
        var click = !hasMoved && !MovedFromOrigin(point);
        if (!click)
        {
            if (gesture != Gesture.Slide) ApplySelectionGesture(gesture, origin.X, point.X);
            else if (ContainsPoint(point)) ApplySlide(point.X);
        }
        EndGesture();
        if (click && ContainsPoint(point)) CueRequested?.Invoke(Math.Clamp(point.X / ActualWidth, 0, 1));
        return true;
    }

    private bool MovedFromOrigin(Point point) =>
        Math.Abs(point.X - origin.X) >= SystemParameters.MinimumHorizontalDragDistance ||
        Math.Abs(point.Y - origin.Y) >= SystemParameters.MinimumVerticalDragDistance;

    private bool ContainsPoint(Point point) =>
        point.X >= 0 && point.X <= ActualWidth && point.Y >= 0 && point.Y <= ActualHeight;

    private bool BeyondExportBoundary(Point point)
    {
        var horizontalMargin = SystemParameters.MinimumHorizontalDragDistance;
        var verticalMargin = SystemParameters.MinimumVerticalDragDistance;
        return point.X <= -horizontalMargin || point.X >= ActualWidth + horizontalMargin ||
            point.Y <= -verticalMargin || point.Y >= ActualHeight + verticalMargin;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        History?.EndGesture(this);
        gesture = Gesture.None;
        hasMoved = false;
    }

    internal Gesture GetGesture(double x, ModifierKeys modifiers)
    {
        if (!selectionEnabled || live || peaks.Length == 0 || ActualWidth <= 0) return Gesture.None;
        if ((modifiers & ModifierKeys.Shift) != 0) return Gesture.Select;
        if (modifiers != ModifierKeys.None) return Gesture.None;
        var left = start * ActualWidth;
        var right = end * ActualWidth;
        var within = x > left && x < right;
        // Keep the center draggable even when a selection is narrower than both edge grips.
        var grip = within ? Math.Min(GripWidth, (right - left) / 3) : GripWidth;
        var leftDistance = Math.Abs(x - left);
        var rightDistance = Math.Abs(x - right);
        if (Math.Min(leftDistance, rightDistance) <= grip)
            return leftDistance <= rightDistance ? Gesture.TrimStart : Gesture.TrimEnd;
        return within ? Gesture.Slide : Gesture.Select;
    }

    internal void ApplySelectionGesture(Gesture action, double originX, double currentX)
    {
        if (!selectionEnabled || live || ActualWidth <= 0) return;
        var position = Math.Clamp(currentX / ActualWidth, 0, 1);
        switch (action)
        {
            case Gesture.TrimStart:
                ChangeSelection(Math.Min(position, Math.Max(0, end - minimumFraction)), end);
                break;
            case Gesture.TrimEnd:
                ChangeSelection(start, Math.Max(position, Math.Min(1, start + minimumFraction)));
                break;
            case Gesture.Select:
                var anchor = Math.Clamp(originX / ActualWidth, 0, 1);
                var left = Math.Min(anchor, position);
                var right = Math.Max(anchor, position);
                if (right - left < minimumFraction)
                {
                    if (position < anchor)
                    {
                        left = Math.Max(0, right - minimumFraction);
                        right = left + minimumFraction;
                    }
                    else
                    {
                        right = Math.Min(1, left + minimumFraction);
                        left = right - minimumFraction;
                    }
                }
                if (right > left) ChangeSelection(left, right);
                break;
        }
    }

    private void ApplySlide(double x)
    {
        var horizontal = x - origin.X;
        if (!hasSlid && Math.Abs(horizontal) < SystemParameters.MinimumHorizontalDragDistance) return;
        hasSlid = true;
        var shift = horizontal / ActualWidth;
        var (left, right) = dragRange;
        if (minimumFraction <= 0)
        {
            shift = Math.Clamp(shift, -left, 1 - right);
            ChangeSelection(left + shift, right + shift);
            return;
        }

        // Both samplers pass one source frame as the minimum trim. Round one displacement
        // and move the whole range so half-frame ties cannot change the selected length.
        var frames = (int)Math.Round(1 / minimumFraction);
        var first = (int)Math.Round(left * frames);
        var last = (int)Math.Round(right * frames);
        var moved = Math.Clamp((int)Math.Round(shift * frames, MidpointRounding.AwayFromZero), -first, frames - last);
        var nextFirst = first + moved;
        var nextLast = last + moved;
        if ((int)Math.Round(start * frames) == nextFirst && (int)Math.Round(end * frames) == nextLast) return;
        ChangeSelection(nextFirst / (double)frames, nextLast / (double)frames);
    }

    private void ChangeSelection(double left, double right)
    {
        if (start == left && end == right) return;
        SetSelection(left, right, minimumFraction);
        SelectionChanged?.Invoke(left, right);
    }

    private void EndGesture()
    {
        History?.EndGesture(this);
        gesture = Gesture.None;
        hasMoved = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    internal enum Gesture
    {
        None,
        Select,
        TrimStart,
        TrimEnd,
        Slide
    }

    private static Brush CreateBrush(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)!);
        brush.Freeze();
        return brush;
    }

    private sealed class PreviewHeadVisual : DrawingVisual
    {
        protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters) => null;
        protected override GeometryHitTestResult? HitTestCore(GeometryHitTestParameters hitTestParameters) => null;
    }
}
