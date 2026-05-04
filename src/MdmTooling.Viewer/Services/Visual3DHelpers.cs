using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using HelixToolkit.Wpf;
using MdmTooling.Core.Models;

namespace MdmTooling.Viewer.Services;

/// Shared 3D + Bemaßungs-Building-Blocks für AssemblyDetail- und ComponentDetail-VM.
/// Hat keine Logik außer Visual-Konstruktion — keine Mapping-Lookups, keine Stacker-Calls.
public static class Visual3DHelpers
{
    /// Markiert eine <see cref="LinesVisual3D"/> als "Mesh-Randkurve" (Feature-Edge),
    /// im Gegensatz zu Achsen-/Bemassungs-Linien. Das Randkurven-Toggle im
    /// Kontext-Menue blendet nur Visuals mit dieser Markierung aus.
    public static readonly DependencyProperty IsMeshEdgeProperty =
        DependencyProperty.RegisterAttached(
            "IsMeshEdge",
            typeof(bool),
            typeof(Visual3DHelpers),
            new PropertyMetadata(false));

    public static bool GetIsMeshEdge(DependencyObject d) =>
        (bool)d.GetValue(IsMeshEdgeProperty);

    public static void SetIsMeshEdge(DependencyObject d, bool value) =>
        d.SetValue(IsMeshEdgeProperty, value);

    /// Markiert den von <see cref="BuildBodiesVisual"/> zurueckgegebenen Subtree
    /// als "Body" — die Schnitt-Logik betritt nur diese Subtrees, sodass
    /// Bemassungs-Linien, Achsen, Lichter und Bemassungs-Text vom Schnitt
    /// unberuehrt bleiben.
    public static readonly DependencyProperty IsBodyRootProperty =
        DependencyProperty.RegisterAttached(
            "IsBodyRoot",
            typeof(bool),
            typeof(Visual3DHelpers),
            new PropertyMetadata(false));

    public static bool GetIsBodyRoot(DependencyObject d) =>
        (bool)d.GetValue(IsBodyRootProperty);

    public static void SetIsBodyRoot(DependencyObject d, bool value) =>
        d.SetValue(IsBodyRootProperty, value);

    /// Baut eine WPF-MeshGeometry3D fuer einen achsen-ausgerichteten Quader (12 Triangles).
    /// Ersetzt den frueheren <c>MeshBuilder.AddBox</c>-Aufruf — vermeidet die
    /// Abhaengigkeit zum HelixToolkit-Geometry-Subpackage und damit die
    /// Vector3/Point3D-Namespace-Ambiguitaet.
    public static MeshGeometry3D BuildBoxMesh(Point3D center, double sx, double sy, double sz)
    {
        var hx = sx / 2.0;
        var hy = sy / 2.0;
        var hz = sz / 2.0;

        var positions = new Point3DCollection
        {
            new(center.X - hx, center.Y - hy, center.Z - hz),
            new(center.X + hx, center.Y - hy, center.Z - hz),
            new(center.X + hx, center.Y + hy, center.Z - hz),
            new(center.X - hx, center.Y + hy, center.Z - hz),
            new(center.X - hx, center.Y - hy, center.Z + hz),
            new(center.X + hx, center.Y - hy, center.Z + hz),
            new(center.X + hx, center.Y + hy, center.Z + hz),
            new(center.X - hx, center.Y + hy, center.Z + hz),
        };

        var indices = new System.Windows.Media.Int32Collection(new[]
        {
            0, 2, 1,  0, 3, 2,   // -Z
            4, 5, 6,  4, 6, 7,   // +Z
            0, 1, 5,  0, 5, 4,   // -Y
            2, 3, 7,  2, 7, 6,   // +Y
            0, 4, 7,  0, 7, 3,   // -X
            1, 2, 6,  1, 6, 5,   // +X
        });

        var mesh = new MeshGeometry3D
        {
            Positions = positions,
            TriangleIndices = indices,
        };
        mesh.Freeze();
        return mesh;
    }

