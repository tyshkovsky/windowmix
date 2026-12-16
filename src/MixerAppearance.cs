using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace WindowMix;

internal enum MixerTheme { Classic, StudioRack, PortableTape, ModernMixer }

internal static class MixerAppearance
{
    private static ResourceDictionary? current;
    private static readonly Dictionary<MixerTheme, ResourceDictionary> Palettes = [];

    internal static void Apply(MixerTheme style)
    {
        if (!Palettes.TryGetValue(style, out var palette))
        {
            palette = CreatePalette(style);
            Palettes.Add(style, palette);
        }
        if (ReferenceEquals(current, palette)) return;
        var merged = Application.Current.Resources.MergedDictionaries;
        if (current is not null && merged.IndexOf(current) is var index && index >= 0)
            merged[index] = palette;
        else
            merged.Add(palette);
        current = palette;
    }

    internal static MixerTheme Load(string path)
    {
        try
        {
            if (File.Exists(path) && Enum.TryParse<MixerTheme>(JsonSerializer.Deserialize<string>(File.ReadAllText(path)), out var style)
                && Enum.IsDefined(style))
                return style;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return MixerTheme.Classic;
    }

    internal static void Save(string path, MixerTheme style)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(style.ToString()));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                try { File.Delete(temporary); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private static ResourceDictionary CreatePalette(MixerTheme style)
    {
        var palette = new ResourceDictionary();
        void Set(string key, Brush value) => palette["Wm." + key] = value;
        void Colors(params (string Key, string Color)[] values)
        {
            foreach (var (key, color) in values) Set(key, Solid(color));
        }

        Colors(
            ("Window", "#0C1018"), ("Panel", "#171D29"), ("DeckPanel", "#171D29"), ("Player", "#101620"),
            ("Raised", "#293345"), ("Field", "#0D121C"), ("FieldBorder", "#374156"), ("Border", "#2C374A"),
            ("PanelRim", "#00000000"), ("ButtonEdge", "#00000000"), ("Text", "#E5EAF3"), ("Title", "#E5EAF3"), ("ButtonText", "#F1F4FA"),
            ("Subtle", "#9BA8BF"), ("TileText", "#778899"), ("Accent", "#68DCCD"), ("DeckA", "#68DCCD"), ("DeckB", "#B2A2FF"),
            ("Display", "#171D29"), ("DisplayText", "#B7C5D9"), ("RecordDisplay", "#E00C1018"), ("RecordDisplayText", "#FFFFFF"),
            ("Wave", "#111923"), ("MixerPanel", "#171D29"),
            ("MixerAccent", "#68DCCD"), ("Track", "#4D617A"), ("DeckTrack", "#40516A"), ("Focus", "#68DCCD"), ("Record", "#743747"),
            ("RecordBase", "#0A0C11"), ("RecordGroove", "#2C313C"), ("RecordRim", "#708090"),
            ("CassetteShell", "#424950"), ("CassetteEdge", "#687586"), ("CassetteLens", "#20212A"), ("CassetteLabel", "#E3E4E2"));
        palette["Wm.CassetteVisibility"] = style == MixerTheme.Classic ? Visibility.Collapsed : Visibility.Visible;

        switch (style)
        {
            case MixerTheme.StudioRack:
                Colors(
                    ("Field", "#201C19"), ("FieldBorder", "#776952"), ("Border", "#776B5A"), ("PanelRim", "#766D5F"),
                    ("ButtonEdge", "#94816A"), ("Text", "#F7EBD9"), ("Title", "#FFDFB1"), ("ButtonText", "#FFF0DA"), ("Subtle", "#D5C1A7"),
                    ("TileText", "#DBC4A4"), ("Accent", "#FDC46A"), ("DeckA", "#FFD282"), ("DeckB", "#F8AF75"),
                    ("DisplayText", "#FFD282"), ("Wave", "#191613"), ("MixerAccent", "#FFC85B"), ("Track", "#544533"), ("DeckTrack", "#9C8466"),
                    ("Focus", "#FFC877"), ("Record", "#842D2B"), ("RecordBase", "#1C1611"), ("RecordGroove", "#594434"),
                    ("RecordRim", "#A79071"), ("CassetteEdge", "#BEA780"), ("CassetteLens", "#241B14"), ("CassetteLabel", "#F0D8A5"));
                Set("Window", Brushed("#33322F", "#151412", "#302D2A"));
                Set("Panel", Brushed("#393632", "#25221F", "#2C2825"));
                Set("DeckPanel", Brushed("#403D38", "#282522", "#302C27"));
                Set("Player", Surface("#2C2926", "#151310"));
                Set("Raised", Surface("#585149", "#302922", "#251F1A"));
                Set("MixerPanel", Brushed("#484037", "#29221B", "#302720"));
                Set("Display", Surface("#5C310C", "#321A0C", "#4D290D"));
                Set("CassetteShell", Brushed("#857257", "#44382A", "#766040"));
                break;
            case MixerTheme.PortableTape:
                Colors(
                    ("Field", "#291A31"), ("FieldBorder", "#765485"), ("Border", "#845A96"), ("PanelRim", "#A774B0"),
                    ("ButtonEdge", "#825892"), ("Text", "#F7E9FF"), ("Title", "#E3FB59"), ("ButtonText", "#FFF0FF"), ("Subtle", "#E1C5E7"),
                    ("TileText", "#EACBF3"), ("Accent", "#E3FB59"), ("DeckA", "#E3FB59"), ("DeckB", "#F6A2F0"),
                    ("DisplayText", "#FFD18D"), ("Wave", "#211628"), ("MixerAccent", "#D9F638"), ("Track", "#5A3D62"), ("DeckTrack", "#B28FBD"),
                    ("Focus", "#E3FB59"), ("Record", "#912A51"), ("RecordBase", "#21162B"), ("RecordGroove", "#62426B"),
                    ("RecordRim", "#AE79B5"), ("CassetteEdge", "#B373BB"), ("CassetteLens", "#32213E"), ("CassetteLabel", "#F4D6BF"));
                Set("Window", Surface("#44264F", "#211527", "#422747"));
                Set("Panel", Surface("#5B3868", "#34223F", "#412849"));
                Set("DeckPanel", Surface("#563362", "#392340", "#462B4C"));
                Set("Player", Surface("#392944", "#27192F"));
                Set("Raised", Surface("#754B82", "#43274C", "#37223D"));
                Set("MixerPanel", Surface("#65376E", "#3A2545", "#4F315A"));
                Set("Display", Surface("#623018", "#3A211D", "#593019"));
                Set("CassetteShell", Surface("#BD82B0", "#734474", "#533254", "#92598D"));
                break;
            case MixerTheme.ModernMixer:
                Colors(
                    ("Field", "#0D1719"), ("FieldBorder", "#365056"), ("Border", "#32474B"), ("PanelRim", "#50676C"),
                    ("ButtonEdge", "#38575C"), ("Text", "#E9F5F5"), ("Title", "#78F5E0"), ("ButtonText", "#E2F8F8"), ("Subtle", "#A6C0C2"),
                    ("TileText", "#BCD2D4"), ("Accent", "#4DF5DA"), ("DeckA", "#46ECD8"), ("DeckB", "#65C6EF"),
                    ("DisplayText", "#68F1DE"), ("Wave", "#091315"), ("MixerAccent", "#48E8D6"), ("Track", "#314F51"), ("DeckTrack", "#739FA2"),
                    ("Focus", "#4DF5DA"), ("Record", "#773340"), ("RecordBase", "#0C1518"), ("RecordGroove", "#344B51"),
                    ("RecordRim", "#68858C"), ("CassetteEdge", "#B5C9CB"), ("CassetteLens", "#162225"), ("CassetteLabel", "#E8ECE9"));
                Set("Window", Surface("#152226", "#091214"));
                Set("Panel", Surface("#243236", "#142024"));
                Set("DeckPanel", Surface("#203034", "#142124"));
                Set("Player", Surface("#192729", "#0C1719"));
                Set("Raised", Surface("#304044", "#1A2B30"));
                Set("MixerPanel", Surface("#223639", "#122023"));
                Set("Display", Surface("#14373A", "#102023"));
                Set("CassetteShell", Brushed("#DBE3E4", "#879D9F", "#BDCBCB"));
                break;
        }
        if (style != MixerTheme.Classic)
        {
            palette["Wm.RecordDisplay"] = palette["Wm.Display"];
            palette["Wm.RecordDisplayText"] = palette["Wm.DisplayText"];
        }
        return palette;
    }

    private static SolidColorBrush Solid(string value)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush Surface(params string[] values)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        for (var index = 0; index < values.Length; index++)
            brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(values[index]), index / (values.Length - 1d)));
        brush.Freeze();
        return brush;
    }

    private static DrawingBrush Brushed(params string[] values)
    {
        const int size = 72;
        var drawing = new DrawingGroup();
        using (var context = drawing.Open())
        {
            context.DrawRectangle(Surface(values), null, new Rect(0, 0, size, size));
            for (var row = 0; row < size; row++)
            {
                var opacity = (byte)(3 + row * 37 % 11);
                var tone = row % 3 == 0 ? (byte)0 : (byte)255;
                var grain = new SolidColorBrush(Color.FromArgb(opacity, tone, tone, tone));
                context.DrawRectangle(grain, null, new Rect(0, row, size, .6));
            }
        }
        drawing.Freeze();
        var brush = new DrawingBrush(drawing)
        {
            Viewport = new Rect(0, 0, size, size),
            ViewportUnits = BrushMappingMode.Absolute,
            TileMode = TileMode.Tile,
            Stretch = Stretch.Fill
        };
        brush.Freeze();
        return brush;
    }
}
