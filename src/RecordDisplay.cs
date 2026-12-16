using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace WindowMix;

public sealed partial class RecordDisplay : Grid, IDisposable
{
    private readonly Ellipse label = new() { Width = 166, Height = 166 };
    private readonly TextBlock imprint = new() { Text = "WINDOW / MIX", Foreground = Brushes.Black, FontWeight = FontWeights.Bold, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel labels = new() { Margin = new Thickness(2,8,2,2) };
    private readonly Image cover = new() { Width = 166, Height = 166, Stretch = Stretch.UniformToFill, Clip = new EllipseGeometry(new Point(83,83),83,83) };
    private readonly TextBlock title = new() { Text = "No track metadata", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxHeight = 42 };
    private readonly TextBlock artist = new() { Foreground = Brushes.LightSlateGray, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxHeight = 34 };
    private readonly TextBlock details = new() { Text = "Play a track to show its cover", Foreground = Brushes.LightSlateGray, TextAlignment = TextAlignment.Center, FontSize = 10, TextWrapping = TextWrapping.Wrap };
    private readonly RotateTransform rotation = new();
    private readonly TextBlock tempo = new() { Text = "-- BPM", Foreground = Brushes.White, FontSize = 23, FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Center };
    private readonly TextBlock tempoSource = new() { Text = "Check BPM", Foreground = Brushes.LightGray, FontSize = 10, TextAlignment = TextAlignment.Center };
    private readonly Border tempoBadge;
    private readonly AnimationClock clock;
    public bool BpmVisible
    {
        get => tempoBadge.Visibility == Visibility.Visible;
        set => tempoBadge.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }
    private CancellationTokenSource? loading;
    private string artwork = "";
    private long revision;
    private double spinSpeed = 1;
    private bool disposed;
    public bool HasArtwork => cover.Source != null;
    public bool IsSpinning { get; private set; }
    public double Angle => rotation.Angle;
    public RecordDisplay(string accent)
    {
        RowDefinitions.Add(new RowDefinition()); RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var platter = new Grid { Width = 240, Height = 240, CacheMode = new BitmapCache(1.5) };
        var record = new Ellipse { StrokeThickness = 2 };
        record.SetResourceReference(Shape.FillProperty, "Wm.RecordBase");
        record.SetResourceReference(Shape.StrokeProperty, "Wm.RecordRim");
        platter.Children.Add(record);
        foreach (var size in new[] { 228,218,206,194,182 })
        {
            var groove = new Ellipse { Width = size, Height = size, StrokeThickness = 1 };
            groove.SetResourceReference(Shape.StrokeProperty, "Wm.RecordGroove");
            platter.Children.Add(groove);
        }
        label.SetResourceReference(Shape.FillProperty, accent.Equals("#B2A2FF", StringComparison.OrdinalIgnoreCase) ? "Wm.DeckB" : "Wm.DeckA");
        platter.Children.Add(label);
        platter.Children.Add(imprint);
        platter.Children.Add(cover);
        platter.Children.Add(new Ellipse { Width = 16, Height = 16, Fill = new SolidColorBrush(Color.FromRgb(13,17,25)), Stroke = Brushes.LightGray, StrokeThickness = 2 });
        // The BPM badge stays upright while only the vinyl rotates.
        var spinningLayer = new Grid { RenderTransformOrigin = new Point(.5,.5), RenderTransform = rotation };
        spinningLayer.Children.Add(platter);
        face.Children.Add(spinningLayer);
        var badgeText = new StackPanel(); badgeText.Children.Add(tempo); badgeText.Children.Add(tempoSource);
        tempoBadge = new Border { Child = badgeText, CornerRadius = new CornerRadius(8), Padding = new Thickness(12,6,12,6), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        tempoBadge.SetResourceReference(Border.BackgroundProperty, "Wm.RecordDisplay");
        tempo.SetResourceReference(TextBlock.ForegroundProperty, "Wm.RecordDisplayText");
        title.SetResourceReference(TextBlock.ForegroundProperty, "Wm.Text");
        artist.SetResourceReference(TextBlock.ForegroundProperty, "Wm.Subtle");
        details.SetResourceReference(TextBlock.ForegroundProperty, "Wm.Subtle");
        face.Children.Add(tempoBadge);
        var view = new Viewbox { Child = face, Stretch = Stretch.Uniform, Margin = new Thickness(4) }; Children.Add(view);
        labels.Children.Add(title); labels.Children.Add(artist); labels.Children.Add(details);
        SetRow(labels,1); Children.Add(labels);
        var animation = new DoubleAnimation(0,360,TimeSpan.FromSeconds(1.8)) { RepeatBehavior = RepeatBehavior.Forever };
        clock = (AnimationClock)animation.CreateClock(true); rotation.ApplyAnimationClock(RotateTransform.AngleProperty,clock); clock.Controller!.Pause();
    }
    public void SetTempo(double? bpm, string source, double rate, string? progress = null)
    {
        var label = progress != null ? "Checking..." : bpm is > 0 ? $"{bpm:0.0} BPM" : "-- BPM";
        if (tempo.Text != label) tempo.Text = label;
        var detail = progress ?? source;
        if (tempoSource.Text != detail) tempoSource.Text = detail;
        var ratio = Math.Clamp(rate, .5, 2);
        if (Math.Abs(spinSpeed-ratio) < .0001) return;
        spinSpeed = ratio;
        clock.Controller!.SpeedRatio = ratio;
    }
    public async Task UpdateAsync(NowPlayingSnapshot value)
    {
        if (disposed) return;
        title.Text = string.IsNullOrWhiteSpace(value.Title) ? "No track metadata" : value.Title;
        artist.Text = value.Artist ?? "";
        ToolTip = value.Album;
        SetPlaying(value.Playing);
        if (artwork == (value.Artwork ?? "")) return;
        artwork = value.Artwork ?? ""; var current = ++revision;
        loading?.Cancel(); loading?.Dispose(); loading = new CancellationTokenSource();
        var token = loading.Token;
        cover.Source = null;
        if (artwork.Length == 0) { details.Text = "No cover available"; return; }
        details.Text = "Loading cover...";
        try
        {
            var address = artwork;
            var bitmap = await Task.Run(async () =>
            {
                var bytes = await ArtworkDownload.LoadBytesAsync(address, token);
                token.ThrowIfCancellationRequested();
                var image = new BitmapImage();
                using var stream = new MemoryStream(bytes);
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = 512;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            },token);
            if (disposed || revision != current) return;
            cover.Source = bitmap;
            details.Text = IsSpinning ? "Playing" : "Paused";
        }
        catch (OperationCanceledException) { }
        catch { if (!disposed && revision == current) details.Text = "No cover available"; }
    }
    private void SetPlaying(bool playing)
    {
        if (playing == IsSpinning) return;
        IsSpinning = playing;
        if (playing) clock.Controller!.Resume(); else clock.Controller!.Pause();
        if (HasArtwork) details.Text = playing ? "Playing" : "Paused";
    }
    public void Dispose() { disposed = true; loading?.Cancel(); loading?.Dispose(); clock.Controller!.Stop(); }
}
