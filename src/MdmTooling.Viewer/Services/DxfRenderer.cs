using System.IO;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using HelixToolkit.Wpf;
using netDxf;
using netDxf.Entities;

namespace MdmTooling.Viewer.Services;

/// Geparste DXF-Daten — Layer-Liste + alle Linien-Buckets + Texte.
public sealed class DxfData
{
    public IReadOnlyList<string> Layers { get; init; } = Array.Empty<string>();
    public IReadOnlyList<DxfLineGroup> LineGroups { get; init; } = Array.Empty<DxfLineGroup>();
    public IReadOnlyList<DxfTextItem> Texts { get; init; } = Array.Empty<DxfTextItem>();
}

public sealed record DxfLineGroup(string Layer, Color Color, Point3DCollection Points);
public sealed record DxfTextItem(string Layer, string Text, double X, double Y, double Height, Color Color);

/// DXF → ein ModelVisual3D mit LinesVisual3D + BillboardTextVisual3D als Children.
/// Aufgespalten in Parse (einmalig, teuer) + BuildVisual (schnell, mit Layer-Filter).
public static class DxfRenderer
{
    private const int ArcSegments = 48;
    private const double LineThickness = 1.4;

    public static DxfData Parse(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return new DxfData();

        DxfDocument? doc = null;
        try { doc = DxfDocument.Load(path); }
        catch { return new DxfData(); }
        if (doc is null) return new DxfData();

        // Buckets pro (Layer, Color).
        var buckets = new Dictionary<(string Layer, Color Color), Point3DCollection>();
        var texts = new List<DxfTextItem>();
        var layerSet = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in doc.Entities.Lines)
        {
            var pts = GetBucket(buckets, layerSet, LayerOf(line), ResolveColor(line));
            pts.Add(new Point3D(line.StartPoint.X, line.StartPoint.Y, 0));
            pts.Add(new Point3D(line.EndPoint.X,   line.EndPoint.Y,   0));
        }
        foreach (var c in doc.Entities.Circles)
            AddArc(GetBucket(buckets, layerSet, LayerOf(c), ResolveColor(c)),
                   c.Center.X, c.Center.Y, c.Radius, 0, 360);
        foreach (var a in doc.Entities.Arcs)
            AddArc(GetBucket(buckets, layerSet, LayerOf(a), ResolveColor(a)),
                   a.Center.X, a.Center.Y, a.Radius, a.StartAngle, a.EndAngle);
        foreach (var pl in doc.Entities.Polylines2D)
        {
            var pts = GetBucket(buckets, layerSet, LayerOf(pl), ResolveColor(pl));
            var v = pl.Vertexes;
            for (int i = 0; i < v.Count - 1; i++)
            {
                pts.Add(new Point3D(v[i].Position.X,     v[i].Position.Y,     0));
                pts.Add(new Point3D(v[i + 1].Position.X, v[i + 1].Position.Y, 0));
            }
            if (pl.IsClosed && v.Count > 1)
            {
                pts.Add(new Point3D(v[^1].Position.X, v[^1].Position.Y, 0));
                pts.Add(new Point3D(v[0].Position.X,  v[0].Position.Y,  0));
            }
        }
        foreach (var sp in doc.Entities.Splines)
        {
            try
            {
                var pts = GetBucket(buckets, layerSet, LayerOf(sp), ResolveColor(sp));
                var sampled = sp.PolygonalVertexes(ArcSegments);
                for (int i = 0; i < sampled.Count - 1; i++)
                {
                    pts.Add(new Point3D(sampled[i].X,     sampled[i].Y,     0));
                    pts.Add(new Point3D(sampled[i + 1].X, sampled[i + 1].Y, 0));
                }
            }
            catch { }
        }

        foreach (var t in doc.Entities.Texts)
        {
            var lyr = LayerOf(t);
            layerSet.Add(lyr);
            if (!string.IsNullOrWhiteSpace(t.Value))
                texts.Add(new DxfTextItem(lyr, t.Value, t.Position.X, t.Position.Y, t.Height, ResolveColor(t)));
        }
        foreach (var mt in doc.Entities.MTexts)
        {
            var lyr = LayerOf(mt);
            layerSet.Add(lyr);
            var plain = mt.PlainText();
            if (!string.IsNullOrWhiteSpace(plain))
                texts.Add(new DxfTextItem(lyr, plain, mt.Position.X, mt.Position.Y, mt.Height, ResolveColor(mt)));
        }

