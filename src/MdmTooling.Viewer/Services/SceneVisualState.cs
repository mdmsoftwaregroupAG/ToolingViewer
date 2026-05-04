using System.Windows.Media;
using System.Windows.Media.Media3D;
using HelixToolkit.Wpf;

namespace MdmTooling.Viewer.Services;

/// Per-VM Verwaltung der Toggle-States "Transparent" + "Randkurven aus".
///
/// Beide Toggles muessen ueber eine Lade-Sequenz hinweg konsistent bleiben —
/// d.h. nach dem Reload eines Bauteils muss die letzte Praeferenz wieder auf
/// die neue Szene angewandt werden. Der State haelt deshalb zwei Helfer-
/// Strukturen:
///   - <c>_origOpacity</c>: Backup der Original-Opacity pro <see cref="SolidColorBrush"/>,
///     damit beim Aus-Toggeln der Originalwert wiederhergestellt werden kann.
///   - <c>_hiddenEdges</c>: Liste der zwischenzeitlich aus dem Visual-Tree
///     entfernten Mesh-Randkurven inkl. Parent + Index, damit beim Ein-Toggeln
///     wieder an der korrekten Position eingehaengt werden kann.
///
/// Bei jedem <c>Reset()</c> (Lade-Beginn) werden beide Strukturen geleert,
/// danach kann <c>ApplyTransparency</c>/<c>ApplyEdgeVisibility</c> auf der
/// neuen Szene erneut angewandt werden.
public sealed class SceneVisualState
{
    private const double TransparentOpacity = 0.35;

    /// Edge-Farbe im Transparent-Modus: dunkelgrau mit reduzierter Alpha.
    /// Verhindert den visuellen Mismatch wenn schwarze Kanten der Hinterseite
    /// durch transparente Bodies hindurchscheinen und mit den Vorderseiten-
    /// Kanten kollidieren.
    private static readonly Color TransparentEdgeColor = Color.FromArgb(160, 0x20, 0x20, 0x20);

    /// Outline der Schnittflaechen — kraeftiger Anthrazit, hebt Cap-Kontur
    /// vom restlichen Modell ab.
    private static readonly Color SectionOutlineColor = Color.FromRgb(0x20, 0x20, 0x20);

    /// Schraffur-Farbe — helles Mittelgrau, abgesetzt vom Body-Color-Fill
    /// ohne mit dem Outline zu konkurrieren.
    private static readonly Color SectionHatchColor = Color.FromRgb(0x90, 0x90, 0x90);

    /// Cap-Fuellfarben-Alpha im "Transparent"-Modus (Solid-Fill bleibt sichtbar
    /// aber durchscheinend).
    private const byte TransparentCapAlpha = 90;

    private readonly List<(ModelVisual3D Parent, Visual3D Edge, int Index)> _hiddenEdges = new();
    private readonly Dictionary<SolidColorBrush, double> _origOpacity = new();
    private readonly Dictionary<LinesVisual3D, Color> _origEdgeColors = new();
    private readonly Dictionary<GeometryModel3D, Geometry3D?> _origMeshes = new();
    private readonly Dictionary<LinesVisual3D, Point3DCollection> _origLinePoints = new();
    private readonly List<Visual3D> _sectionCapVisuals = new();

    public void Reset()
    {
        _hiddenEdges.Clear();
        _origOpacity.Clear();
        _origEdgeColors.Clear();
        _origMeshes.Clear();
        _origLinePoints.Clear();
        _sectionCapVisuals.Clear();
    }

    public void ApplyTransparency(IEnumerable<Visual3D> roots, bool transparent)
    {
        foreach (var root in roots)
        {
            WalkMaterials(root, transparent);
            WalkEdges(root, transparent);
        }
        // Auch die aktuell ausgeblendeten Edges aktualisieren — sie werden
        // beim Wieder-Einblenden mit der dann gespeicherten Farbe ins
        // Visual-Tree eingefuegt, also sicherstellen dass sie zur aktuellen
        // Transparenz-Stellung passt.
        foreach (var entry in _hiddenEdges)
            if (entry.Edge is LinesVisual3D lv) UpdateEdgeColor(lv, transparent);
    }

    private void WalkEdges(Visual3D v, bool transparent)
    {
        if (v is not ModelVisual3D mv) return;
        if (mv is LinesVisual3D lv && Visual3DHelpers.GetIsMeshEdge(lv))
            UpdateEdgeColor(lv, transparent);
        foreach (var child in mv.Children) WalkEdges(child, transparent);
    }