    public static MeshGeometry3D BuildMeshGeometry(MeshData mesh)
    {
        var positions = new Point3DCollection(mesh.VertexCount);
        var normals = new Vector3DCollection(mesh.VertexCount);
        for (int i = 0; i < mesh.VertexCount; i++)
        {
            positions.Add(new Point3D(mesh.Positions[i * 3], mesh.Positions[i * 3 + 1], mesh.Positions[i * 3 + 2]));
            normals.Add(new Vector3D(mesh.Normals[i * 3], mesh.Normals[i * 3 + 1], mesh.Normals[i * 3 + 2]));
        }
        var indices = new System.Windows.Media.Int32Collection(mesh.Triangles.Length);
        foreach (var t in mesh.Triangles) indices.Add(t);

        var geom = new MeshGeometry3D
        {
            Positions = positions,
            Normals = normals,
            TriangleIndices = indices,
        };
        geom.Freeze();
        return geom;
    }

    public static Color ColorForId(string id)
    {
        unchecked
        {
            int h = id.GetHashCode();
            return Color.FromRgb(
                (byte)(60 + (h        & 0x7F)),
                (byte)(60 + ((h >> 7)  & 0x7F)),
                (byte)(60 + ((h >> 14) & 0x7F)));
        }
    }

    public static Color ToWpfColor(this Rgb c) => Color.FromRgb(c.R, c.G, c.B);

    /// Feature-Kanten-Schwellwert: Kante als "scharf" markieren wenn der Winkel
    /// zwischen den Face-Normalen der zwei angrenzenden Triangles diesen
    /// Wert (in Grad) überschreitet. 20° fängt klar erkennbare CAD-Kanten ein
    /// ohne Tessellations-Artefakte zu zeichnen.
    private const double FeatureEdgeAngleDeg = 20.0;

    /// Edge-Basisfarbe — Anthrazit statt Reinschwarz. Reduziert harte Kontrast-
    /// Kanten an gekruemmten Flaechen ohne den CAD-Look zu verlieren. Das
    /// transparente Pendant fuer den Transparenz-Modus liegt in
    /// <see cref="SceneVisualState"/>.
    public static readonly Color EdgeBaseColor = Color.FromRgb(0x20, 0x20, 0x20);

    /// Baut einen ModelVisual3D-Subtree aus den parsed Bodies eines MdmPrt-Dokuments,
    /// jeder Body als eigenes GeometryModel3D mit seiner Diffuse-Farbe + Specular-Highlights,
    /// PLUS pro Body eine schwarze Outline-Hülle (Inverted-Hull-Technik).
    /// Wenn keine Bodies vorhanden sind, fällt es auf das kombinierte Mesh + fallbackColor zurück.
    public static Visual3D BuildBodiesVisual(MdmPrtDocument doc, Color fallbackColor)
    {
        var root = new ModelVisual3D();
        SetIsBodyRoot(root, true);
        if (doc.Bodies != null && doc.Bodies.Count > 0)
        {
            foreach (var body in doc.Bodies)
            {
                if (body.Mesh is null || body.Mesh.Positions.Length == 0) continue;
                AddBodyWithOutline(root, body.Mesh,
                    body.DiffuseColor.ToWpfColor(),
                    body.SpecularColor.ToWpfColor(),
                    body.Shininess);
            }
            if (root.Children.Count > 0) return root;
        }

        // Fallback: kombiniertes Mesh mit Hash-Farbe
        if (doc.Mesh is { Decoded: true } combined && combined.Positions.Length > 0)
        {
            AddBodyWithOutline(root, combined, fallbackColor, Colors.Gray, shininess: 0);
        }
        return root;
    }

