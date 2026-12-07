using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WindowMix;

public partial class MainWindow
{
    private void OpenSupport(object sender, RoutedEventArgs e)
    {
        var links = ReadSupportLinks();
        var panel = new StackPanel { Margin = new Thickness(22) };
        var dialog = new Window
        {
            Owner = this,
            Title = "WindowMix - Support development",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Background = Background,
            Foreground = Foreground,
            FontFamily = FontFamily,
            Content = panel
        };
        panel.Children.Add(new TextBlock
        {
            Text = "Support development",
            FontSize = 23,
            FontWeight = FontWeights.SemiBold
        });
        panel.Children.Add(new TextBlock
        {
            Text = "WindowMix is free and open-source. If you find it useful, you can make a voluntary donation to help maintain and improve it. All features remain free for everyone.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 14)
        });
        var buttons = new WrapPanel();
        var status = new TextBlock { Foreground = Brushes.LightSteelBlue, TextWrapping = TextWrapping.Wrap };
        AddSupportButton(buttons, status, "Ko-fi", links?.KoFi, "ko-fi.com", "/");
        AddSupportButton(buttons, status, "GitHub Sponsors", links?.GitHubSponsors, "github.com", "/sponsors/");
        if (buttons.Children.Count == 0)
            status.Text = "Donation links are pending.";

        var close = new Button { Content = "Close", IsCancel = true, IsDefault = true };
        close.Click += (_, _) => dialog.Close();
        buttons.Children.Add(close);
        panel.Children.Add(buttons);
        status.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Add(status);
        dialog.ShowDialog();
    }

    private static void AddSupportButton(WrapPanel buttons, TextBlock status, string label, string? address,
        string host, string pathPrefix)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var url) ||
            url.Scheme != Uri.UriSchemeHttps || !url.IsDefaultPort || url.UserInfo.Length != 0 ||
            !url.Host.Equals(host, StringComparison.OrdinalIgnoreCase) ||
            !url.AbsolutePath.StartsWith(pathPrefix, StringComparison.Ordinal) ||
            url.AbsolutePath.TrimEnd('/').Length < pathPrefix.Length || url.Query.Length != 0 || url.Fragment.Length != 0)
            return;

        var button = new Button { Content = label };
        button.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            { status.Text = "Could not open the link in your default browser."; }
        };
        buttons.Children.Add(button);
    }

    private static SupportLinks? ReadSupportLinks()
    {
        try
        {
            using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "funding.json"));
            return JsonSerializer.Deserialize<SupportLinks>(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { return null; }
    }

    private sealed record SupportLinks(string? KoFi, string? GitHubSponsors);
}