    private void UpdateEdgeColor(LinesVisual3D lv, bool transparent)
    {
        if (!_origEdgeColors.ContainsKey(lv))
            _origEdgeColors[lv] = lv.Color;
        lv.Color = transparent ? TransparentEdgeColor : _origEdgeColors[lv];
    }

    public void ApplyEdgeVisibility(IEnumerable<Visual3D> roots, bool visible)
    {
        if (visible)
        {
            // In umgekehrter Index-Reihenfolge wieder einhaengen, damit
            // gespeicherte Indices noch passen.
            foreach (var entry in _hiddenEdges.OrderByDescending(h => h.Index))
            {
                int idx = Math.Min(entry.Index, entry.Parent.Children.Count);
                if (!entry.Parent.Children.Contains(entry.Edge))
                    entry.Parent.Children.Insert(idx, entry.Edge);
            }
            _hiddenEdges.Clear();
        }
        else
        {
            foreach (var root in roots) CollectAndRemoveEdges(root);
        }
    }

    private void CollectAndRemoveEdges(Visual3D v)
    {
        if (v is not ModelVisual3D mv) return;
        for (int i = mv.Children.Count - 1; i >= 0; i--)
        {
            var child = mv.Children[i];
            if (Visual3DHelpers.GetIsMeshEdge(child))
            {
                _hiddenEdges.Add((mv, child, i));
                mv.Children.RemoveAt(i);
            }
            else
            {
                CollectAndRemoveEdges(child);
            }
        }
    }

    private void WalkMaterials(Visual3D v, bool transparent)
    {
        if (v is not ModelVisual3D mv) return;
        if (mv.Content is GeometryModel3D gm)
        {
            ApplyToMaterial(gm.Material, transparent);
            ApplyToMaterial(gm.BackMaterial, transparent);
        }
        foreach (var child in mv.Children) WalkMaterials(child, transparent);
    }

    private void ApplyToMaterial(Material? mat, bool transparent)
    {
        switch (mat)
        {
            case DiffuseMaterial dm when dm.Brush is SolidColorBrush sb:
                ApplyToBrush(sb, transparent);
                break;
            case MaterialGroup mg:
                foreach (var inner in mg.Children) ApplyToMaterial(inner, transparent);
                break;
        }
    }

    private void ApplyToBrush(SolidColorBrush sb, bool transparent)
    {
        // Statische WPF-Brushes (Brushes.Black/White/...) sind frozen und liegen
        // hinter Bemassungslinien, Arrows, BillboardText und Feature-Edges.
        // Skip — Body-Materialien aus BuildBodiesVisual sind frisch konstruiert
        // und damit modifizierbar.
        if (sb.IsFrozen) return;

        if (transparent)
        {
            if (!_origOpacity.ContainsKey(sb)) _origOpacity[sb] = sb.Opacity;
            sb.Opacity = TransparentOpacity;
        }
        else if (_origOpacity.TryGetValue(sb, out var orig))
        {
            sb.Opacity = orig;
        }
    }

