using System.Text;
using AtlasImage.Annotations;
using AtlasImage.Core;
using Xunit;

namespace AtlasImage.Annotations.Tests;

/// <summary>
/// Parity with macOS AtlasImage .screenshot.json sidecars (Swift Codable shapes: [x, y], [w, h], [[x, y], [w, h]]).
/// </summary>
public sealed class SidecarFixtureParityTests
{
    // 1×1 PNG, as Swift's Data Codable writes it (base64).
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";
    private const string Red = """{"a":1,"b":0.212,"g":0.263,"r":0.957}""";

    private static byte[] Utf8(string json) => Encoding.UTF8.GetBytes(json.Replace("$PNG", Png).Replace("$RED", Red));

    [Fact]
    public void V1LegacyDocument_WithoutLayers_DecodesIntoOneDefaultLayer()
    {
        const string json = """
        {
          "canvasSize": [200, 100],
          "image": { "png": "$PNG", "scale": 2 },
          "items": [
            { "frame": [[10, 10], [50, 30]], "id": "11111111-1111-1111-1111-111111111111", "intensity": 0.5, "kind": "rect", "style": { "lineWidth": 2, "opacity": 1, "shadow": false, "stroke": $RED } },
            { "end": [120, 60], "frame": [[10, 20], [110, 40]], "id": "22222222-2222-2222-2222-222222222222", "intensity": 0.5, "kind": "arrow", "start": [10, 20], "style": { "lineWidth": 3, "opacity": 1, "shadow": true, "stroke": $RED } },
            { "frame": [[20, 50], [80, 20]], "id": "33333333-3333-3333-3333-333333333333", "intensity": 0.5, "kind": "text", "style": { "lineWidth": 2, "opacity": 1, "shadow": false, "stroke": $RED }, "text": "Hello", "textStyle": { "bold": false, "color": $RED, "fontFamily": "Helvetica", "fontSize": 18, "italic": false } }
          ],
          "nextBullet": 1,
          "schemaVersion": 1
        }
        """;

        var doc = DocumentCodec.Decode(Utf8(json));

        var layer = Assert.Single(doc.Layers);
        Assert.Equal(Layer.DefaultName, layer.Name);
        Assert.Equal(layer.Id, doc.ActiveLayerId);
        Assert.Equal(3, doc.Items.Count);
        Assert.All(doc.Items, i => Assert.Equal(layer.Id, i.LayerId));
        Assert.Equal(
            [AnnotationKind.Rect, AnnotationKind.Arrow, AnnotationKind.Text],
            doc.Items.Select(i => i.Kind).ToArray());
        Assert.Equal("Hello", doc.Items[2].Text);
    }

