using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WindowMix;

internal sealed class SignedInTabsWindow : Window
{
    private const string MusicUrl = "https://music.youtube.com/";
    private readonly TextBlock status = new()
    {
        TextWrapping = TextWrapping.Wrap,
        Foreground = Brushes.LightGoldenrodYellow,
        Margin = new Thickness(0, 10, 0, 0),
        Visibility = Visibility.Collapsed
    };

    public SignedInTabsWindow()
    {
        Title = "WindowMix - Mix signed-in tabs";
        Width = 580;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(12, 16, 24));
        Foreground = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");

        var panel = new StackPanel { Margin = new Thickness(22) };
        Content = panel;
        panel.Children.Add(new TextBlock
        {
            Text = "Mix signed-in tabs",
            FontSize = 23,
            FontWeight = FontWeights.SemiBold
        });

        AddStep(panel, "1. Sign in once",
            "Open YouTube Music in Chrome or Edge and sign in. Your session stays in that browser. Use the same browser profile for both tabs.");
        var browsers = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        browsers.Children.Add(CreateButton("Open in Chrome", () => OpenBrowser("chrome.exe", "Chrome")));
        browsers.Children.Add(CreateButton("Open in Edge", () => OpenBrowser("msedge.exe", "Edge")));
        panel.Children.Add(browsers);

        AddStep(panel, "2. Load Tab Crossfader",
            "In the same browser, go to chrome://extensions or edge://extensions. Turn on Developer mode, click Load unpacked, and select the TabCrossfader folder.");
        var openFolder = CreateButton("Open extension folder", OpenExtensionFolder);
        openFolder.HorizontalAlignment = HorizontalAlignment.Left;
        openFolder.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Add(openFolder);

        AddStep(panel, "3. Assign two tabs",
            "Open two music tabs. In the first tab, click the Tab Crossfader icon and select Use as deck A. In the second tab, select Use as deck B. Start both tracks and mix in the extension popup.");
        panel.Children.Add(new TextBlock
        {
            Text = "When you use signed-in tabs, the mixer is in the Tab Crossfader extension.",
            Foreground = Brushes.LightSlateGray,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 0)
        });
        panel.Children.Add(status);
    }

    private void OpenBrowser(string executable, string name)
    {
        Launch(executable, MusicUrl, $"Could not open {name}. Open it yourself and go to {MusicUrl}");
    }

    private void OpenExtensionFolder()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "TabCrossfader");
        if (!File.Exists(Path.Combine(folder, "manifest.json")))
        {
            ShowStatus("The extension folder is missing. Extract the full WindowMix portable ZIP and open the copy of WindowMix inside it.");
            return;
        }

        Launch(folder, "", "Could not open the extension folder. Find TabCrossfader beside WindowMix.exe.");
    }

    private void Launch(string target, string arguments, string failureMessage)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(target, arguments) { UseShellExecute = true });
            status.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            ShowStatus(failureMessage);
        }
    }

    private void ShowStatus(string message)
    {
        status.Text = message;
        status.Visibility = Visibility.Visible;
    }

    private static void AddStep(Panel panel, string title, string instructions)
    {
        panel.Children.Add(new TextBlock
        {
            Text = title,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 14, 0, 0)
        });
        panel.Children.Add(new TextBlock
        {
            Text = instructions,
            Foreground = Brushes.LightSteelBlue,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0)
        });
    }

    private static Button CreateButton(string label, Action click)
    {
        var button = new Button { Content = label };
        button.Click += (_, _) => click();
        return button;
    }
}