    /// Wendet eine Schnittebene auf alle <see cref="Visual3DHelpers.IsBodyRootProperty"/>
    /// markierten Subtrees an. Bodies werden via <see cref="MeshGeometryHelper.Cut"/>
    /// an der Ebene geschnitten, Mesh-Randkurven entlang der Ebene geclippt
    /// (Punktpaare ausserhalb verworfen, kreuzende Paare am Schnitt
    /// interpoliert). Eine halb-transparente gelbe Plane visualisiert die
    /// Schnittebene. Beim Wechsel auf <see cref="SectionMode.None"/> werden
    /// alle Originale wiederhergestellt.
    /// Schneidet Bodies an einer Achsen-aligned Ebene. Walker propagiert
    /// kumuliert die Visual3D-Transform-Kette, damit verschachtelte Komponenten
    /// (z.B. Halter + Spannzange + Schaft mit eigenen Placement-Transformen)
    /// im richtigen Welt-Koordinatensystem geschnitten werden. Pro Body
    /// werden die Cap-Segmente einzeln gesammelt und mit der Body-Diffusefarbe
    /// als Solid-Fill plus weisser Schraffur visualisiert.
    /// Transparent-Modus reduziert die Cap-Fill-Alpha, Schraffur bleibt aber
    /// immer als helle Markierung sichtbar.
    public void ApplySection(IList<Visual3D> roots, SectionMode mode, double position, bool transparent)
    {
        RestoreOriginals();
        RemoveSectionCaps(roots);

        if (mode == SectionMode.None) return;

        // Welt-Bounds via Helix-FindBounds auf top-level Items — beruecksichtigt
        // Visual3D.Transform automatisch, also ergibt sich die Welt-Spanne der
        // Szene egal wie tief verschachtelt. Origin-Achsen werden explizit
        // ausgenommen: sie sind ±10000mm gross und wuerden den Slider-Range
        // dominieren (zusaetzlich zum IBoundsIgnoredVisual3D-Marker, falls
        // FindBounds(Visual3D, Transform3D) den nicht respektiert).
        var bounds = Rect3D.Empty;
        foreach (var root in roots)
        {
            if (root is Visual3DHelpers.OriginAxesVisual3D) continue;
            var b = Visual3DHelper.FindBounds(root, Transform3D.Identity);
            if (!b.IsEmpty) bounds.Union(b);
        }
        if (bounds.IsEmpty) return;

        var (axis, normal) = mode switch
        {
            SectionMode.X => (0, new Vector3D(1, 0, 0)),
            SectionMode.Y => (1, new Vector3D(0, 1, 0)),
            // Z-Schnitt umgedreht: Normal = -Z behaelt die UNTERE Haelfte
            // (z <= cutValue), Slider schiebt den Schnitt von oben nach unten —
            // passt zur "Oben"-Default-Ansicht, der User schaut von oben in
            // den Schnitt rein.
            SectionMode.Z => (2, new Vector3D(0, 0, -1)),
            _ => (0, new Vector3D(1, 0, 0)),
        };

        double min = axis switch { 0 => bounds.X, 1 => bounds.Y, _ => bounds.Z };
        double size = axis switch { 0 => bounds.SizeX, 1 => bounds.SizeY, _ => bounds.SizeZ };
        double clamped = Math.Clamp(position, 0.0, 1.0);
        // Z-Schnitt: Slider geht von oben (Max) nach unten (Min), damit
        // Slider 0 = nichts geschnitten, Slider 1 = alles weggeschnitten —
        // konsistent zur X/Y-Semantik, kombiniert mit Normal=-Z.
        double cutValue = (mode == SectionMode.Z)
            ? min + size - clamped * size
            : min + clamped * size;
        var planePoint = axis switch
        {
            0 => new Point3D(cutValue, 0, 0),
            1 => new Point3D(0, cutValue, 0),
            _ => new Point3D(0, 0, cutValue),
        };

        // Per-Body Cut-Sammler — jeder Body bekommt sein eigenes Set Cap-
        // Segmente plus seine Diffuse-Farbe, damit die Cap-Visualisierung
        // body-spezifisch eingefaerbt werden kann.
        var bodies = new List<BodyCutContext>();
        foreach (var root in roots)
            CutVisualTree(root, planePoint, normal, axis, cutValue, Matrix3D.Identity, null, bodies);

        // Schraffur-Spacing einmal global aus den Modell-Bounds berechnen,
        // nicht pro Cap aus dessen lokaler Extent — sonst aendert sich das
        // Schraffur-Raster beim Slider-Bewegen (jede Cut-Position hat andere
        // Cap-Groesse). So bleibt das Muster ueber alle Slider-Stellungen
        // identisch.
        double globalExtent = Math.Max(bounds.SizeX, Math.Max(bounds.SizeY, bounds.SizeZ));
        double hatchSpacing = Math.Max(0.5, globalExtent * 0.025);

        foreach (var body in bodies)
            AddSectionCap(roots, axis, cutValue, body, transparent, hatchSpacing);
    }

    private sealed class BodyCutContext
    {
        public List<(Point3D A, Point3D B)> CapSegs { get; } = new();
        public Color BodyColor { get; set; } = Color.FromRgb(0x9A, 0x9A, 0xA0);
        public bool ColorSet { get; set; }
    }

    private void RestoreOriginals()
    {
        foreach (var (gm, orig) in _origMeshes)
            gm.Geometry = orig;
        _origMeshes.Clear();

        foreach (var (lv, pts) in _origLinePoints)
            lv.Points = pts;
        _origLinePoints.Clear();
    }

    private void RemoveSectionCaps(IList<Visual3D> roots)
    {
        foreach (var v in _sectionCapVisuals) roots.Remove(v);
        _sectionCapVisuals.Clear();
    }