    private static void AddBodyWithOutline(ModelVisual3D root, MeshData mesh, Color diffuse, Color specular, double shininess)
    {
        var diffuseBrush = new SolidColorBrush(diffuse);
        var matGroup = new MaterialGroup();
        matGroup.Children.Add(new DiffuseMaterial(diffuseBrush));

        // Specular: dezent, hoeherer Power = kleinerer Highlight-Punkt statt
        // flaechiger Aufhellung. Mit STP-Shininess linear hochskaliert, ohne
        // Default-Power 100. Floor 80 verhindert mattes Plastik.
        var specPower = shininess > 0
            ? Math.Clamp(shininess * 10, 80, 200)
            : 100.0;
        var specBrush = shininess > 0
            ? new SolidColorBrush(specular)
            : new SolidColorBrush(Color.FromRgb(180, 180, 180));
        matGroup.Children.Add(new SpecularMaterial(specBrush, specPower));

        // Original-Mesh
        root.Children.Add(new ModelVisual3D
        {
            Content = new GeometryModel3D
            {
                Geometry = BuildMeshGeometry(mesh),
                Material = matGroup,
                BackMaterial = new DiffuseMaterial(diffuseBrush),
            }
        });

        // Feature-Kanten als echte 3D-Linien: Kanten zwischen zwei Dreiecken mit
        // scharfem Winkel (CAD-Kanten / Kreise) plus Boundary-Kanten. Liefert eine
        // STEP-ähnliche Konturanzeige ohne Inverted-Hull-Artefakte.
        var (edgePts, modelExtent) = ExtractFeatureEdges(mesh, FeatureEdgeAngleDeg);
        if (edgePts.Count > 0)
        {
            // Linien-Dicke proportional zur Modell-Diagonalen — kleine Bauteile
            // bekommen feine Linien, grosse Assemblies kraeftigere. Clamp 1.0..2.5
            // damit weder Schraube noch Halterung extrem ausreisst.
            double thickness = Math.Clamp(Math.Sqrt(modelExtent) * 0.15, 1.0, 2.5);
            var edges = new LinesVisual3D
            {
                Color = EdgeBaseColor,
                Thickness = thickness,
                Points = edgePts,
            };
            SetIsMeshEdge(edges, true);
            root.Children.Add(edges);
        }
    }

