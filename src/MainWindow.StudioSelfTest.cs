using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WindowMix;

public partial class MainWindow
{
    private async Task CheckStudioRack()
    {
        object report;
        var passed = false;
        try
        {
            var folder = CreateAppearanceFixtureFolder();
            Width = 1404;
            Height = 1010;
            await LoadAppearanceDecks(folder);
            await SetAppearanceDeckRates();
            var sampler = await LoadAppearanceSampler(folder);
            var baseline = sampler.ReadAppearanceState();
            var navigation = (a.NavigationGeneration, b.NavigationGeneration);
            var first = a.Browser.CoreWebView2;
            var second = b.Browser.CoreWebView2;
            var visited = new List<string>();
            foreach (var theme in new[] { MixerTheme.StudioRack, MixerTheme.PortableTape, MixerTheme.ModernMixer, MixerTheme.Classic, MixerTheme.StudioRack })
            {
                AppearancePicker.SelectedIndex = (int)theme;
                await SettleDeckLayout();
                RequireDeckCheck(sampler.ReadAppearanceState() == baseline && Appearance == theme &&
                    first == a.Browser.CoreWebView2 && second == b.Browser.CoreWebView2 &&
                    (a.NavigationGeneration, b.NavigationGeneration) == navigation &&
                    DeckTestNear(Crossfader.Value, .42) && DeckTestNear(await ReadDeckAudioNumber(a, "playbackRate"), 1.08) &&
                    DeckTestNear(await ReadDeckAudioNumber(b, "playbackRate"), .92) &&
                    await ReadDeckAudioNumber(a, "currentTime") == 0 && await ReadDeckAudioNumber(b, "currentTime") == 0,
                    "Style switch changed deck or sampler state.");
                visited.Add(theme.ToString());
            }
            Brush BrushFor(string key) => (Brush)FindResource("Wm." + key);
            foreach (var key in new[] {"Window","Panel","MixerPanel","DeckPanel","Display","Player","Raised","CassetteShell"})
                RequireDeckCheck(BrushFor(key) is SolidColorBrush, "Expected a solid Studio Rack surface for " + key);
            double Light(string key)
            {
                var c = ((SolidColorBrush)BrushFor(key)).Color;
                return .2126 * c.ScR + .7152 * c.ScG + .0722 * c.ScB;
            }
            var ratios = new[] { ("Text","Panel"),("ButtonText","Raised"),("Subtle","Window"),
                ("DisplayText","Display"),("TileText","MixerPanel"),("Accent","DeckPanel") }
                .ToDictionary(pair => pair.Item1, pair => Math.Round((Light(pair.Item1) + .05) / (Light(pair.Item2) + .05), 2));
            RequireDeckCheck(ratios.Values.Min() >= 4.5, "Studio Rack text contrast failed.");
            var layouts = await CheckDeckTempoLayouts();
            LayoutScroll.ScrollToHome();
            await SettleDeckLayout();
            await Task.Delay(750);
            (int, int) Capture(string name)
            {
                var target = (FrameworkElement)Content;
                var w = (int)Math.Ceiling(target.ActualWidth + 32);
                var h = (int)Math.Ceiling(target.ActualHeight + 32);
                var surface = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                surface.Render(this);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(surface));
                using var file = File.Create(Path.Combine(AppContext.BaseDirectory, name));
                png.Save(file);
                return (w, h);
            }
            Capture("studio-sampler.png");
            OpenSampler(this, new RoutedEventArgs());
            Height = 982;
            LayoutScroll.ScrollToHome();
            await SettleDeckLayout();
            await Task.Delay(500);
            var (width, height) = Capture("studio-rack.png");
            passed = true;
            report = new { passed, width, height, themes = visited, ratios, layouts, paused = true };
        }
        catch (Exception ex) { report = new { passed, error = ex.ToString() }; }
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "studio-self-test.json"),
            JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Application.Current.Shutdown(passed ? 0 : 1);
    }
}