    /// Walk durch die gesamte Visual3D-Tree-Hierarchie. Akkumuliert
    /// <see cref="ModelVisual3D.Transform"/> entlang der Kette von der
    /// SceneItems-Wurzel zum Mesh-Vertex (= localToWorld-Matrix). Sobald
    /// ein <see cref="Visual3DHelpers.IsBodyRootProperty"/>-Knoten erreicht
    /// wird, beginnt ein neuer <see cref="BodyCutContext"/> der die Cap-
    /// Segmente und die Body-Farbe sammelt. Dieser Kontext wird an alle
    /// Nachfahren weitergereicht — Edge-LinesVisual3D und nested GeometryModel3D
    /// werden alle dem selben Body zugeordnet.
    private void CutVisualTree(Visual3D v, Point3D planePoint, Vector3D normal, int axis, double cutValue,
                               Matrix3D parentToWorld, BodyCutContext? body, List<BodyCutContext> bodies)
    {
        if (v is not ModelVisual3D mv) return;

        var localToWorld = parentToWorld;
        if (mv.Transform != null && !mv.Transform.Value.IsIdentity)
            localToWorld = mv.Transform.Value * parentToWorld;

        if (body == null && Visual3DHelpers.GetIsBodyRoot(mv))
        {
            body = new BodyCutContext();
            bodies.Add(body);
        }

        if (body != null)
        {
            if (mv.Content is GeometryModel3D gm && gm.Geometry is MeshGeometry3D mesh)
            {
                if (!_origMeshes.ContainsKey(gm)) _origMeshes[gm] = mesh;
                if (!body.ColorSet)
                {
                    var c = TryExtractDiffuseColor(gm);
                    if (c != null) { body.BodyColor = c.Value; body.ColorSet = true; }
                }
                try
                {
                    gm.Geometry = CutMesh(mesh, planePoint, normal, body.CapSegs, localToWorld);
                }
                catch { /* Bei degenerierten Meshes Original belassen. */ }
            }
            if (mv is LinesVisual3D lv && Visual3DHelpers.GetIsMeshEdge(lv))
            {
                if (!_origLinePoints.ContainsKey(lv)) _origLinePoints[lv] = lv.Points;
                lv.Points = ClipLinePoints(_origLinePoints[lv], axis, cutValue, localToWorld);
            }
        }

        foreach (var child in mv.Children)
            CutVisualTree(child, planePoint, normal, axis, cutValue, localToWorld, body, bodies);
    }

    private static Color? TryExtractDiffuseColor(GeometryModel3D gm) =>
        ExtractDiffuse(gm.Material) ?? ExtractDiffuse(gm.BackMaterial);

    private static Color? ExtractDiffuse(Material? m)
    {
        switch (m)
        {
            case DiffuseMaterial dm when dm.Brush is SolidColorBrush sb:
                return sb.Color;
            case MaterialGroup mg:
                foreach (var inner in mg.Children)
                {
                    var c = ExtractDiffuse(inner);
                    if (c != null) return c;
                }
                return null;
            default:
                return null;
        }
    }