        var groups = buckets
            .Where(kv => kv.Value.Count > 0)
            .Select(kv => new DxfLineGroup(kv.Key.Layer, kv.Key.Color, kv.Value))
            .ToList();

        return new DxfData
        {
            Layers = layerSet.ToList(),
            LineGroups = groups,
            Texts = texts,
        };
    }

    /// Baut Visual3D aus geparsten Daten — gefiltert auf sichtbare Layer.
    /// `visibleLayers == null` → alle Layer sichtbar.
    /// `zOffset` schiebt die gesamte Zeichnung entlang der Z-Achse — fuer die
    /// U-Ansicht (Kamera schaut +Z) bewirkt ein NEGATIVER Offset, dass die
    /// DXF-Linien VOR dem Mesh liegen und nicht von dessen Oberflaeche
    /// verdeckt werden.
    public static Visual3D? BuildVisual(DxfData data, IReadOnlySet<string>? visibleLayers = null, double zOffset = 0)
    {
        if (data.LineGroups.Count == 0 && data.Texts.Count == 0) return null;

        var root = new ModelVisual3D();

        foreach (var g in data.LineGroups)
        {
            if (visibleLayers != null && !visibleLayers.Contains(g.Layer)) continue;
            if (g.Points.Count == 0) continue;

            Point3DCollection pts;
            if (zOffset == 0)
            {
                pts = g.Points;
            }
            else
            {
                pts = new Point3DCollection(g.Points.Count);
                foreach (var p in g.Points) pts.Add(new Point3D(p.X, p.Y, p.Z + zOffset));
            }

            root.Children.Add(new LinesVisual3D
            {
                Color = g.Color,
                Thickness = LineThickness,
                Points = pts,
            });
        }

        foreach (var t in data.Texts)
        {
            if (visibleLayers != null && !visibleLayers.Contains(t.Layer)) continue;
            root.Children.Add(new BillboardTextVisual3D
            {
                Text = t.Text,
                Position = new Point3D(t.X, t.Y, zOffset),
                FontSize = Math.Max(9, t.Height * 2.0),
                Foreground = new SolidColorBrush(t.Color),
            });
        }

        return root.Children.Count == 0 ? null : root;
    }

    private static Point3DCollection GetBucket(
        Dictionary<(string, Color), Point3DCollection> buckets, SortedSet<string> layerSet, string layer, Color c)
    {
        layerSet.Add(layer);
        var key = (layer, c);
        if (!buckets.TryGetValue(key, out var pts))
        {
            pts = new Point3DCollection();
            buckets[key] = pts;
        }
        return pts;
    }

    private static string LayerOf(EntityObject e) => e.Layer?.Name ?? "0";

    private static Color ResolveColor(EntityObject entity)
    {
        AciColor aci;
        if (entity.Color is null || entity.Color.IsByLayer)
            aci = entity.Layer?.Color ?? AciColor.Default;
        else
            aci = entity.Color;
        var c = Color.FromRgb(aci.R, aci.G, aci.B);
        if (c.R >= 240 && c.G >= 240 && c.B >= 240) c = Colors.Black;
        return c;
    }

    private static void AddArc(Point3DCollection pts, double cx, double cy, double r,
                                double startDeg, double endDeg)
    {
        double sweep = endDeg - startDeg;
        if (sweep <= 0) sweep += 360;
        int seg = Math.Max(8, (int)(ArcSegments * sweep / 360.0));
        double prevX = cx + r * Math.Cos(startDeg * Math.PI / 180);
        double prevY = cy + r * Math.Sin(startDeg * Math.PI / 180);
        for (int i = 1; i <= seg; i++)
        {
            double a = (startDeg + sweep * i / seg) * Math.PI / 180;
            double x = cx + r * Math.Cos(a);
            double y = cy + r * Math.Sin(a);
            pts.Add(new Point3D(prevX, prevY, 0));
            pts.Add(new Point3D(x,     y,     0));
            prevX = x;
            prevY = y;
        }
    }
}