    /// Sammelt Feature-Kanten aus einer Triangle-Soup:
    ///   - Crease-Kanten: zwei angrenzende Dreiecke mit Face-Normal-Winkel > Schwelle
    ///   - Boundary-Kanten: Kanten die nur einem Dreieck angehören
    /// Vertex-Positions werden auf eine feine Skala (1 µm) gerundet, damit die
    /// Triangle-Soup deduplikiert werden kann (positionsbasierte Kanten-Suche).
    /// Endpunkte werden minimal entlang der gemittelten Vertex-Normale nach außen
    /// versetzt — verhindert Z-Fighting zwischen Linie und Mesh-Oberfläche.
    private static (Point3DCollection Points, double ModelExtent) ExtractFeatureEdges(MeshData mesh, double angleDeg)
    {
        var result = new Point3DCollection();
        if (mesh.Positions.Length < 9 || mesh.Triangles.Length < 3) return (result, 0);

        int triCount = mesh.Triangles.Length / 3;
        // Position-basierte Vertex-Deduplizierung (1 µm Raster).
        var posIndex = new Dictionary<(int, int, int), int>(mesh.VertexCount);
        var canonicalPositions = new List<Point3D>(mesh.VertexCount);
        var localIds = new int[mesh.VertexCount];
        for (int i = 0; i < mesh.VertexCount; i++)
        {
            float x = mesh.Positions[i * 3], y = mesh.Positions[i * 3 + 1], z = mesh.Positions[i * 3 + 2];
            var key = ((int)Math.Round(x * 1e6f), (int)Math.Round(y * 1e6f), (int)Math.Round(z * 1e6f));
            if (!posIndex.TryGetValue(key, out var id))
            {
                id = canonicalPositions.Count;
                posIndex[key] = id;
                canonicalPositions.Add(new Point3D(x, y, z));
            }
            localIds[i] = id;
        }

        // Pro kanonischer Position: Mittelwert aller anliegenden Vertex-Normalen.
        // Wird gleich zum Versatz der Outline-Linien-Endpunkte verwendet (gegen Z-Fighting).
        var canonicalNormals = new Vector3D[canonicalPositions.Count];
        for (int i = 0; i < mesh.VertexCount; i++)
        {
            int id = localIds[i];
            canonicalNormals[id] += new Vector3D(mesh.Normals[i * 3], mesh.Normals[i * 3 + 1], mesh.Normals[i * 3 + 2]);
        }
        for (int i = 0; i < canonicalNormals.Length; i++)
        {
            var n = canonicalNormals[i];
            double len = n.Length;
            if (len > 1e-9) { n /= len; canonicalNormals[i] = n; }
        }

        // Face-Normals pro Dreieck. Degenerierte Dreiecke (Cross-Product
        // Length ~0) werden als invalid markiert und aus der Edge-Soup
        // ausgeschlossen — sonst liefert ihre Vector3D.Zero-Normale gegen
        // Nachbarn ein Dot-Produkt von 0 < Threshold und alle ihre Kanten
        // wuerden faelschlich als Feature-Edges geflaggt.
        var faceN = new Vector3D[triCount];
        var triValid = new bool[triCount];
        for (int t = 0; t < triCount; t++)
        {
            int a = mesh.Triangles[t * 3];
            int b = mesh.Triangles[t * 3 + 1];
            int c = mesh.Triangles[t * 3 + 2];
            var pa = new Point3D(mesh.Positions[a * 3], mesh.Positions[a * 3 + 1], mesh.Positions[a * 3 + 2]);
            var pb = new Point3D(mesh.Positions[b * 3], mesh.Positions[b * 3 + 1], mesh.Positions[b * 3 + 2]);
            var pc = new Point3D(mesh.Positions[c * 3], mesh.Positions[c * 3 + 1], mesh.Positions[c * 3 + 2]);
            var n = Vector3D.CrossProduct(pb - pa, pc - pa);
            if (n.Length > 1e-9)
            {
                n.Normalize();
                faceN[t] = n;
                triValid[t] = true;
            }
        }

        // Edge → angrenzende Triangles. Edge-Key: sortiertes Paar globaler Positions-IDs.
        var edgeMap = new Dictionary<(int, int), List<int>>(triCount * 2);
        void AddEdge(int u, int v, int tri)
        {
            var k = u < v ? (u, v) : (v, u);
            if (!edgeMap.TryGetValue(k, out var lst))
                edgeMap[k] = lst = new List<int>(2);
            lst.Add(tri);
        }
        for (int t = 0; t < triCount; t++)
        {
            if (!triValid[t]) continue;
            int a = localIds[mesh.Triangles[t * 3]];
            int b = localIds[mesh.Triangles[t * 3 + 1]];
            int c = localIds[mesh.Triangles[t * 3 + 2]];
            AddEdge(a, b, t);
            AddEdge(b, c, t);
            AddEdge(c, a, t);
        }

        double dotThreshold = Math.Cos(angleDeg * Math.PI / 180.0);

        // Offset-Distanz: ~0.05% der Modell-Größe, mind. 0.05 mm. Klein genug um
        // visuell unsichtbar zu sein, groß genug um Z-Fighting zu vermeiden.
        double extent = 0;
        if (canonicalPositions.Count > 0)
        {
            double minX = double.MaxValue, maxX = double.MinValue;
            double minY = double.MaxValue, maxY = double.MinValue;
            double minZ = double.MaxValue, maxZ = double.MinValue;
            foreach (var p in canonicalPositions)
            {
                if (p.X < minX) minX = p.X; if (p.X > maxX) maxX = p.X;
                if (p.Y < minY) minY = p.Y; if (p.Y > maxY) maxY = p.Y;
                if (p.Z < minZ) minZ = p.Z; if (p.Z > maxZ) maxZ = p.Z;
            }
            extent = Math.Max(maxX - minX, Math.Max(maxY - minY, maxZ - minZ));
        }
        double offset = Math.Max(0.05, extent * 0.0005);

        foreach (var kv in edgeMap)
        {
            bool isFeature;
            var lst = kv.Value;
            if (lst.Count == 1)
            {
                isFeature = true;   // Boundary-Edge
            }
            else if (lst.Count == 2)
            {
                double dot = Vector3D.DotProduct(faceN[lst[0]], faceN[lst[1]]);
                isFeature = dot < dotThreshold;
            }
            else
            {
                isFeature = true;
            }

            if (isFeature)
            {
                int idA = kv.Key.Item1, idB = kv.Key.Item2;
                var pA = canonicalPositions[idA] + canonicalNormals[idA] * offset;
                var pB = canonicalPositions[idB] + canonicalNormals[idB] * offset;
                result.Add(pA);
                result.Add(pB);
            }
        }
        return (result, extent);
    }

