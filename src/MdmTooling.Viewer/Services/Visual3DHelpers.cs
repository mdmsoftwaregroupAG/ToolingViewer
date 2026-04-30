using System.Windows.Media;
using System.Windows.Media.Media3D;
using HelixToolkit.Wpf;
using MdmTooling.Core.Models;

namespace MdmTooling.Viewer.Services;

/// Shared 3D + Bemaßungs-Building-Blocks für AssemblyDetail- und ComponentDetail-VM.
/// Hat keine Logik außer Visual-Konstruktion — keine Mapping-Lookups, keine Stacker-Calls.
public static class Visual3DHelpers
{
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
    private const double OutlineLineThickness = 1.6;

    /// Baut einen ModelVisual3D-Subtree aus den parsed Bodies eines MdmPrt-Dokuments,
    /// jeder Body als eigenes GeometryModel3D mit seiner Diffuse-Farbe + Specular-Highlights,
    /// PLUS pro Body eine schwarze Outline-Hülle (Inverted-Hull-Technik).
    /// Wenn keine Bodies vorhanden sind, fällt es auf das kombinierte Mesh + fallbackColor zurück.
    public static Visual3D BuildBodiesVisual(MdmPrtDocument doc, Color fallbackColor)
    {
        var root = new ModelVisual3D();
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
        var edgePts = ExtractFeatureEdges(mesh, FeatureEdgeAngleDeg);
        if (edgePts.Count > 0)
        {
            root.Children.Add(new LinesVisual3D
            {
                Color = Colors.Black,
                Thickness = OutlineLineThickness,
                Points = edgePts,
            });
        }
    }

    /// Sammelt Feature-Kanten aus einer Triangle-Soup:
    ///   - Crease-Kanten: zwei angrenzende Dreiecke mit Face-Normal-Winkel > Schwelle
    ///   - Boundary-Kanten: Kanten die nur einem Dreieck angehören
    /// Vertex-Positions werden auf eine feine Skala (1 µm) gerundet, damit die
    /// Triangle-Soup deduplikiert werden kann (positionsbasierte Kanten-Suche).
    /// Endpunkte werden minimal entlang der gemittelten Vertex-Normale nach außen
    /// versetzt — verhindert Z-Fighting zwischen Linie und Mesh-Oberfläche.
    private static Point3DCollection ExtractFeatureEdges(MeshData mesh, double angleDeg)
    {
        var result = new Point3DCollection();
        if (mesh.Positions.Length < 9 || mesh.Triangles.Length < 3) return result;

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

        // Face-Normals pro Dreieck.
        var faceN = new Vector3D[triCount];
        for (int t = 0; t < triCount; t++)
        {
            int a = mesh.Triangles[t * 3];
            int b = mesh.Triangles[t * 3 + 1];
            int c = mesh.Triangles[t * 3 + 2];
            var pa = new Point3D(mesh.Positions[a * 3], mesh.Positions[a * 3 + 1], mesh.Positions[a * 3 + 2]);
            var pb = new Point3D(mesh.Positions[b * 3], mesh.Positions[b * 3 + 1], mesh.Positions[b * 3 + 2]);
            var pc = new Point3D(mesh.Positions[c * 3], mesh.Positions[c * 3 + 1], mesh.Positions[c * 3 + 2]);
            var n = Vector3D.CrossProduct(pb - pa, pc - pa);
            if (n.Length > 1e-9) n.Normalize();
            faceN[t] = n;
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
        return result;
    }

    /// "Unendliche" graue Achsen-Kreuze durch den Ursprung — X, Y, Z. Toggleable
    /// als Overlay zur Lage-Orientierung. Praktisch ±10000 mm Länge je Achse.
    public static Visual3D BuildOriginAxes()
    {
        const double L = 10000.0;
        var pts = new Point3DCollection
        {
            new Point3D(-L, 0, 0), new Point3D(+L, 0, 0),
            new Point3D(0, -L, 0), new Point3D(0, +L, 0),
            new Point3D(0, 0, -L), new Point3D(0, 0, +L),
        };
        var root = new ModelVisual3D();
        root.Children.Add(new LinesVisual3D
        {
            Color = Colors.Gray,
            Thickness = 1.0,
            Points = pts,
        });
        return root;
    }

    /// CAD-Maßlinie entlang +X mit Pfeilspitzen + Hilfslinien + Billboard-Label.
    public static void AddAxialDim(ModelVisual3D root, double xStart, double xEnd, double z,
                                    string label, double arrowLen, double arrowDiam)
    {
        double extOver = arrowLen * 0.5;
        var pts = new Point3DCollection
        {
            new Point3D(xStart, 0, z),  new Point3D(xEnd, 0, z),
            new Point3D(xStart, 0, 0),  new Point3D(xStart, 0, z + extOver),
            new Point3D(xEnd,   0, 0),  new Point3D(xEnd,   0, z + extOver),
        };
        root.Children.Add(new LinesVisual3D { Color = Colors.Black, Thickness = 1.4, Points = pts });
        root.Children.Add(new ArrowVisual3D
        {
            Point1 = new Point3D(xStart + arrowLen, 0, z),
            Point2 = new Point3D(xStart, 0, z),
            Diameter = arrowDiam, Fill = Brushes.Black,
        });
        root.Children.Add(new ArrowVisual3D
        {
            Point1 = new Point3D(xEnd - arrowLen, 0, z),
            Point2 = new Point3D(xEnd, 0, z),
            Diameter = arrowDiam, Fill = Brushes.Black,
        });
        root.Children.Add(new BillboardTextVisual3D
        {
            Position = new Point3D((xStart + xEnd) / 2.0, 0, z + extOver + 3),
            Text = label, Foreground = Brushes.Black, FontSize = 16,
            FontWeight = System.Windows.FontWeights.Bold,
        });
    }

    /// Vertikale Durchmesser-Bemaßung (Z-Achse) bei xPos. Span = dcSpan; Label-Text frei
    /// wählbar (z.B. "Ø13.00 mm" oder "Ø1.00 – 13.00 mm" für Min-Max-Bereich).
    public static void AddDiameterDim(ModelVisual3D root, double xPos, double dcSpan, string label,
                                       double arrowLen, double arrowDiam)
    {
        double r = dcSpan / 2.0;
        var pts = new Point3DCollection
        {
            new Point3D(xPos, 0, -r), new Point3D(xPos, 0, +r),
        };
        root.Children.Add(new LinesVisual3D { Color = Colors.Black, Thickness = 1.4, Points = pts });
        root.Children.Add(new ArrowVisual3D
        {
            Point1 = new Point3D(xPos, 0, -r + arrowLen),
            Point2 = new Point3D(xPos, 0, -r),
            Diameter = arrowDiam, Fill = Brushes.Black,
        });
        root.Children.Add(new ArrowVisual3D
        {
            Point1 = new Point3D(xPos, 0, +r - arrowLen),
            Point2 = new Point3D(xPos, 0, +r),
            Diameter = arrowDiam, Fill = Brushes.Black,
        });
        root.Children.Add(new BillboardTextVisual3D
        {
            Position = new Point3D(xPos, 0, r + arrowLen + 3),
            Text = label,
            Foreground = Brushes.Black, FontSize = 16,
            FontWeight = System.Windows.FontWeights.Bold,
        });
    }
}
