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

    /// Markiert ein einzelnes Body-<see cref="ModelVisual3D"/> innerhalb
    /// eines IsBodyRoot-Subtrees. Wird vom Body-Farb-Editor genutzt, um
    /// ueber WalkUp-To-Body den getroffenen Body zu finden — granularer
    /// als IsBodyRoot, das nur die ganze Komponente umfasst.
    public static readonly DependencyProperty IsBodyProperty =
        DependencyProperty.RegisterAttached("IsBody", typeof(bool),
            typeof(Visual3DHelpers), new PropertyMetadata(false));
    public static bool GetIsBody(DependencyObject d) => (bool)d.GetValue(IsBodyProperty);
    public static void SetIsBody(DependencyObject d, bool value) => d.SetValue(IsBodyProperty, value);

    /// Logische Klassifikation des Bodies (Schneide / Schaft / Halter /
    /// Andere). Vom Farb-Editor als Status-Zeile angezeigt.
    public static readonly DependencyProperty BodyKindProperty =
        DependencyProperty.RegisterAttached("BodyKind", typeof(BodyKind),
            typeof(Visual3DHelpers), new PropertyMetadata(BodyKind.Other));
    public static BodyKind GetBodyKind(DependencyObject d) => (BodyKind)d.GetValue(BodyKindProperty);
    public static void SetBodyKind(DependencyObject d, BodyKind value) => d.SetValue(BodyKindProperty, value);

    /// Body-Name aus dem MdmPrt-Format (z.B. "Cutter", "Shank"). Frei
    /// gewaehlt vom CAD-Tool das den Prt erstellt — leerer String falls
    /// nicht gesetzt oder beim Mesh-Fallback (wo kein BodyData existiert).
    public static readonly DependencyProperty BodyNameProperty =
        DependencyProperty.RegisterAttached("BodyName", typeof(string),
            typeof(Visual3DHelpers), new PropertyMetadata(""));
    public static string GetBodyName(DependencyObject d) => (string)d.GetValue(BodyNameProperty);
    public static void SetBodyName(DependencyObject d, string value) => d.SetValue(BodyNameProperty, value);

    /// Persistenter Schluessel fuer das <see cref="BodyColorOverrides"/>-
    /// Lookup. Wird beim Bauen via <c>BodyColorOverrides.MakeKey</c>
    /// gesetzt, vom Color-Editor beim OK gelesen um den Eintrag in der
    /// JSON-Datei zu schreiben.
    public static readonly DependencyProperty BodyKeyProperty =
        DependencyProperty.RegisterAttached("BodyKey", typeof(string),
            typeof(Visual3DHelpers), new PropertyMetadata(""));
    public static string GetBodyKey(DependencyObject d) => (string)d.GetValue(BodyKeyProperty);
    public static void SetBodyKey(DependencyObject d, string value) => d.SetValue(BodyKeyProperty, value);

    /// Referenz auf den <see cref="SolidColorBrush"/> des Diffuse-Materials.
    /// Wird beim Bauen des Body-Visuals gesetzt, sodass der Farb-Editor
    /// per <c>brush.Color = X</c> in Echtzeit umfaerben kann ohne den
    /// Material-Tree zu rebuildden.
    public static readonly DependencyProperty DiffuseBrushProperty =
        DependencyProperty.RegisterAttached("DiffuseBrush", typeof(SolidColorBrush),
            typeof(Visual3DHelpers), new PropertyMetadata(null));
    public static SolidColorBrush? GetDiffuseBrush(DependencyObject d) =>
        (SolidColorBrush?)d.GetValue(DiffuseBrushProperty);
    public static void SetDiffuseBrush(DependencyObject d, SolidColorBrush? value) =>
        d.SetValue(DiffuseBrushProperty, value);

    /// Original-Diffuse-Farbe aus dem MdmPrt-File (Snapshot beim Bauen).
    /// Erlaubt dem Farb-Editor das "Original"-Reset auf die unveraenderte
    /// Werks-Farbe selbst nachdem der User mehrfach umgefaerbt hat.
    public static readonly DependencyProperty OriginalDiffuseColorProperty =
        DependencyProperty.RegisterAttached("OriginalDiffuseColor", typeof(Color),
            typeof(Visual3DHelpers), new PropertyMetadata(Colors.Gray));
    public static Color GetOriginalDiffuseColor(DependencyObject d) =>
        (Color)d.GetValue(OriginalDiffuseColorProperty);
    public static void SetOriginalDiffuseColor(DependencyObject d, Color value) =>
        d.SetValue(OriginalDiffuseColorProperty, value);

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
    /// Wert (in Grad) überschreitet. 23° fängt klar erkennbare CAD-Kanten ein
    /// ohne Tessellations-Artefakte zu zeichnen.
    private const double FeatureEdgeAngleDeg = 23.0;

    // ---- Ridge-Detektor fuer tangentiale Nut-/Radius-Kanten ------------------
    // Tangentenstetige Uebergaenge (gekruemmt↔gekruemmt) liegen UNTER der Crease-
    // Schwelle und werden sonst nicht gezeichnet. Sie werden RELATIV erkannt: eine
    // Kante wird zur Linie, wenn ihr Knickwinkel deutlich groesser ist als der der
    // gleichgerichteten Nachbar-Facetten — so bleibt eine gleichmaessig gekruemmte
    // Flaeche (Zylinder/Kegel) linienfrei, ein lokaler Kruemmungs-Sprung (Nut/
    // Radius-Grenze) bekommt eine Linie. Alle Werte sind Stellschrauben:
    //   Floor hoch  → weniger Linien (weniger Rauschen), feine Radien fehlen eher
    //   Factor hoch → nur noch sehr deutliche Spruenge
    private const double RidgeAbsFloorDeg      = 12.0;   // Mindest-Knickwinkel
    private const double RidgeRelFactor        = 0.5;   // ≥ Faktor × Nachbar-Mittel
    private const double RidgeParallelTolDeg   = 25.0;  // "gleichgerichtet"-Toleranz
    private const double RidgeIsolatedFloorDeg = 12.0;  // Floor wenn keine Referenz-Nachbarn

    /// Laengs-Filter: Kanten, die naeher als dieser Winkel an der Werkzeug-Achse
    /// X liegen, werden NICHT gezeichnet — es bleiben nur Umfangs-/Durchmesser-
    /// Kanten (Ringe quer zur Achse). Bei Dreh-/Rotationsteilen unterdrueckt das
    /// die laengs verlaufenden Facetten-/Naht-Linien auf Zylindern/Kegeln, ohne
    /// die echten Durchmesser-Stufen, Nuten und Radien zu verlieren. 0 = aus.
    private const double AxisSuppressConeDeg = 45.0;


    /// Edge-Basisfarbe — Anthrazit statt Reinschwarz. Reduziert harte Kontrast-
    /// Kanten an gekruemmten Flaechen ohne den CAD-Look zu verlieren. Das
    /// transparente Pendant fuer den Transparenz-Modus liegt in
    /// <see cref="SceneVisualState"/>.
    public static readonly Color EdgeBaseColor = Color.FromRgb(0x20, 0x20, 0x20);

    /// Baut einen ModelVisual3D-Subtree aus den parsed Bodies eines MdmPrt-Dokuments,
    /// jeder Body als eigenes GeometryModel3D mit seiner Diffuse-Farbe + Specular-Highlights,
    /// PLUS pro Body eine schwarze Outline-Hülle (Inverted-Hull-Technik).
    /// Wenn keine Bodies vorhanden sind, fällt es auf das kombinierte Mesh + fallbackColor zurück.
    ///
    /// <paramref name="compId"/> wird als Schluessel-Praefix fuer das
    /// <see cref="BodyColorOverrides"/>-Lookup genutzt — pro Body wird
    /// gepruefte ob ein User-Override existiert; falls ja ueberschreibt
    /// er die MdmPrt-Default-Farbe. Das Original (MdmPrt-Wert) bleibt in
    /// der <see cref="OriginalDiffuseColorProperty"/>-Cache, damit der
    /// "Original"-Reset im Editor weiterhin moeglich ist.
    ///
    /// <paramref name="isHolder"/> steuert die <see cref="BodyKind"/>-
    /// Klassifikation pro Body — bei Haltern (tool_type "adaptive_item")
    /// entfaellt die Schneide-/Schaft-Heuristik und alle Bodies bekommen
    /// <see cref="BodyKind.Holder"/> als Label.
    public static Visual3D BuildBodiesVisual(MdmPrtDocument doc, Color fallbackColor,
                                              string compId = "", bool isHolder = false)
    {
        var root = new ModelVisual3D();
        SetIsBodyRoot(root, true);
        if (doc.Bodies != null && doc.Bodies.Count > 0)
        {
            for (int i = 0; i < doc.Bodies.Count; i++)
            {
                var body = doc.Bodies[i];
                if (body.Mesh is null || body.Mesh.Positions.Length == 0) continue;
                var kind = BodyKindExtensions.Classify(doc.BoundingBox, body.Bbox, isHolder);
                var name = body.Name ?? "";
                var key = BodyColorOverrides.MakeKey(compId, name, i);
                var origDiffuse = body.DiffuseColor.ToWpfColor();
                var renderDiffuse = BodyColorOverrides.Get(key) ?? origDiffuse;
                AddBodyWithOutline(root, body.Mesh,
                    renderDiffuse,
                    body.SpecularColor.ToWpfColor(),
                    body.Shininess,
                    name,
                    kind,
                    key,
                    origDiffuse);
            }
            if (root.Children.Count > 0) return root;
        }

        // Fallback: kombiniertes Mesh mit Hash-Farbe — keine Body-Bbox
        // verfuegbar, also nur "Other"-Klassifikation. Index 0 als
        // Override-Schluessel-Suffix.
        if (doc.Mesh is { Decoded: true } combined && combined.Positions.Length > 0)
        {
            var key = BodyColorOverrides.MakeKey(compId, "", 0);
            var renderDiffuse = BodyColorOverrides.Get(key) ?? fallbackColor;
            AddBodyWithOutline(root, combined, renderDiffuse, Colors.Gray, shininess: 0,
                bodyName: "", bodyKind: BodyKind.Other,
                bodyKey: key, originalDiffuse: fallbackColor);
        }
        return root;
    }

    private static void AddBodyWithOutline(ModelVisual3D root, MeshData mesh,
                                           Color diffuse, Color specular, double shininess,
                                           string bodyName, BodyKind bodyKind,
                                           string bodyKey, Color originalDiffuse)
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
            : new SolidColorBrush(Color.FromRgb(120, 120, 120));
        matGroup.Children.Add(new SpecularMaterial(specBrush, specPower));

        // Original-Mesh — als eigene Variable damit wir die Marker setzen
        // koennen (IsBody / BodyKind / BodyName / DiffuseBrush /
        // OriginalDiffuseColor) bevor wir es ins Tree haengen. Der
        // Right-Click-HitTest walkt von hier aus hoch und findet das
        // erste IsBody=true.
        var bodyVisual = new ModelVisual3D
        {
            Content = new GeometryModel3D
            {
                Geometry = BuildMeshGeometry(mesh),
                Material = matGroup,
                BackMaterial = new DiffuseMaterial(diffuseBrush),
            }
        };
        SetIsBody(bodyVisual, true);
        SetBodyKind(bodyVisual, bodyKind);
        SetBodyName(bodyVisual, bodyName);
        SetBodyKey(bodyVisual, bodyKey);
        SetDiffuseBrush(bodyVisual, diffuseBrush);
        // Original = MdmPrt-Default (NICHT der gerade gerenderte Wert —
        // sonst koennte der "Original"-Reset im Editor nie wieder die
        // wahre Werks-Farbe wiederherstellen wenn ein Override aktiv ist).
        SetOriginalDiffuseColor(bodyVisual, originalDiffuse);
        root.Children.Add(bodyVisual);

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
            // Edges UNTER den Body parenten statt Geschwister vom root —
            // damit die Body-spezifischen Edges fuer das Selektions-
            // Highlight (gestrichelte Outline beim Farb-Editor) auffindbar
            // sind. SceneVisualState's Edge-Walks (WalkEdges,
            // CollectAndRemoveEdges, CutVisualTree) sind alle rekursiv,
            // also funktioniert die neue Hierarchie ohne Regressionen.
            bodyVisual.Children.Add(edges);
        }
    }

    /// Selektions-Highlight: Body-Mesh-Edges temporaer in der
    /// CAD-Selektions-Farbe (kraeftiges Blau) und dicker zeichnen.
    /// Wird vom <c>BodyColorEditorWindow</c> beim Oeffnen gerufen,
    /// im <c>finally</c>-Block wieder zurueckgesetzt. Original-
    /// Werte werden in einem statischen Dictionary gecached — beim
    /// Restore aufgeraeumt, sodass kein Long-Term-Memory-Leak entsteht.
    private static readonly Color SelectionEdgeColor = Color.FromRgb(0x00, 0x80, 0xD6);
    private const double SelectionEdgeThicknessFactor = 1.8;
    private static readonly Dictionary<LinesVisual3D, (Color Color, double Thickness)> _selectionEdgeOriginals = new();

    public static void ApplySelectionHighlight(Visual3D body)
    {
        foreach (var lv in EnumerateBodyEdges(body))
        {
            if (!_selectionEdgeOriginals.ContainsKey(lv))
                _selectionEdgeOriginals[lv] = (lv.Color, lv.Thickness);
            lv.Color = SelectionEdgeColor;
            lv.Thickness = _selectionEdgeOriginals[lv].Thickness * SelectionEdgeThicknessFactor;
        }
    }

    public static void ClearSelectionHighlight(Visual3D body)
    {
        foreach (var lv in EnumerateBodyEdges(body))
        {
            if (_selectionEdgeOriginals.TryGetValue(lv, out var orig))
            {
                lv.Color = orig.Color;
                lv.Thickness = orig.Thickness;
                _selectionEdgeOriginals.Remove(lv);
            }
        }
    }

    private static IEnumerable<LinesVisual3D> EnumerateBodyEdges(Visual3D body)
    {
        if (body is not ModelVisual3D mv) yield break;
        foreach (var child in mv.Children)
            if (child is LinesVisual3D lv && GetIsMeshEdge(lv))
                yield return lv;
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
        // Position-basierte Vertex-Deduplizierung mit echtem 1-µm-Raster in
        // double-Praezision. WICHTIG: frueher "* 1e6f" — das war (a) ein
        // 1-NANOMETER-Raster (Koordinaten sind in mm) und (b) in float32
        // gerechnet, sodass bei Koordinaten > ~10 mm die Praezision verloren
        // ging. Beides verhinderte das Verschweissen deckungsgleicher Vertices
        // benachbarter Faces → gemeinsame Kanten wurden als zwei Boundary-
        // Kanten doppelt gezeichnet und echte Crease-Kanten gingen verloren
        // (unsaubere/abgerissene Outlines). 1 µm ist fein genug, um echte
        // Kanten zu erhalten, aber grob genug, um Tessellierungs-Toleranzen
        // zu schlucken.
        const double WeldScale = 1000.0; // x[mm] * 1000 → 1 µm Raster
        var posIndex = new Dictionary<(long, long, long), int>(mesh.VertexCount);
        var canonicalPositions = new List<Point3D>(mesh.VertexCount);
        var localIds = new int[mesh.VertexCount];
        for (int i = 0; i < mesh.VertexCount; i++)
        {
            float x = mesh.Positions[i * 3], y = mesh.Positions[i * 3 + 1], z = mesh.Positions[i * 3 + 2];
            var key = ((long)Math.Round((double)x * WeldScale),
                       (long)Math.Round((double)y * WeldScale),
                       (long)Math.Round((double)z * WeldScale));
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

        // Laengs-Filter: |dir.X| ueber diesem Cos = Kante laeuft entlang der
        // X-Achse → unterdruecken. cos(coneDeg); bei coneDeg=0 → 1 (nie unterdrueckt).
        double axisCos = AxisSuppressConeDeg > 0
            ? Math.Cos(AxisSuppressConeDeg * Math.PI / 180.0)
            : 2.0;

        // ---- Ridge-Detektor: tangentiale Nut-/Radius-Kanten relativ erkennen ----
        double creaseRad   = angleDeg * Math.PI / 180.0;
        double ridgeFloor  = RidgeAbsFloorDeg * Math.PI / 180.0;
        double isoFloor    = RidgeIsolatedFloorDeg * Math.PI / 180.0;
        double parallelCos = Math.Cos(RidgeParallelTolDeg * Math.PI / 180.0);

        // Pro innerer Kante: Knickwinkel + (normierte) Richtung; plus
        // Vertex→Kanten-Adjazenz fuer die Nachbar-Suche.
        var edgeAngle   = new Dictionary<(int, int), double>(edgeMap.Count);
        var edgeDir     = new Dictionary<(int, int), Vector3D>(edgeMap.Count);
        var vertexEdges = new Dictionary<int, List<(int, int)>>(canonicalPositions.Count);
        foreach (var kv in edgeMap)
        {
            if (kv.Value.Count != 2) continue;
            double dot = Math.Clamp(Vector3D.DotProduct(faceN[kv.Value[0]], faceN[kv.Value[1]]), -1.0, 1.0);
            edgeAngle[kv.Key] = Math.Acos(dot);
            var dir = canonicalPositions[kv.Key.Item2] - canonicalPositions[kv.Key.Item1];
            if (dir.Length > 1e-9) dir.Normalize();
            edgeDir[kv.Key] = dir;
            if (!vertexEdges.TryGetValue(kv.Key.Item1, out var l1)) vertexEdges[kv.Key.Item1] = l1 = new List<(int, int)>(4);
            l1.Add(kv.Key);
            if (!vertexEdges.TryGetValue(kv.Key.Item2, out var l2)) vertexEdges[kv.Key.Item2] = l2 = new List<(int, int)>(4);
            l2.Add(kv.Key);
        }

        var ridge = new HashSet<(int, int)>();
        foreach (var kv in edgeAngle)
        {
            double ae = kv.Value;
            if (ae < ridgeFloor || ae >= creaseRad) continue;   // unter Floor oder bereits Crease
            var de = edgeDir[kv.Key];

            // Mittlerer Knickwinkel der GLEICHGERICHTETEN Nachbar-Kanten an beiden
            // Endpunkten — die Referenz fuer "wie stark kruemmt die Flaeche hier sonst".
            double sum = 0; int cnt = 0;
            for (int side = 0; side < 2; side++)
            {
                int vtx = side == 0 ? kv.Key.Item1 : kv.Key.Item2;
                if (!vertexEdges.TryGetValue(vtx, out var lst)) continue;
                foreach (var ne in lst)
                {
                    if (ne == kv.Key) continue;
                    if (Math.Abs(Vector3D.DotProduct(edgeDir[ne], de)) < parallelCos) continue;
                    sum += edgeAngle[ne]; cnt++;
                }
            }

            bool isRidge;
            if (cnt == 0)
                isRidge = ae >= isoFloor;                       // keine Referenz → hoeherer Absolut-Floor
            else
            {
                double beta = sum / cnt;
                isRidge = beta < ridgeFloor
                    ? ae >= ridgeFloor                           // Nachbarn ~flach → Flat↔Radius-Grenze
                    : ae >= RidgeRelFactor * beta;               // Nachbarn gekruemmt → nur deutlicher Sprung
            }
            if (isRidge) ridge.Add(kv.Key);
        }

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
            bool isRidgeOnly = false;
            var lst = kv.Value;
            if (lst.Count == 1)
            {
                isFeature = true;   // Boundary-Edge
            }
            else if (lst.Count == 2)
            {
                double dot = Vector3D.DotProduct(faceN[lst[0]], faceN[lst[1]]);
                bool crease = dot < dotThreshold;        // scharfe Kante
                bool isRdg  = ridge.Contains(kv.Key);    // tangentialer Kruemmungs-Sprung (Radius)
                isFeature = crease || isRdg;
                isRidgeOnly = isRdg && !crease;          // reine Radius-Kante
            }
            else
            {
                isFeature = true;
            }

            if (isFeature)
            {
                int idA = kv.Key.Item1, idB = kv.Key.Item2;

                // Laengs-Filter NUR fuer Radius-/Ridge-Kanten: laengs der Werkzeug-
                // Achse X laufende Radius-Kanten weglassen (nur Umfangs-Radien als
                // Ringe rendern). Crease- und Boundary-Kanten bleiben unberuehrt.
                if (isRidgeOnly)
                {
                    var dEdge = canonicalPositions[idB] - canonicalPositions[idA];
                    double dlen = dEdge.Length;
                    if (dlen > 1e-9 && Math.Abs(dEdge.X / dlen) > axisCos) continue;
                }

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
    /// Implementierung: drei <see cref="LinesVisual3D"/>, die HelixToolkit
    /// in Screen-Space rendert — <c>Thickness</c> ist in Bildschirm-Pixeln,
    /// nicht in Welt-mm. Damit haben die Achsen ueber ALLE Modellgroessen
    /// dieselbe visuelle Dicke (CAD-high-end-Standard, wie Solidworks /
    /// Inventor / AutoCAD ihre Konstruktionsachsen rendern). Frueher
    /// Mesh-basiert mit fester Welt-Dicke 0.3 mm — bei kleinen Teilen
    /// klobig (~60 px), bei grossen Halter kaum sichtbar (~0.6 px).
    ///
    /// Der Root-Wrapper ist ein <see cref="OriginAxesVisual3D"/>, damit
    /// <c>Visual3DHelper.FindBounds</c> die ±10000mm-Welt ueberspringt
    /// (sonst dominiert sie ZoomExtents- und Section-Slider-Bounds).
    public static Visual3D BuildOriginAxes()
    {
        const double L = 10000.0;
        var color = Color.FromRgb(0x70, 0x70, 0x74);

        var root = new OriginAxesVisual3D();
        root.Children.Add(BuildAxisLine(new Point3D(-L, 0, 0), new Point3D(L, 0, 0), color));
        root.Children.Add(BuildAxisLine(new Point3D(0, -L, 0), new Point3D(0, L, 0), color));
        root.Children.Add(BuildAxisLine(new Point3D(0, 0, -L), new Point3D(0, 0, L), color));
        return root;
    }

    /// Pixel-Dicke der Origin-Achsen. 1.2 px ist ein typischer CAD-Wert —
    /// fein genug um nicht zu dominieren, dick genug um auf High-DPI-
    /// Displays ohne Anti-Aliasing-Loecher gerendert zu werden.
    private const double OriginAxisThicknessPx = 1.2;

    private static LinesVisual3D BuildAxisLine(Point3D a, Point3D b, Color color)
    {
        return new LinesVisual3D
        {
            Color = color,
            Thickness = OriginAxisThicknessPx,
            Points = new Point3DCollection { a, b },
        };
    }

    /// CAD-Bemassungs-Stil: Linien + Pfeile in dezentem Mittelgrau
    /// (gleicher RGB-Wert wie das Origin-Achsenkreuz), Linien-Dicke
    /// pixel-konstant ueber alle Modellgroessen via
    /// <see cref="LinesVisual3D"/>. Pfeile bleiben Welt-Geometrie
    /// (<see cref="ArrowVisual3D"/>), aber ihre Groesse wird pro Mass
    /// aus der Mass-Laenge abgeleitet — kleine Masse bekommen kleine
    /// Pfeile, lange Masse groessere, immer in einem Pixel-vertraeg-
    /// lichen Bereich.
    public static readonly Color DimensionLineColor = Color.FromRgb(0x70, 0x70, 0x74);
    public const double DimensionLineThicknessPx = 1.2;

    /// Pfeil-Brush (frozen), wiederverwendet ueber alle Bemassungs-
    /// Aufrufe. Gleiche Farbe wie die Linien — visuell ein Stueck.
    private static readonly SolidColorBrush DimensionArrowBrush = CreateDimensionArrowBrush();

    private static SolidColorBrush CreateDimensionArrowBrush()
    {
        var b = new SolidColorBrush(DimensionLineColor);
        b.Freeze();
        return b;
    }

    /// Pfeil-Geometrie aus der Bauteil-Skala (= OAL/Diagonale) abgeleitet,
    /// dann auf die Mass-Laenge gecapped.
    ///
    /// Logik: Beim ZoomExtents wird jedes Bauteil — egal ob 5 mm oder 1 m
    /// gross — auf den ganzen Viewport gefittet. Eine Pfeil-Groesse in
    /// Prozent der Bauteil-Skala ist damit in der Default-Ansicht
    /// praktisch pixel-konstant (ein 5mm-Bauteil mit 2.5%-Pfeil = 0.125mm
    /// Welt = etwa derselbe Bildschirm-Pixel-Anteil wie ein 1000mm-Bauteil
    /// mit 25mm-Pfeil). Der Cap auf 40% der Mass-Laenge verhindert dass
    /// ein kleines Detail-Mass (z.B. 5mm RE auf einem 200mm-Halter) einen
    /// uebergrossen Pfeil bekommt der die Mass-Laenge ueberlaeuft.
    private static (double Len, double Diam) ArrowSize(double measureLength, double modelScale)
    {
        double byModel   = Math.Max(modelScale * 0.025, 0.5);
        double byMeasure = Math.Abs(measureLength) * 0.4;
        double len = byMeasure > 0 ? Math.Min(byModel, byMeasure) : byModel;
        return (len, len * 0.35);
    }

    /// CAD-Maßlinie entlang +X mit Pfeilspitzen + Hilfslinien + Billboard-Label.
    /// Bemassung liegt in der XY-Welt-Ebene (Z=0) — passt zur U-Ansicht der
    /// Viewports und zur DXF-Plane. Der Parameter <paramref name="z"/> ist
    /// historisch — er bezeichnet den senkrechten Offset zur Werkzeug-Achse,
    /// landet jetzt auf der Y-Komponente. <paramref name="modelScale"/> ist
    /// die Bauteil-/Baugruppen-Diagonale (typisch OAL) — die Pfeile werden
    /// daraus skaliert und auf die Mass-Laenge gecapped.
    public static void AddAxialDim(ModelVisual3D root, double xStart, double xEnd, double z, string label, double modelScale)
    {
        var (arrowLen, arrowDiam) = ArrowSize(xEnd - xStart, modelScale);
        double extOver = arrowLen * 0.5;
        var pts = new Point3DCollection
        {
            new Point3D(xStart, z, 0),  new Point3D(xEnd, z, 0),
            new Point3D(xStart, 0, 0),  new Point3D(xStart, z + extOver, 0),
            new Point3D(xEnd,   0, 0),  new Point3D(xEnd,   z + extOver, 0),
        };
        root.Children.Add(new LinesVisual3D
        {
            Color = DimensionLineColor,
            Thickness = DimensionLineThicknessPx,
            Points = pts,
        });
        root.Children.Add(new ArrowVisual3D
        {
            Point1 = new Point3D(xStart + arrowLen, z, 0),
            Point2 = new Point3D(xStart, z, 0),
            Diameter = arrowDiam, Fill = DimensionArrowBrush,
        });
        root.Children.Add(new ArrowVisual3D
        {
            Point1 = new Point3D(xEnd - arrowLen, z, 0),
            Point2 = new Point3D(xEnd, z, 0),
            Diameter = arrowDiam, Fill = DimensionArrowBrush,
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
    public static void AddDiameterDim(ModelVisual3D root, double xPos, double dcSpan, string label, double modelScale)
    {
        var (arrowLen, arrowDiam) = ArrowSize(dcSpan, modelScale);
        double r = dcSpan / 2.0;
        var pts = new Point3DCollection
        {
            new Point3D(xPos, -r, 0), new Point3D(xPos, +r, 0),
        };
        root.Children.Add(new LinesVisual3D
        {
            Color = DimensionLineColor,
            Thickness = DimensionLineThicknessPx,
            Points = pts,
        });
        root.Children.Add(new ArrowVisual3D
        {
            Point1 = new Point3D(xPos, -r + arrowLen, 0),
            Point2 = new Point3D(xPos, -r, 0),
            Diameter = arrowDiam, Fill = DimensionArrowBrush,
        });
        root.Children.Add(new ArrowVisual3D
        {
            Point1 = new Point3D(xPos, +r - arrowLen, 0),
            Point2 = new Point3D(xPos, +r, 0),
            Diameter = arrowDiam, Fill = DimensionArrowBrush,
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