    /// Marker-Wrapper fuer das Nullpunkt-Kreuz. Implementiert
    /// <see cref="IBoundsIgnoredVisual3D"/> — damit ueberspringt
    /// <c>Visual3DHelper.FindBounds</c> den gesamten Subtree, sodass
    /// die ±10000mm-Achsen weder den ZoomExtents-Frame noch den
    /// Section-Slider-Range dominieren. Ohne diesen Marker wuerde der
    /// Slider 0..1 die volle Welt-Spanne abdecken (10001mm pro Step).
    public sealed class OriginAxesVisual3D : ModelVisual3D, IBoundsIgnoredVisual3D { }

    /// "Unendliche" graue Achsen-Kreuze durch den Ursprung — X, Y, Z.
    /// Toggleable als Overlay zur Lage-Orientierung. ±10000 mm Länge je
    /// Achse, sodass die Linien nie aus dem Bild herausragen.
    ///
    /// Implementierung: drei Welt-Quad-Paare (zwei senkrecht aufeinander
    /// stehende Quads pro Achse, "+"-Profil) gerendert mit einer
    /// <c>MaterialGroup(DiffuseMaterial(Black) + EmissiveMaterial(grau))</c>.
    /// Diffuse(Black) deckt das Pixel undurchsichtig ab und absorbiert alle
    /// Beleuchtung — keine Helligkeits-Variation. Emissive(grau) faerbt das
    /// Pixel konstant grau, unabhaengig vom Sichtwinkel oder Lichtrig.
    /// Der Root-Wrapper ist ein <see cref="OriginAxesVisual3D"/>, damit
    /// <c>Visual3DHelper.FindBounds</c> die ±10000mm-Welt ueberspringt
    /// (sonst dominiert sie ZoomExtents- und Section-Slider-Bounds).
    public static Visual3D BuildOriginAxes()
    {
        const double L = 10000.0;
        const double r = 0.3; // halber Tube-Querschnitt in mm

        var brush = new SolidColorBrush(Color.FromRgb(0x70, 0x70, 0x74));
        brush.Freeze();
        var matGroup = new MaterialGroup();
        matGroup.Children.Add(new DiffuseMaterial(Brushes.Black));
        matGroup.Children.Add(new EmissiveMaterial(brush));
        matGroup.Freeze();

        var root = new OriginAxesVisual3D();
        AddSquareTube(root, new Vector3D(1, 0, 0), new Vector3D(0, 1, 0), new Vector3D(0, 0, 1), L, r, matGroup);
        AddSquareTube(root, new Vector3D(0, 1, 0), new Vector3D(1, 0, 0), new Vector3D(0, 0, 1), L, r, matGroup);
        AddSquareTube(root, new Vector3D(0, 0, 1), new Vector3D(1, 0, 0), new Vector3D(0, 1, 0), L, r, matGroup);
        return root;
    }

    /// Pro Achse ein duenner Square-Tube (4 Aussenflaechen, Quadrat-Querschnitt
    /// 2r×2r). KEINE zwei Faces sind coplanar — kein Z-Fighting an der Achsen-
    /// linie, kein additives Emissive zwischen ueberlagerten Quads. Damit ist
    /// die Achsenfarbe konstant grau aus jeder Sichtrichtung. Frueher war es
    /// ein "+"-Profil aus zwei gekreuzten Quads, die exakt entlang der
    /// Achsenlinie coplanar trafen → Grau/Weiss-Wechsel.
    private static void AddSquareTube(ModelVisual3D root, Vector3D axis,
                                      Vector3D perp1, Vector3D perp2,
                                      double L, double r, Material mat)
    {
        root.Children.Add(BuildTubeFace(axis,  perp1, perp2, L, r, mat));
        root.Children.Add(BuildTubeFace(axis, -perp1, perp2, L, r, mat));
        root.Children.Add(BuildTubeFace(axis,  perp2, perp1, L, r, mat));
        root.Children.Add(BuildTubeFace(axis, -perp2, perp1, L, r, mat));
    }

