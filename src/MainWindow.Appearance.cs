using System.IO;
using System.Windows.Controls;

namespace WindowMix;

public partial class MainWindow
{
    private readonly string appearancePath;
    internal MixerTheme Appearance { get; private set; }

    internal void SetAppearance(MixerTheme style, bool persist = true)
    {
        if (grooveActive) SetGroove(false);
        MixerAppearance.Apply(style);
        Appearance = style;
        if (AppearancePicker.SelectedIndex != (int)style)
            AppearancePicker.SelectedIndex = (int)style;
        if (!persist) return;
        try { MixerAppearance.Save(appearancePath, style); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = "Appearance changed. The preference could not be saved.";
        }
    }

    private void AppearanceChanged(object sender, SelectionChangedEventArgs e)
    {
        var index = AppearancePicker.SelectedIndex;
        if (index >= 0 && (int)Appearance != index)
            SetAppearance((MixerTheme)index);
    }
}