    /// Sutherland-Hodgman Triangle-Clipping an einer Ebene. Jedes Dreieck
    /// wird zur Inside-Polygon (3 oder 4 Vertices) reduziert und als Fan
    /// triangulieurt. Vertices auf der positiven Seite (n · (p - planePoint) >= 0)
    /// werden behalten, kreuzende Kanten am Schnitt interpoliert. Normalen
    /// werden NICHT uebernommen — WPF errechnet flat-normals aus den
    /// Triangle-Positionen wenn das Geometry-Normals-Collection leer ist.
    /// Sutherland-Hodgman Triangle-Clipping mit Transform-Support. Mesh-
    /// Vertices liegen in Local-Coords; <paramref name="localToWorld"/>
    /// transformiert sie in World, wo die Schnittebene liegt. Distanzen
    /// werden in World gemessen, der resultierende geclippte Mesh bleibt
    /// in Local-Coords (damit die Body-Transform-Hierarchie weiterhin
    /// korrekt rendert), Cap-Segmente werden in World-Coords gespeichert
    /// (sie haengen direkt unter der SceneItems-Wurzel ohne eigene
    /// Transform).
    private static MeshGeometry3D CutMesh(MeshGeometry3D mesh, Point3D planePoint, Vector3D planeNormal,
                                          List<(Point3D A, Point3D B)> capSegs, Matrix3D localToWorld)
    {
        bool hasTransform = !localToWorld.IsIdentity;
        Point3D ToWorld(Point3D p) => hasTransform ? localToWorld.Transform(p) : p;

        var positions = mesh.Positions;
        var triangles = mesh.TriangleIndices;
        var newPositions = new Point3DCollection();
        var newIndices = new System.Windows.Media.Int32Collection();

        double Dist(Point3D pWorld) => (pWorld.X - planePoint.X) * planeNormal.X
                                     + (pWorld.Y - planePoint.Y) * planeNormal.Y
                                     + (pWorld.Z - planePoint.Z) * planeNormal.Z;

        var verts = new (Point3D Local, Point3D World, double Dist)[3];
        var polyLocal = new List<Point3D>(4);
        var polyWorld = new List<Point3D>(4);
        var isIntersect = new List<bool>(4);

        for (int t = 0; t + 2 < triangles.Count; t += 3)
        {
            for (int k = 0; k < 3; k++)
            {
                var local = positions[triangles[t + k]];
                var world = ToWorld(local);
                verts[k] = (local, world, Dist(world));
            }

            polyLocal.Clear();
            polyWorld.Clear();
            isIntersect.Clear();
            for (int i = 0; i < 3; i++)
            {
                var cur = verts[i];
                var next = verts[(i + 1) % 3];
                if (cur.Dist >= 0)
                {
                    polyLocal.Add(cur.Local);
                    polyWorld.Add(cur.World);
                    isIntersect.Add(false);
                }
                if ((cur.Dist >= 0) != (next.Dist >= 0))
                {
                    double tEdge = cur.Dist / (cur.Dist - next.Dist);
                    polyLocal.Add(new Point3D(
                        cur.Local.X + (next.Local.X - cur.Local.X) * tEdge,
                        cur.Local.Y + (next.Local.Y - cur.Local.Y) * tEdge,
                        cur.Local.Z + (next.Local.Z - cur.Local.Z) * tEdge));
                    polyWorld.Add(new Point3D(
                        cur.World.X + (next.World.X - cur.World.X) * tEdge,
                        cur.World.Y + (next.World.Y - cur.World.Y) * tEdge,
                        cur.World.Z + (next.World.Z - cur.World.Z) * tEdge));
                    isIntersect.Add(true);
                }
            }

            if (polyLocal.Count < 3) continue;

            int baseIdx = newPositions.Count;
            foreach (var p in polyLocal) newPositions.Add(p);
            for (int i = 1; i < polyLocal.Count - 1; i++)
            {
                newIndices.Add(baseIdx);
                newIndices.Add(baseIdx + i);
                newIndices.Add(baseIdx + i + 1);
            }

            // Cap-Segmente in World-Coords sammeln.
            for (int i = 0; i < polyLocal.Count; i++)
            {
                int j = (i + 1) % polyLocal.Count;
                if (isIntersect[i] && isIntersect[j])
                    capSegs.Add((polyWorld[i], polyWorld[j]));
            }
        }

        return new MeshGeometry3D
        {
            Positions = newPositions,
            TriangleIndices = newIndices,
        };
    }

    /// Clippt LinesVisual3D-Punktpaare gegen die Schnittebene. Endpunkte
    /// stehen in Local-Coords des umgebenden Visual3D-Subtrees, werden
    /// fuer den Achsen-Vergleich nach World transformiert. Output bleibt
    /// in Local-Coords (interpoliert per gleichem t-Faktor zwischen den
    /// originalen Local-Endpunkten).
    private static Point3DCollection ClipLinePoints(Point3DCollection input, int axis, double cutValue, Matrix3D localToWorld)
    {
        bool hasTransform = !localToWorld.IsIdentity;
        Point3D ToWorld(Point3D p) => hasTransform ? localToWorld.Transform(p) : p;

        var result = new Point3DCollection();
        for (int i = 0; i + 1 < input.Count; i += 2)
        {
            var aL = input[i];
            var bL = input[i + 1];
            var aW = ToWorld(aL);
            var bW = ToWorld(bL);
            double va = AxisValue(aW, axis);
            double vb = AxisValue(bW, axis);
            bool aIn = va >= cutValue;
            bool bIn = vb >= cutValue;
            if (aIn && bIn)
            {
                result.Add(aL); result.Add(bL);
            }
            else if (aIn)
            {
                double t = (cutValue - va) / (vb - va);
                result.Add(aL);
                result.Add(Lerp(aL, bL, t));
            }
            else if (bIn)
            {
                double t = (cutValue - va) / (vb - va);
                result.Add(Lerp(aL, bL, t));
                result.Add(bL);
            }
        }
        return result;
    }

    private static double AxisValue(Point3D p, int axis) =>
        axis == 0 ? p.X : (axis == 1 ? p.Y : p.Z);