    private static ModelVisual3D BuildTubeFace(Vector3D axis, Vector3D faceNormal,
                                                Vector3D side, double L, double r, Material mat)
    {
        // Face liegt in der Ebene (axis-Linie verschoben um faceNormal*r),
        // spannt ±L entlang axis und ±r entlang side.
        var c = faceNormal * r;
        var p1 = (Point3D)((-axis * L) + c - side * r);
        var p2 = (Point3D)(( axis * L) + c - side * r);
        var p3 = (Point3D)(( axis * L) + c + side * r);
        var p4 = (Point3D)((-axis * L) + c + side * r);

        var positions = new Point3DCollection { p1, p2, p3, p4 };
        var indices = new System.Windows.Media.Int32Collection { 0, 1, 2, 0, 2, 3 };
        var mesh = new MeshGeometry3D { Positions = positions, TriangleIndices = indices };
        mesh.Freeze();

        return new ModelVisual3D
        {
            Content = new GeometryModel3D
            {
                Geometry = mesh,
                Material = mat,
                BackMaterial = mat,
            }
        };
    }

    /// CAD-Maßlinie entlang +X mit Pfeilspitzen + Hilfslinien + Billboard-Label.
    /// Bemassung liegt in der XY-Welt-Ebene (Z=0) — passt zur U-Ansicht der
    /// Viewports und zur DXF-Plane. Der Parameter <paramref name="z"/> ist
    /// historisch — er bezeichnet den senkrechten Offset zur Werkzeug-Achse,
    /// landet jetzt auf der Y-Komponente.
    public static void AddAxialDim(ModelVisual3D root, double xStart, double xEnd, double z,
                                    string label, double arrowLen, double arrowDiam)
    {
        double extOver = arrowLen * 0.5;
        var pts = new Point3DCollection
        {
            new Point3D(xStart, z, 0),  new Point3D(xEnd, z, 0),
            new Point3D(xStart, 0, 0),  new Point3D(xStart, z + extOver, 0),
            new Point3D(xEnd,   0, 0),  new Point3D(xEnd,   z + extOver, 0),
        };
        root.Children.Add(new LinesVisual3D { Color = Colors.Black, Thickness = 1.4, Points = pts });
        root.Children.Add(new ArrowVisual3D
        {
            Point1 = new Point3D(xStart + arrowLen, z, 0),
            Point2 = new Point3D(xStart, z, 0),
            Diameter = arrowDiam, Fill = Brushes.Black,
        });
        root.Children.Add(new ArrowVisual3D
        {
            Point1 = new Point3D(xEnd - arrowLen, z, 0),
            Point2 = new Point3D(xEnd, z, 0),
            Diameter = arrowDiam, Fill = Brushes.Black,
        });
        root.Children.Add(new BillboardTextVisual3D
        {
            Position = new Point3D((xStart + xEnd) / 2.0, z + extOver + 3, 0),
            Text = label, Foreground = Brushes.Black, FontSize = 14,
            FontWeight = System.Windows.FontWeights.Normal,
        });
    }

    /// Vertikale Durchmesser-Bemaßung (Y-Achse in der Display-Ebene XY) bei
    /// xPos. Span = dcSpan; Label-Text frei waehlbar (z.B. "Ø13.00 mm" oder
    /// "Ø1.00 – 13.00 mm" fuer Min-Max-Bereich). Bemassung liegt in der XY-
    /// Welt-Ebene (Z=0).
    public static void AddDiameterDim(ModelVisual3D root, double xPos, double dcSpan, string label,
                                       double arrowLen, double arrowDiam)
    {
        double r = dcSpan / 2.0;
        var pts = new Point3DCollection
        {
            new Point3D(xPos, -r, 0), new Point3D(xPos, +r, 0),
        };
        root.Children.Add(new LinesVisual3D { Color = Colors.Black, Thickness = 1.4, Points = pts });
        root.Children.Add(new ArrowVisual3D
        {
            Point1 = new Point3D(xPos, -r + arrowLen, 0),
            Point2 = new Point3D(xPos, -r, 0),
            Diameter = arrowDiam, Fill = Brushes.Black,
        });
        root.Children.Add(new ArrowVisual3D
        {
            Point1 = new Point3D(xPos, +r - arrowLen, 0),
            Point2 = new Point3D(xPos, +r, 0),
            Diameter = arrowDiam, Fill = Brushes.Black,
        });
        root.Children.Add(new BillboardTextVisual3D
        {
            Position = new Point3D(xPos, r + arrowLen + 3, 0),
            Text = label,
            Foreground = Brushes.Black, FontSize = 14,
            FontWeight = System.Windows.FontWeights.Normal,
        });
    }
}
