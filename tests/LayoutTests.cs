using System.Text.Json;
using WindowMix;
static class LayoutTests
{
    static int checks;
    static void Check(bool success, string description) { checks++; if (!success) throw new Exception("Layout: "+description); }
    public static void Run()
    {
        var fallback = new LayoutRect(23,45,300,180,2);
        LayoutRect Normalize(LayoutRect value, bool snap = false) => LayoutGeometry.Normalize(value,fallback,80,40,snap);
        var fractional = new LayoutRect(12.5,15.75,300.25,180.5,3);
        Check(Normalize(fractional)==fractional,"fractional geometry");
        Check(Normalize(new(-50,9000,1,9000,-4))==new LayoutRect(0,8000,80,4000,0),"bounds");
        Check(Normalize(new(double.NaN,double.PositiveInfinity,double.NegativeInfinity,double.NaN,20000))==(fallback with { Z=10000 }),"nonfinite fallback");
        var invalid = new LayoutRect(double.NaN,double.NaN,double.NaN,double.NaN);
        Check(LayoutGeometry.Normalize(invalid,invalid,80,40,false)==new LayoutRect(0,0,80,40),"invalid fallback");
        Check(Normalize(new(11,13,299,181),true)==new LayoutRect(8,16,296,184),"grid snapping");
        var small = LayoutGeometry.Normalize(new(4,12,25,33),fallback,25,33,true);
        Check(small==new LayoutRect(8,16,25,33),"minimum overrides snapping");
        Check(LayoutGeometry.Normalize(small,fallback,25,33,true)==small,"idempotence");
        Check(JsonSerializer.Deserialize<LayoutRect>(JsonSerializer.Serialize(fractional))==fractional,"JSON round trip");
        var corrupt=JsonSerializer.Deserialize<LayoutRect>("{\"X\":-300,\"Y\":1e100,\"Width\":-20,\"Height\":1e100,\"Z\":999999}")!;
        Check(Normalize(corrupt)==new LayoutRect(0,8000,80,4000,10000),"invalid saved geometry");
        TestLayoutFiles(fractional);
        Console.WriteLine($"PASS: {checks} layout checks (bounds, snapping, fallback and persistence).");
    }

    private static void TestLayoutFiles(LayoutRect geometry)
    {
        var path = Path.GetTempFileName();
        try
        {
            new LayoutFile(1, false, new() { ["crossfader"] = geometry }).Write(path);
            var imported = LayoutFile.Read(path);
            Check(imported.Version == 1 && !imported.Snap && imported.Controls["crossfader"] == geometry,
                "shareable file preserves layout geometry, order and snapping");
            using (var json = JsonDocument.Parse(File.ReadAllText(path)))
                Check(json.RootElement.EnumerateObject().Select(property => property.Name).ToHashSet()
                    .SetEquals(["Version", "Snap", "Controls"]), "export contains layout data only");

            File.WriteAllText(path, """{"Version":1,"Snap":true,"Controls":{"crossfader":{"X":1,"Y":2,"Width":300,"Height":100}}}""");
            Check(LayoutFile.Read(path).Controls["crossfader"] == new LayoutRect(1, 2, 300, 100),
                "accept older layouts without an explicit stacking order");
            Reject<InvalidDataException>("""{"Version":2,"Snap":true,"Controls":{}}""", "reject a newer format version");
            Reject<InvalidDataException>("""{"Version":1,"Snap":true,"Controls":{"crossfader":null}}""", "reject null geometry");
            Reject<JsonException>("""{"Version":1,"Snap":true,"Controls":{"crossfader":{"X":1}}}""", "reject incomplete geometry");
            Reject<JsonException>("{", "reject malformed JSON");
            Reject<InvalidDataException>(new string(' ', LayoutFile.MaximumSize + 1), "reject oversized layout files");
        }
        finally { File.Delete(path); }

        void Reject<T>(string text, string description) where T : Exception
        {
            File.WriteAllText(path, text);
            try { LayoutFile.Read(path); }
            catch (T) { Check(true, description); return; }
            Check(false, description);
        }
    }
}