    private static Point3D Lerp(Point3D a, Point3D b, double t) =>
        new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);

    /// Baut pro Body eine Schnittflaechen-Visualisierung im Stil einer
    /// technischen Zeichnung: gefuelltes Polygon in Body-Diffusefarbe als
    /// Untergrund, weisse 45deg-Schraffur darueber, plus Anthrazit-Outline.
    /// Im Transparent-Modus bleibt die Solid-Fill als halbtransparente
    /// Flaeche sichtbar (Body-Farbe mit reduzierter Alpha) — die weisse
    /// Schraffur ist immer voll opak und markiert die Schnittebene
    /// eindeutig.
    private void AddSectionCap(IList<Visual3D> roots, int axis, double cutValue,
                               BodyCutContext body, bool transparent, double hatchSpacing)
    {
        var capSegs = body.CapSegs;
        if (capSegs.Count == 0) return;

        // 2D-Projektion: Cut-Achse rauswerfen, in (u,v)-Ebene arbeiten.
        (double u, double v) Proj(Point3D p) => axis switch
        {
            0 => (p.Y, p.Z),
            1 => (p.X, p.Z),
            _ => (p.X, p.Y),
        };
        // Hatch-Punkte werden minimal entlang der Cut-Normale nach +
        // versetzt — vermeidet Z-Fighting mit dem Cap-Solid-Fill, der
        // exakt auf cutValue liegt; ohne Offset entscheidet die GPU pro
        // Triangle wer vorne ist, was zu fleckigem/teilweise sichtbarem
        // Schraffur-Render fuehrt.
        const double zOffset = 0.02;
        Point3D Unproj(double u, double v) => axis switch
        {
            0 => new Point3D(cutValue + zOffset, u, v),
            1 => new Point3D(u, cutValue + zOffset, v),
            _ => new Point3D(u, v, cutValue + zOffset),
        };

        double uMin = double.MaxValue, uMax = double.MinValue;
        double vMin = double.MaxValue, vMax = double.MinValue;
        foreach (var (a, b) in capSegs)
        {
            var (au, av) = Proj(a);
            var (bu, bv) = Proj(b);
            if (au < uMin) uMin = au; if (au > uMax) uMax = au;
            if (bu < uMin) uMin = bu; if (bu > uMax) uMax = bu;
            if (av < vMin) vMin = av; if (av > vMax) vMax = av;
            if (bv < vMin) vMin = bv; if (bv > vMax) vMax = bv;
        }
        double extent = Math.Max(uMax - uMin, vMax - vMin);
        if (extent < 1e-6) return;

        // Solid-Fill als Triangulation der geschlossenen Cap-Loops.
        var fillMesh = TriangulateCap(capSegs, axis, cutValue, extent);
        if (fillMesh != null && fillMesh.TriangleIndices.Count > 0)
        {
            byte alpha = transparent ? TransparentCapAlpha : (byte)255;
            var fillBrush = new SolidColorBrush(Color.FromArgb(
                alpha, body.BodyColor.R, body.BodyColor.G, body.BodyColor.B));
            var fillMat = new DiffuseMaterial(fillBrush);
            var fillModel = new GeometryModel3D
            {
                Geometry = fillMesh,
                Material = fillMat,
                BackMaterial = fillMat,
            };
            var fillVisual = new ModelVisual3D { Content = fillModel };
            _sectionCapVisuals.Add(fillVisual);
            roots.Add(fillVisual);
        }

        // Schraffur — graue 45deg-Linien, Even-Odd-Clip gegen Cap-Outline.
        // Im Transparent-Modus ueberspringen, der User will durch die
        // halbtransparente Cap freie Sicht ohne Schraffur-Stoerlinien.
        var hatchPoints = new Point3DCollection();
        if (!transparent)
        {
            // Spacing kommt vom Aufrufer (global aus Modell-Bounds), bleibt
            // damit ueber Slider-Bewegung konstant. Perp-Anker liegt auf
            // perp=0 (Welt-Diagonale), sodass benachbarte Caps automatisch
            // dasselbe Hatch-Raster teilen.
            double perpStep = hatchSpacing * Math.Sqrt(2);
            double perpMin = -uMax + vMin;
            double perpMax = -uMin + vMax;

            for (double perp = Math.Floor(perpMin / perpStep) * perpStep;
                 perp <= perpMax + perpStep * 0.5;
                 perp += perpStep)
            {
                var crossings = new List<(double s, Point3D P)>();
                foreach (var (a, b) in capSegs)
                {
                    var (au, av) = Proj(a);
                    var (bu, bv) = Proj(b);
                    double denom = (bv - av) - (bu - au);
                    if (Math.Abs(denom) < 1e-9) continue;
                    double tt = (perp - (av - au)) / denom;
                    if (tt < 0 || tt > 1) continue;
                    double u = au + tt * (bu - au);
                    double v = av + tt * (bv - av);
                    double s = (u + v) / Math.Sqrt(2);
                    crossings.Add((s, Unproj(u, v)));
                }
                if (crossings.Count < 2) continue;
                crossings.Sort((x, y) => x.s.CompareTo(y.s));
                for (int i = 0; i + 1 < crossings.Count; i += 2)
                {
                    hatchPoints.Add(crossings[i].P);
                    hatchPoints.Add(crossings[i + 1].P);
                }
            }
        }

        // Outline (Cap-Kontur) immer schwarz fuer scharfe Abgrenzung.
        var outlinePoints = new Point3DCollection(capSegs.Count * 2);
        foreach (var (a, b) in capSegs)
        {
            outlinePoints.Add(a);
            outlinePoints.Add(b);
        }
        var outline = new LinesVisual3D
        {
            Color = SectionOutlineColor,
            Thickness = 1.6,
            Points = outlinePoints,
        };
        _sectionCapVisuals.Add(outline);
        roots.Add(outline);

        if (hatchPoints.Count > 0)
        {
            var hatch = new LinesVisual3D
            {
                Color = SectionHatchColor,
                Thickness = 0.7,
                Points = hatchPoints,
            };
            _sectionCapVisuals.Add(hatch);
            roots.Add(hatch);
        }
    }

    /// Triangulation der Cap-Polygone aus den eingesammelten Outline-
    /// Segmenten. Endpunkte werden quantisiert um Adjacency zu erkennen,
    /// dann werden die Segmente zu geschlossenen Schleifen verkettet.
    /// Jeder Loop wird per Fan-Triangulation vom Centroid trianguliert —
    /// liefert korrekte Triangles fuer konvexe und sternfoermig-konvexe
    /// Polygone (typisch fuer CAD-Schnittflaechen). Bei Loops mit Loechern
    /// (z.B. Schnitt durch ein Rohr) werden Innen- und Aussen-Loop beide
    /// gefuellt — kleiner visueller Kompromiss zugunsten Robustheit.
    private static MeshGeometry3D? TriangulateCap(List<(Point3D A, Point3D B)> segs, int axis,
                                                  double cutValue, double extent)
    {
        if (segs.Count < 3) return null;

        // Quantisierung-Schluessel: 1e-5 der Modell-Diagonale = robust gegen
        // Floating-Point-Drift, fein genug um echte Endpunkt-Identitaet zu
        // erkennen.
        double snap = Math.Max(1e-7, extent * 1e-5);
        long Q(double v) => (long)Math.Round(v / snap);
        (long, long, long) Key(Point3D p) => (Q(p.X), Q(p.Y), Q(p.Z));

        var adj = new Dictionary<(long, long, long), List<int>>();
        for (int i = 0; i < segs.Count; i++)
        {
            var ka = Key(segs[i].A);
            var kb = Key(segs[i].B);
            if (!adj.TryGetValue(ka, out var la)) adj[ka] = la = new List<int>();
            la.Add(i);
            if (!adj.TryGetValue(kb, out var lb)) adj[kb] = lb = new List<int>();
            lb.Add(i);
        }

        var used = new bool[segs.Count];
        var positions = new Point3DCollection();
        var indices = new System.Windows.Media.Int32Collection();

        for (int start = 0; start < segs.Count; start++)
        {
            if (used[start]) continue;

            var loop = new List<Point3D>();
            var (firstA, firstB) = segs[start];
            loop.Add(firstA);
            loop.Add(firstB);
            used[start] = true;
            var startKey = Key(firstA);
            var currentEnd = firstB;
            int safety = segs.Count + 1;

            while (safety-- > 0 && Key(currentEnd) != startKey)
            {
                if (!adj.TryGetValue(Key(currentEnd), out var incident)) break;
                int nextIdx = -1;
                foreach (var idx in incident)
                {
                    if (!used[idx]) { nextIdx = idx; break; }
                }
                if (nextIdx < 0) break;
                used[nextIdx] = true;
                var (na, nb) = segs[nextIdx];
                var nextEnd = Key(na) == Key(currentEnd) ? nb : na;
                loop.Add(nextEnd);
                currentEnd = nextEnd;
            }

            if (loop.Count < 3) continue;
            if (Key(loop[^1]) == Key(loop[0])) loop.RemoveAt(loop.Count - 1);
            if (loop.Count < 3) continue;

            EarClipTriangulate(loop, axis, positions, indices);
        }

        if (positions.Count < 3) return null;
        return new MeshGeometry3D
        {
            Positions = positions,
            TriangleIndices = indices,
        };
    }

    /// Ear-Clipping fuer ein einfaches (nicht-selbstschneidendes) Polygon.
    /// Robust auch fuer nicht-konvexe Loops mit Einbuchtungen — z.B.
    /// V-Nuten am Halter, die bei Fan-Triangulation vom Centroid Artefakte
    /// erzeugen wuerden. Polygon wird in 2D projiziert (Cut-Achse droppen),
    /// Winding ueber die Signed Area normalisiert auf CCW, dann wiederholt
    /// die "Ohren" (konvexe Vertex deren Triangle zu prev/next keinen
    /// anderen Polygon-Vertex enthaelt) abgeknippt.
    private static void EarClipTriangulate(List<Point3D> loop, int axis,
        Point3DCollection positions, System.Windows.Media.Int32Collection indices)
    {
        int n = loop.Count;
        if (n < 3) return;

        var v2 = new (double u, double v)[n];
        for (int i = 0; i < n; i++)
        {
            v2[i] = axis switch
            {
                0 => (loop[i].Y, loop[i].Z),
                1 => (loop[i].X, loop[i].Z),
                _ => (loop[i].X, loop[i].Y),
            };
        }

        // Signed Area > 0 → CCW; < 0 → CW. Wir wollen einheitlich CCW
        // arbeiten, damit das Cross-Product-Vorzeichen "konvexer Vertex"
        // konsistent ist.
        double area = 0;
        for (int i = 0; i < n; i++)
        {
            var a = v2[i];
            var b = v2[(i + 1) % n];
            area += a.u * b.v - b.u * a.v;
        }
        bool reverse = area < 0;

        var idxList = new List<int>(n);
        if (reverse) for (int i = n - 1; i >= 0; i--) idxList.Add(i);
        else for (int i = 0; i < n; i++) idxList.Add(i);

        int baseIdx = positions.Count;
        foreach (var p in loop) positions.Add(p);

        int safety = n * n + 10;
        while (idxList.Count > 3 && safety-- > 0)
        {
            bool foundEar = false;
            int count = idxList.Count;
            for (int i = 0; i < count; i++)
            {
                int prev = idxList[(i - 1 + count) % count];
                int curr = idxList[i];
                int next = idxList[(i + 1) % count];
                var pp = v2[prev];
                var pc = v2[curr];
                var pn = v2[next];

                // Konvexitaets-Test (CCW-Polygon → cross > 0 = konvexer Vertex).
                double cross = (pc.u - pp.u) * (pn.v - pp.v) - (pc.v - pp.v) * (pn.u - pp.u);
                if (cross <= 0) continue;

                // Liegt ein anderer Polygon-Vertex IN diesem Triangle?
                bool blocked = false;
                for (int j = 0; j < count; j++)
                {
                    int idx = idxList[j];
                    if (idx == prev || idx == curr || idx == next) continue;
                    if (PointInTriangle(v2[idx], pp, pc, pn)) { blocked = true; break; }
                }
                if (blocked) continue;

                indices.Add(baseIdx + prev);
                indices.Add(baseIdx + curr);
                indices.Add(baseIdx + next);
                idxList.RemoveAt(i);
                foundEar = true;
                break;
            }
            if (!foundEar) break;
        }

        if (idxList.Count == 3)
        {
            indices.Add(baseIdx + idxList[0]);
            indices.Add(baseIdx + idxList[1]);
            indices.Add(baseIdx + idxList[2]);
        }
    }

    private static bool PointInTriangle((double u, double v) p,
                                        (double u, double v) a,
                                        (double u, double v) b,
                                        (double u, double v) c)
    {
        double Sign((double u, double v) x, (double u, double v) y, (double u, double v) z)
            => (x.u - z.u) * (y.v - z.v) - (y.u - z.u) * (x.v - z.v);

        double d1 = Sign(p, a, b);
        double d2 = Sign(p, b, c);
        double d3 = Sign(p, c, a);
        bool neg = d1 < 0 || d2 < 0 || d3 < 0;
        bool pos = d1 > 0 || d2 > 0 || d3 > 0;
        return !(neg && pos);
    }
}
