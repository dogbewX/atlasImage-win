using System.Text;
using AtlasImage.Annotations;
using Xunit;

namespace AtlasImage.Annotations.Tests;

/// <summary>
/// Spec 06 parity: literal Swift-Codable-style .screenshot.json fixtures as written by macOS AtlasImage 1.0.12.
/// </summary>
public sealed class SidecarFixtureParityTests
{
    // 1x1 opaque PNG.
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8/5+hHgAHggJ/PchI7wAAAABJRU5ErkJggg==";

    private const string LayerA = "6F1A2B3C-0000-4000-8000-00000000000A";
    private const string LayerB = "6F1A2B3C-0000-4000-8000-00000000000B";

    private const string StyleJson = """{"lineWidth":3,"opacity":1,"shadow":false,"stroke":{"a":1,"b":0.2,"g":0.2,"r":0.9}}""";

    private static Document DecodeJson(string json) => DocumentCodec.Decode(Encoding.UTF8.GetBytes(json));

    private static string Item(string id, string kind, string extra = "", string? layer = null) =>
        "{" +
        $"\"frame\":[[10,20],[40,30]],\"id\":\"{id}\",\"intensity\":0.5,\"kind\":\"{kind}\"," +
        (layer is null ? "" : $"\"layerID\":\"{layer}\",") +
        extra +
        $"\"style\":{StyleJson}" +
        "}";

    private static string Id(int n) => $"A0000000-0000-4000-8000-{n:D12}";

    [Fact]
    public void V1LegacyDocumentWithoutLayers_DecodesIntoSingleDefaultLayerHoldingAllItems()
    {
        var json = "{" +
            $"\"canvasSize\":[200,100],\"image\":{{\"png\":\"{Png}\",\"scale\":2}}," +
            "\"items\":[" +
            Item(Id(1), "rect") + "," +
            Item(Id(2), "arrow", "\"start\":[10,20],\"end\":[50,50],") + "," +
            Item(Id(3), "text", "\"text\":\"Hello\",\"textStyle\":{\"bold\":false,\"color\":{\"a\":1,\"b\":0,\"g\":0,\"r\":0},\"fontFamily\":\"Helvetica\",\"fontSize\":16,\"italic\":false},") +
            "],\"nextBullet\":1,\"schemaVersion\":1}";

        var doc = DecodeJson(json);

        Assert.Single(doc.Layers);
        Assert.Equal(3, doc.Items.Count);
        var layerId = doc.Layers[0].Id;
        Assert.All(doc.Items, i => Assert.Equal(layerId, doc.LayerIdOf(i)));
        Assert.Equal(3, doc.ItemsInLayer(layerId).Count);
        Assert.Equal([AnnotationKind.Rect, AnnotationKind.Arrow, AnnotationKind.Text], doc.Items.Select(i => i.Kind));
    }

    private static string AllKindsV2Json()
    {
        var extras = new Dictionary<string, string>
        {
            ["rect"] = "",
            ["ellipse"] = "",
            ["line"] = "\"start\":[10,20],\"end\":[60,70],",
            ["arrow"] = "\"start\":[5,5],\"end\":[90,40],",
            ["text"] = "\"text\":\"Note\",\"textStyle\":{\"bold\":true,\"color\":{\"a\":1,\"b\":0,\"g\":0,\"r\":0},\"fontFamily\":\"Helvetica\",\"fontSize\":18,\"italic\":false},",
            ["bullet"] = "\"number\":1,",
            ["highlight"] = "",
            ["blur"] = "",
            ["pixelate"] = "",
            ["stroke"] = "\"brush\":\"airbrush\",\"points\":[[10,10],[20,15],[30,25]],\"seed\":42,",
            ["shape"] = "\"points\":[[10,10],[60,10],[35,50]],\"shape\":\"polygon\",",
            ["fill"] = $"\"mask\":{{\"png\":\"{Png}\",\"scale\":1}},",
            ["image"] = $"\"mask\":{{\"png\":\"{Png}\",\"scale\":1}},",
        };

        var kinds = extras.Keys.ToList();
        var items = new List<string>();
        for (int i = 0; i < kinds.Count; i++)
        {
            // First 6 kinds on layer A, the rest on layer B (grouped so Normalized keeps the order).
            var layer = i < 6 ? LayerA : LayerB;
            items.Add(Item(Id(100 + i), kinds[i], extras[kinds[i]], layer));
        }

        return "{" +
            $"\"activeLayerID\":\"{LayerB}\",\"canvasSize\":[200,100],\"image\":{{\"png\":\"{Png}\",\"scale\":1}}," +
            "\"items\":[" + string.Join(",", items) + "]," +
            "\"layers\":[" +
            $"{{\"id\":\"{LayerA}\",\"isLocked\":false,\"isVisible\":true,\"name\":\"Layer 1\",\"opacity\":1}}," +
            $"{{\"id\":\"{LayerB}\",\"isLocked\":true,\"isVisible\":false,\"name\":\"Callouts\",\"opacity\":0.5}}" +
            "],\"nextBullet\":2,\"schemaVersion\":2}";
    }

