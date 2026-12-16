using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace WindowMix;

public partial class MainWindow
{
    private PresentationMenu controlViews = null!;

    private void SetupControlViews(string folder)
    {
        AutomationProperties.SetName(a.Trim, "Deck A level");
        AutomationProperties.SetName(b.Trim, "Deck B level");
        AutomationProperties.SetName(Master, "Master output");
        foreach (ComboBoxItem option in AppearancePicker.Items)
        {
            var item = new MenuItem { Header = option.Content, IsCheckable = true };
            item.Click += (_, _) =>
            {
                if (grooveActive) SetGroove(false);
                AppearancePicker.SelectedItem = option;
                item.IsChecked = true;
            };
            AppearanceMenu.Items.Add(item);
        }
        void SyncAppearance()
        {
            for (int i = 0; i < AppearanceMenu.Items.Count; i++)
                ((MenuItem)AppearanceMenu.Items[i]).IsChecked = AppearancePicker.SelectedIndex == i;
        }
        SyncAppearance();
        AppearancePicker.SelectionChanged += (_, _) => SyncAppearance();
        controlViews = new PresentationMenu(Path.Combine(folder, "control-views.json"), a, b, Master,
            ViewMenu, SaveViews, RecallViews, ResetViews, Status);
    }

    private void ExitMixer(object sender, RoutedEventArgs e) => Close();

    private void ShowControlHelp(object sender, RoutedEventArgs e) =>
        Status.Text = "Choose knobs or faders under View. Drag knobs up or down. Use arrows for small steps, Page Up or Down for larger steps and Home or End for limits.";
}