    [Fact]
    public void V2MultiLayerDocument_WithAllThirteenKinds_RoundTrips()
    {
        const string json = """
        {
          "activeLayerID": "BBBBBBBB-0000-0000-0000-000000000002",
          "canvasSize": [200, 100],
          "image": { "png": "$PNG", "scale": 1 },
          "items": [
            { "frame": [[10, 10], [40, 20]], "id": "00000000-0000-0000-0000-000000000001", "intensity": 0.5, "kind": "rect", "layerID": "AAAAAAAA-0000-0000-0000-000000000001", "style": { "lineWidth": 2, "opacity": 1, "shadow": false, "stroke": $RED } },
            { "frame": [[10, 10], [40, 20]], "id": "00000000-0000-0000-0000-000000000002", "intensity": 0.5, "kind": "ellipse", "layerID": "BBBBBBBB-0000-0000-0000-000000000002", "style": { "fill": $RED, "lineWidth": 2, "opacity": 1, "outline": false, "shadow": false, "stroke": $RED } },
            { "end": [50, 40], "frame": [[10, 10], [40, 30]], "id": "00000000-0000-0000-0000-000000000003", "intensity": 0.5, "kind": "line", "layerID": "AAAAAAAA-0000-0000-0000-000000000001", "start": [10, 10], "style": { "lineWidth": 2, "opacity": 1, "shadow": false, "stroke": $RED } },
            { "end": [90, 60], "frame": [[20, 20], [70, 40]], "id": "00000000-0000-0000-0000-000000000004", "intensity": 0.5, "kind": "arrow", "layerID": "BBBBBBBB-0000-0000-0000-000000000002", "start": [20, 20], "style": { "lineWidth": 3, "opacity": 1, "shadow": true, "stroke": $RED } },
            { "frame": [[30, 30], [60, 20]], "id": "00000000-0000-0000-0000-000000000005", "intensity": 0.5, "kind": "text", "layerID": "AAAAAAAA-0000-0000-0000-000000000001", "style": { "lineWidth": 2, "opacity": 1, "shadow": false, "stroke": $RED }, "text": "Note", "textStyle": { "bold": true, "color": $RED, "fontFamily": "Helvetica", "fontSize": 16, "italic": false } },
            { "frame": [[40, 40], [24, 24]], "id": "00000000-0000-0000-0000-000000000006", "intensity": 0.5, "kind": "bullet", "layerID": "BBBBBBBB-0000-0000-0000-000000000002", "number": 1, "style": { "lineWidth": 2, "opacity": 1, "shadow": false, "stroke": $RED } },
            { "frame": [[5, 5], [80, 12]], "id": "00000000-0000-0000-0000-000000000007", "intensity": 0.5, "kind": "highlight", "layerID": "AAAAAAAA-0000-0000-0000-000000000001", "style": { "lineWidth": 2, "opacity": 0.4, "shadow": false, "stroke": $RED } },
            { "frame": [[100, 10], [40, 40]], "id": "00000000-0000-0000-0000-000000000008", "intensity": 0.7, "kind": "blur", "layerID": "BBBBBBBB-0000-0000-0000-000000000002", "style": { "lineWidth": 2, "opacity": 1, "shadow": false, "stroke": $RED } },
            { "frame": [[150, 10], [40, 40]], "id": "00000000-0000-0000-0000-000000000009", "intensity": 0.3, "kind": "pixelate", "layerID": "AAAAAAAA-0000-0000-0000-000000000001", "style": { "lineWidth": 2, "opacity": 1, "shadow": false, "stroke": $RED } },
            { "brush": "airbrush", "frame": [[0, 0], [1, 1]], "id": "00000000-0000-0000-0000-00000000000A", "intensity": 0.5, "kind": "stroke", "layerID": "BBBBBBBB-0000-0000-0000-000000000002", "points": [[10, 80], [30, 85], [60, 90]], "seed": 424242, "style": { "lineWidth": 8, "opacity": 1, "shadow": false, "stroke": $RED } },
            { "frame": [[0, 0], [1, 1]], "id": "00000000-0000-0000-0000-00000000000B", "intensity": 0.5, "kind": "shape", "layerID": "AAAAAAAA-0000-0000-0000-000000000001", "points": [[120, 60], [160, 70], [150, 95], [115, 90]], "shape": "polygon", "style": { "lineWidth": 2, "opacity": 1, "shadow": false, "stroke": $RED } },
            { "frame": [[60, 60], [20, 20]], "id": "00000000-0000-0000-0000-00000000000C", "intensity": 0.5, "kind": "fill", "layerID": "BBBBBBBB-0000-0000-0000-000000000002", "mask": { "png": "$PNG", "scale": 1 }, "style": { "fill": $RED, "lineWidth": 0, "opacity": 1, "shadow": false, "stroke": $RED } },
            { "frame": [[170, 70], [20, 20]], "id": "00000000-0000-0000-0000-00000000000D", "intensity": 0.5, "kind": "image", "layerID": "AAAAAAAA-0000-0000-0000-000000000001", "mask": { "png": "$PNG", "scale": 1 }, "style": { "lineWidth": 0, "opacity": 1, "shadow": false, "stroke": $RED } }
          ],
          "layers": [
            { "id": "AAAAAAAA-0000-0000-0000-000000000001", "isLocked": false, "isVisible": true, "name": "Layer 1", "opacity": 1 },
            { "id": "BBBBBBBB-0000-0000-0000-000000000002", "isLocked": true, "isVisible": true, "name": "Callouts", "opacity": 0.8 }
          ],
          "nextBullet": 2,
          "schemaVersion": 2
        }
        """;

        var first = DocumentCodec.Decode(Utf8(json));
        var second = DocumentCodec.Decode(DocumentCodec.Encode(first));

        Assert.Equal(13, first.Items.Count);
        Assert.Equal(Enum.GetValues<AnnotationKind>().OrderBy(k => k), first.Items.Select(i => i.Kind).OrderBy(k => k));

        Assert.Equal(first.Items.Count, second.Items.Count);
        Assert.Equal(first.Layers.Select(l => (l.Id, l.Name, l.IsLocked, l.Opacity)), second.Layers.Select(l => (l.Id, l.Name, l.IsLocked, l.Opacity)));
        Assert.Equal(first.ActiveLayerId, second.ActiveLayerId);
        Assert.Equal(2, second.NextBullet);

        var firstById = first.Items.ToDictionary(i => i.Id);
        foreach (var item in second.Items)
        {
            var orig = firstById[item.Id];
            Assert.Equal(orig.Kind, item.Kind);
            Assert.Equal(orig.LayerId, item.LayerId);
            Assert.Equal(first.LayerIdOf(orig), second.LayerIdOf(item));
        }

        var stroke = second.Items.Single(i => i.Kind == AnnotationKind.Stroke);
        Assert.Equal(BrushKind.Airbrush, stroke.Brush);
        Assert.Equal(424242UL, stroke.Seed);
        var polygon = second.Items.Single(i => i.Kind == AnnotationKind.Shape);
        Assert.Equal(ShapeKind.Polygon, polygon.Shape);
        Assert.Equal(4, polygon.Points!.Count);
    }

