using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace WindowMix;

internal enum ParameterGroup { DeckEq, DeckLevels, Master }
internal record Presentation([property: JsonRequired] bool DeckEq = true,
    [property: JsonRequired] bool DeckLevels = false, [property: JsonRequired] bool Master = false)
{
    internal bool Rotary(ParameterGroup group) => group switch
    {
        ParameterGroup.DeckEq => DeckEq,
        ParameterGroup.DeckLevels => DeckLevels,
        ParameterGroup.Master => Master,
        _ => throw new ArgumentOutOfRangeException(nameof(group))
    };

    internal Presentation Choose(ParameterGroup group, bool rotary) => group switch
    {
        ParameterGroup.DeckEq => this with { DeckEq = rotary },
        ParameterGroup.DeckLevels => this with { DeckLevels = rotary },
        ParameterGroup.Master => this with { Master = rotary },
        _ => throw new ArgumentOutOfRangeException(nameof(group))
    };

    internal static Presentation Read(string path) =>
        JsonSerializer.Deserialize<Presentation>(File.ReadAllText(path)) ?? throw new JsonException();

    internal void Write(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(this));
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

internal sealed class PresentationMenu
{

    internal Presentation Current { get; private set; } = new();
    internal readonly Dictionary<(ParameterGroup, bool), MenuItem> Choices = [];
    private readonly Dictionary<ParameterGroup, Dial[]> dials = [];
    private readonly EqLayout[] bands;
    private readonly string path;
    private readonly TextBlock status;

    internal string? Warning { get; private set; }

    internal PresentationMenu(string path, BrowserDeck a, BrowserDeck b, Slider master,
        MenuItem view, MenuItem save, MenuItem recall, MenuItem reset, TextBlock status)
    {
        this.path = path;
        this.status = status;
        var left = a.TempoStrip;
        var right = b.TempoStrip;
        bands = [new(left.EqCells), new(right.EqCells)];
        var controls = new Dictionary<ParameterGroup, Slider[]> {
            [ParameterGroup.DeckEq] = [left.EqLow, left.EqMid, left.EqHigh, right.EqLow, right.EqMid, right.EqHigh],
            [ParameterGroup.DeckLevels] = [a.Trim, b.Trim],
            [ParameterGroup.Master] = [master]
        };
        var resources = new ResourceDictionary { Source = new Uri("/WindowMix;component/Presentation/Knob.xaml", UriKind.Relative) };
        var knob = (ControlTemplate)resources["Knob"];
        recall.IsEnabled = File.Exists(path + ".preset");
        save.Click += (_, _) => Try(() => { Current.Write(path + ".preset"); recall.IsEnabled = true; }, "Control preset saved.");
        recall.Click += (_, _) => Try(() => Apply(Presentation.Read(path + ".preset")), "Control preset restored.");
        reset.Click += (_, _) => Try(() => Apply(new()), "Control views reset.");
        foreach (var (group, title) in new[] { (ParameterGroup.DeckEq, "Deck _EQ"), (ParameterGroup.DeckLevels, "Deck _levels"), (ParameterGroup.Master, "_Master output") })
        {
            dials[group] = controls[group].Select(s => new Dial(s, knob)).ToArray();
            var submenu = Add(view, title);
            foreach (var rotary in new[] { false, true })
            {
                var item = Add(submenu, rotary ? "_Knobs" : "_Faders",
                    () => Try(() => Apply(Current.Choose(group, rotary)), "Control view saved."));
                item.IsCheckable = true;
                Choices[(group, rotary)] = item;
            }
        }
        if (File.Exists(path))
        {
            try { Current = Presentation.Read(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            { Warning = "Could not read control views. Using defaults."; }
        }
        Refresh();
    }

    private static MenuItem Add(ItemsControl parent, string title, Action? action = null)
    {
        var item = new MenuItem { Header = title };
        parent.Items.Add(item);
        if (action != null) item.Click += (_, _) => action();
        return item;
    }

    private void Try(Action action, string message)
    {
        try { action(); status.Text = message; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { status.Text = "Control view unavailable. Check the preferences file and folder permissions."; }
        Refresh();
    }

    private void Apply(Presentation next)
    {
        next.Write(path);
        Current = next;
    }

    private void Refresh()
    {
        foreach (var band in bands) band.Present(Current.DeckEq);
        foreach (var (group, list) in dials)
        {
            bool rotary = Current.Rotary(group);
            foreach (var dial in list) dial.Present(rotary);
            Choices[(group, true)].IsChecked = rotary;
            Choices[(group, false)].IsChecked = !rotary;
        }
    }
}
