using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace WindowMix;

internal static class DistributionConsent
{
    internal static bool EnsureAccepted()
    {
        var termsPath = Path.Combine(AppContext.BaseDirectory, "DISTRIBUTION-TERMS.txt");
        if (!File.Exists(termsPath)) return true;
        try
        {
            var licensePath = Path.Combine(AppContext.BaseDirectory, "licenses", "Windows-SDK-LICENSE.rtf");
            var terms = File.ReadAllText(termsPath);
            var license = File.ReadAllBytes(licensePath);
            var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(terms).Concat(license).ToArray()));
            var receipt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WindowMix", "third-party-terms.txt");
            if (File.Exists(receipt) && File.ReadAllText(receipt) == fingerprint) return true;
            var dialog = new Window { Title = "WindowMix — third-party terms", Width = 760, Height = 650, WindowStartupLocation = WindowStartupLocation.CenterScreen };
            var panel = new DockPanel { Margin = new Thickness(18) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var accept = new Button { Content = "Agree and continue", IsEnabled = false, Margin = new Thickness(8) };
            var decline = new Button { Content = "Exit", Margin = new Thickness(8), IsCancel = true };
            buttons.Children.Add(decline); buttons.Children.Add(accept);
            DockPanel.SetDock(buttons, Dock.Bottom); panel.Children.Add(buttons);
            var consent = new CheckBox { Content = "I agree to the third-party terms shown above.", Margin = new Thickness(0, 12, 0, 12) };
            consent.Checked += (_, _) => accept.IsEnabled = true;
            consent.Unchecked += (_, _) => accept.IsEnabled = false;
            DockPanel.SetDock(consent, Dock.Bottom); panel.Children.Add(consent);
            var tabs = new TabControl();
            tabs.Items.Add(new TabItem { Header = "Distribution terms", Content = new TextBox { Text = terms, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
            var sdk = new RichTextBox { IsReadOnly = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            using (var stream = new MemoryStream(license)) new TextRange(sdk.Document.ContentStart, sdk.Document.ContentEnd).Load(stream, DataFormats.Rtf);
            tabs.Items.Add(new TabItem { Header = "Microsoft SDK agreement", Content = sdk });
            panel.Children.Add(tabs); dialog.Content = panel;
            accept.Click += (_, _) => dialog.DialogResult = true;
            if (dialog.ShowDialog() != true) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(receipt)!);
            File.WriteAllText(receipt, fingerprint);
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show("The third-party terms could not be loaded or saved. Extract the complete release again.\n\n" + ex.Message, "WindowMix", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }
}