    [Fact]
    public void UnknownKind_IsDropped_SiblingsSurvive()
    {
        const string json = """
        {
          "canvasSize": [200, 100],
          "image": { "png": "$PNG", "scale": 1 },
          "items": [
            { "frame": [[10, 10], [40, 20]], "id": "00000000-0000-0000-0000-000000000001", "intensity": 0.5, "kind": "rect", "style": { "lineWidth": 2, "opacity": 1, "shadow": false, "stroke": $RED } },
            { "frame": [[20, 20], [40, 20]], "id": "00000000-0000-0000-0000-000000000002", "intensity": 0.5, "kind": "hologram", "style": { "lineWidth": 2, "opacity": 1, "shadow": false, "stroke": $RED } },
            { "frame": [[30, 30], [40, 20]], "id": "00000000-0000-0000-0000-000000000003", "intensity": 0.5, "kind": "ellipse", "style": { "lineWidth": 2, "opacity": 1, "shadow": false, "stroke": $RED } }
          ],
          "nextBullet": 1,
          "schemaVersion": 2
        }
        """;

        var doc = DocumentCodec.Decode(Utf8(json));

        Assert.Equal(2, doc.Items.Count);
        Assert.Equal(
            [Guid.Parse("00000000-0000-0000-0000-000000000001"), Guid.Parse("00000000-0000-0000-0000-000000000003")],
            doc.Items.Select(i => i.Id).ToArray());
        Assert.Equal([AnnotationKind.Rect, AnnotationKind.Ellipse], doc.Items.Select(i => i.Kind).ToArray());
    }

    [Fact]
    public void FutureSchemaVersion_ThrowsUnsupportedSchema()
    {
        const string json = """
        {
          "canvasSize": [200, 100],
          "image": { "png": "$PNG", "scale": 1 },
          "items": [],
          "nextBullet": 1,
          "schemaVersion": 99
        }
        """;

        var ex = Assert.Throws<UnsupportedSchemaException>(() => DocumentCodec.Decode(Utf8(json)));
        Assert.Equal(99, ex.SchemaVersion);
    }
}