    [Fact]
    public void V2MultiLayerDocument_WithAllThirteenKinds_RoundTripsKindsLayersAndCount()
    {
        var first = DecodeJson(AllKindsV2Json());

        Assert.Equal(13, Enum.GetValues<AnnotationKind>().Length);
        Assert.Equal(13, first.Items.Count);
        Assert.Equal(Enum.GetValues<AnnotationKind>().OrderBy(k => k), first.Items.Select(i => i.Kind).OrderBy(k => k));
        Assert.Equal(2, first.Layers.Count);

        var second = DocumentCodec.Decode(DocumentCodec.Encode(first));

        Assert.Equal(first.Items.Count, second.Items.Count);
        Assert.Equal(first.Layers.Select(l => (l.Id, l.Name, l.IsVisible, l.IsLocked, l.Opacity)),
                     second.Layers.Select(l => (l.Id, l.Name, l.IsVisible, l.IsLocked, l.Opacity)));
        Assert.Equal(Guid.Parse(LayerB), second.ActiveLayerId);

        var firstMap = first.Items.ToDictionary(i => i.Id, i => (i.Kind, Layer: first.LayerIdOf(i)));
        var secondMap = second.Items.ToDictionary(i => i.Id, i => (i.Kind, Layer: second.LayerIdOf(i)));
        Assert.Equal(firstMap.OrderBy(k => k.Key), secondMap.OrderBy(k => k.Key));

        for (int i = 0; i < 13; i++)
        {
            var expectedLayer = Guid.Parse(i < 6 ? LayerA : LayerB);
            Assert.Equal(expectedLayer, secondMap[Guid.Parse(Id(100 + i))].Layer);
        }
        Assert.Equal(6, second.ItemsInLayer(Guid.Parse(LayerA)).Count);
        Assert.Equal(7, second.ItemsInLayer(Guid.Parse(LayerB)).Count);
    }

    [Fact]
    public void UnknownItemKind_IsDroppedWhileSiblingsSurvive()
    {
        var json = "{" +
            $"\"activeLayerID\":\"{LayerA}\",\"canvasSize\":[200,100],\"image\":{{\"png\":\"{Png}\",\"scale\":1}}," +
            "\"items\":[" +
            Item(Id(1), "rect", "", LayerA) + "," +
            Item(Id(2), "hologram", "", LayerA) + "," +
            Item(Id(3), "ellipse", "", LayerA) +
            "]," +
            $"\"layers\":[{{\"id\":\"{LayerA}\",\"isLocked\":false,\"isVisible\":true,\"name\":\"Layer 1\",\"opacity\":1}}]," +
            "\"nextBullet\":1,\"schemaVersion\":2}";

        var doc = DecodeJson(json);

        Assert.Equal(2, doc.Items.Count);
        Assert.Equal([Guid.Parse(Id(1)), Guid.Parse(Id(3))], doc.Items.Select(i => i.Id));
        Assert.Equal([AnnotationKind.Rect, AnnotationKind.Ellipse], doc.Items.Select(i => i.Kind));
    }

    [Fact]
    public void SchemaVersion99_ThrowsUnsupportedSchemaExceptionCarryingVersion()
    {
        var json = "{" +
            $"\"canvasSize\":[200,100],\"image\":{{\"png\":\"{Png}\",\"scale\":1}}," +
            "\"items\":[],\"layers\":[],\"nextBullet\":1,\"schemaVersion\":99}";

        var ex = Assert.Throws<UnsupportedSchemaException>(() => DecodeJson(json));
        Assert.Equal(99, ex.SchemaVersion);
    }
}
