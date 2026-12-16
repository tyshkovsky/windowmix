using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace WindowMix;

public partial class MainWindow
{
    private readonly string soundSettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WindowMix", "sound-settings.json");
    private SoundSettingsWindow? soundSettingsWindow;
    private const int DefaultFadeDuration = 5, MinFadeDuration = 1, MaxFadeDuration = 30;
    private int fadeDurationSeconds = DefaultFadeDuration;
    private int activeFadeSeconds = DefaultFadeDuration;
    private string? soundSettingsWarning;
    private sealed record SavedSoundSettings(int Version, int FadeDurationSeconds);

    private void LoadSoundSettings()
    {
        if (selfTest || Environment.GetCommandLineArgs().Contains("--midi-self-test") || !File.Exists(soundSettingsPath)) return;
        try
        {
            var settings = JsonSerializer.Deserialize<SavedSoundSettings>(File.ReadAllText(soundSettingsPath));
            if (settings?.Version != 1 || settings.FadeDurationSeconds is < MinFadeDuration or > MaxFadeDuration)
                throw new JsonException("Invalid sound settings.");
            fadeDurationSeconds = settings.FadeDurationSeconds;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            soundSettingsWarning = "Could not read the previous fade duration. Using 5 seconds.";
        }
    }

    private void SaveSoundSettings()
    {
        if (selfTest) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(soundSettingsPath)!);
            var temporary = soundSettingsPath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(new SavedSoundSettings(1, fadeDurationSeconds)));
            File.Move(temporary, soundSettingsPath, true);
            soundSettingsWarning = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            soundSettingsWarning = "Could not save your fade duration.";
            if (!closed) Status.Text = soundSettingsWarning;
        }
    }

    private void OpenSoundSettings(object sender, RoutedEventArgs e)
    {
        if (closed) return;
        if (soundSettingsWindow is { } existing) { existing.Activate(); return; }

        var originalDuration = fadeDurationSeconds;
        var settings = new SoundSettingsWindow(Master, Linear, fadeDurationSeconds,
            MinFadeDuration, MaxFadeDuration, soundSettingsWarning) { Owner = this };
        history.Watch(settings.OutputVolume);
        history.Watch(settings.FadeDuration);
        settings.FadeDuration.ValueChanged += (_, change) =>
        {
            var before = (int)change.OldValue;
            var after = (int)change.NewValue;
            fadeDurationSeconds = after;
            UpdateFadeButton();
            history.Push("Auto fade duration", () => SetDuration(before), () => SetDuration(after), FadeButton);
        };
        void SetDuration(int seconds)
        {
            fadeDurationSeconds = seconds;
            if (soundSettingsWindow is { } current) current.FadeDuration.Value = seconds;
            UpdateFadeButton();
            if (soundSettingsWindow is null && !FixtureMode) SaveSoundSettings();
        }
        settings.Closed += (_, _) =>
        {
            soundSettingsWindow = null;
            if (fadeDurationSeconds != originalDuration) SaveSoundSettings();
        };
        soundSettingsWindow = settings;
        settings.Show();
    }

    private bool RunSoundSettingsSelfTest()
    {
        var master = Master.Value;
        var linear = Linear.IsChecked;
        var duration = fadeDurationSeconds;
        // Invoke the same settings command as the keyboard and menu.
        SoundMenuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if (soundSettingsWindow is not { } settings) return false;
        try
        {
            settings.OutputVolume.SetCurrentValue(RangeBase.ValueProperty, .42);
            settings.LinearFade.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
            var applies = Master.Value == .42 && Linear.IsChecked == true;
            Master.Value = .71;
            Linear.IsChecked = false;
            var follows = settings.OutputVolume.Value == .71 && settings.LinearFade.IsChecked == false;
            settings.FadeDuration.Value = 2;
            AutoFade(this, new RoutedEventArgs());
            settings.FadeDuration.Value = 7;
            var durationWorks = activeFadeSeconds == 2 && fadeDurationSeconds == 7;
            StopFade();
            return applies && follows && durationWorks && Equals(FadeButton.Content, "Auto fade - 7s");
        }
        finally
        {
            settings.Close();
            Master.Value = master;
            Linear.IsChecked = linear;
            fadeDurationSeconds = duration;
            StopFade();
        }
    }
}

internal sealed class SoundSettingsWindow : Window
{
    public Slider OutputVolume { get; } = new() { Minimum = 0, Maximum = 1, SmallChange = .01, LargeChange = .1, Height = 36 };
    public CheckBox LinearFade { get; } = new() { Content = "Use linear crossfade", Foreground = Brushes.White };
    public Slider FadeDuration { get; } = new() { IsSnapToTickEnabled = true, TickFrequency = 1, SmallChange = 1, LargeChange = 5, Height = 36 };

    public SoundSettingsWindow(Slider master, CheckBox linear, int duration, int minDuration, int maxDuration, string? warning)
    {
        Title = "WindowMix - Sound";
        Width = 480;
        MinHeight = 340;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(12, 16, 24));
        Foreground = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");

        var panel = new StackPanel { Margin = new Thickness(22) };
        Content = panel;
        panel.Children.Add(new TextBlock { Text = "Sound", FontSize = 23, FontWeight = FontWeights.SemiBold });
        OutputVolume.SetBinding(RangeBase.ValueProperty, new Binding(nameof(Slider.Value)) { Source = master, Mode = BindingMode.TwoWay });
        LinearFade.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(CheckBox.IsChecked)) { Source = linear, Mode = BindingMode.TwoWay });
        FadeDuration.Minimum = minDuration;
        FadeDuration.Maximum = maxDuration;
        FadeDuration.Value = duration;
        AddSlider(panel, "Master volume", OutputVolume, "{0:P0}");
        LinearFade.Margin = new Thickness(0, 12, 0, 0);
        panel.Children.Add(LinearFade);
        panel.Children.Add(Help("The default curve keeps a blend fuller near the middle."));
        AddSlider(panel, "Auto fade duration", FadeDuration, "{0:0} seconds");

        panel.Children.Add(Help("Choose speakers or an audio interface in Windows Sound settings."));
        var openWindowsSound = new Button { Content = "Windows Sound settings", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(openWindowsSound);
        var status = Help(warning ?? "");
        panel.Children.Add(status);
        openWindowsSound.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            { status.Text = "Open Settings > System > Sound in Windows."; }
        };
    }

    private static void AddSlider(Panel panel, string title, Slider slider, string format)
    {
        var row = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        var value = new TextBlock { Foreground = Brushes.LightSteelBlue };
        value.SetBinding(TextBlock.TextProperty, new Binding(nameof(Slider.Value)) { Source = slider, StringFormat = format });
        DockPanel.SetDock(value, Dock.Right);
        row.Children.Add(value);
        row.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold });
        AutomationProperties.SetName(slider, title);
        panel.Children.Add(row);
        panel.Children.Add(slider);
    }

    private static TextBlock Help(string text) => new()
    {
        Text = text, Foreground = Brushes.LightSteelBlue, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0)
    };
}
