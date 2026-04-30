using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HelixToolkit.Wpf;
using MdmTooling.Core.Formats;
using MdmTooling.Data.Repositories;
using MdmTooling.Data.Entities;
using MdmTooling.Gtc;
using MdmTooling.Gtc.Mapping;
using MdmTooling.Gtc.Stacker;
using MdmTooling.Viewer.Services;

namespace MdmTooling.Viewer.ViewModels;

public partial class AssemblyDetailVm : ObservableObject
{
    private readonly Func<AssemblyRepository> _repoFactory;
    private readonly PartFileResolver _resolver;
    private readonly AppPaths _paths;
    private readonly MdmPrtReader _prtReader = new();
    private readonly AsmBuildReader _asmReader = new();

    public ObservableCollection<Visual3D> SceneItems { get; } = new();
    public ObservableCollection<ChildRowVm> Children { get; } = new();

    // Maps a row to all visuals belonging to it. Wendeplatten multi-copy inserts and
    // AsmBuild-derived duplicates both end up with multiple visuals; bucketing by row
    // (instead of by CompId string) lets a duplicate row's edited translate propagate
    // only to its own visual, while a Wendeplatte row still moves all its copies.
    private readonly Dictionary<ChildRowVm, List<ModelVisual3D>> _visualsByRow = new();
    private readonly Dictionary<ChildRowVm, (double x, double y, double z)> _origTranslate = new();
    private readonly Dictionary<ChildRowVm, (double rx, double ry, double rz)> _origRotation = new();
    private bool _suppressRowEvents;

    /// Stacker-input key for a given (CompId, copy). Copy=1 → bare CompId (so existing
    /// behavior is unchanged). Copy≥2 → "{CompId}~{copy}", which the AssemblyStacker
    /// treats as a distinct component (its transforms dict is keyed by CompId), so two
    /// copies of the same Verlängerung get two adjacent stack positions instead of one.
    /// The "~" separator avoids collision with the "#N" suffix used by the stacker for
    /// Wendeplatten multi-copy mount-inserts.
    private static string StackerKey(string compIdTrim, int copy)
        => copy <= 1 ? compIdTrim : $"{compIdTrim}~{copy}";

    [ObservableProperty] private string title = "(no assembly selected)";
    [ObservableProperty] private string info = "";
    [ObservableProperty] private string stepCoverage = "";
    [ObservableProperty] private BitmapImage? thumbnail;
    [ObservableProperty] private string exportStatus = "";
    [ObservableProperty] private string? selectedManufactId;
    [ObservableProperty] private bool showDimension = true;
    [ObservableProperty] private bool showOrigin;
    [ObservableProperty] private ChildRowVm? selectedChild;

    private double _oalValue;
    private double _lfValue;            // Vorspannlänge = OAL_asm - LF_Halter (Auskraglänge)
    private double _dcValue;            // Schneidendurchmesser (Cutter)
    private double _dcxValue;           // Aussendurchmesser (Cutter, falls ≠ DC)
    private double _apmxValue;          // Schneidenlänge (Cutter, MDM-Label "Schneidenlänge(APMX)")
    private double _luValue;            // Max. Tiefe (Cutter, LU)
    private double _zefpValue;          // Zähnezahl (Cutter)
    private double _kaprValue;          // Winkel a / Anstellwinkel (Cutter)
    private double _radialExtent;
    private ModelVisual3D? _dimensionVisual;
    private Visual3D? _originVisual;

    public AssemblyDetailVm(Func<AssemblyRepository> repoFactory, PartFileResolver resolver, AppPaths paths)
    {
        _repoFactory = repoFactory;
        _resolver = resolver;
        _paths = paths;
    }

    public async Task LoadAsync(AssemblyRowVm? asm)
    {
        // Detach any previous PropertyChanged handlers to avoid leaks/double-fires.
        foreach (var oldRow in Children) oldRow.PropertyChanged -= OnChildRowChanged;
        SceneItems.Clear();
        Children.Clear();
        _visualsByRow.Clear();
        _origTranslate.Clear();
        _origRotation.Clear();
        _dimensionVisual = null;
        _originVisual = null;
        _oalValue = 0;
        _lfValue = 0;
        _dcValue = 0;
        _dcxValue = _apmxValue = _luValue = _zefpValue = _kaprValue = 0;
        _radialExtent = 0;
        SelectedChild = null;
        Thumbnail = null;
        ExportStatus = "";

        if (asm is null) { Title = "(no assembly selected)"; Info = ""; StepCoverage = ""; SelectedManufactId = null; return; }

        SelectedManufactId = asm.ManufactId;
        Title = $"{asm.ManufactId} — {asm.Description}";

        var thumbPath = _resolver.FindAssemblyThumbnail(asm.ManufactId);
        if (thumbPath != null) Thumbnail = LoadBitmap(thumbPath);

        var repo = _repoFactory();
        var loaded = await repo.LoadAsync(asm.ManufactId);
        if (loaded is null) { Info = "DB load failed."; return; }

        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Group: {loaded.Assembly.GroupId}/{loaded.Assembly.SubGroup}   Auto_ID: {loaded.Assembly.Auto_ID}");
        sb.AppendLine($"Weight: {loaded.Assembly.Weight}   Design: {loaded.Assembly.Design?.Trim()}");
        sb.Append($"Children: {loaded.Children.Count}");
        Info = sb.ToString();

        int withStep = 0;
        int withDxf  = 0;

        // ---- AsmBuild reconciliation ---------------------------------------------------
        // The .AsmBuild file (CAD/legacy-tool-maintained) is the source of truth for the
        // physical component stack. ToolAsmComps may be out of sync — its composite PK
        // (AsmNoId, PosIndex, CompId) means the legacy importer can silently lose a row
        // when two duplicates were written with the same PosIndex. Example: ASM 626.111;5
        // has 2× Verlängerung 331.111 in the .AsmBuild file but only 1× in ToolAsmComps.
        // To show this correctly without modifying the DB, count occurrences in both
        // sources and inject synthetic ChildRowVm + stacker inputs for each missing copy.
        var asmCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var asmBuildPath = _resolver.FindAsmBuild(asm.ManufactId);
        if (asmBuildPath != null)
        {
            try
            {
                var asmDoc = _asmReader.Read(asmBuildPath);
                foreach (var ch in asmDoc.Children)
                {
                    var k = ch.PartNumber.Trim();
                    asmCounts.TryGetValue(k, out var n);
                    asmCounts[k] = n + 1;
                }
            }
            catch { /* unreadable AsmBuild → fall back to DB-only behavior */ }
        }
        var dbCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in loaded.Children)
        {
            var k = c.CompId.Trim();
            dbCounts.TryGetValue(k, out var n);
            dbCounts[k] = n + 1;
        }

        // Build merged child list: DB rows in original order, with synthetic AsmBuild
        // duplicates appended right after the LAST DB occurrence of any CompId where
        // AsmBuild count > DB count. Each entry carries a Copy index (1 = original).
        var seenCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var merged = new List<(AssemblyChildRow Row, int Copy, bool FromAsm)>();
        foreach (var c in loaded.Children)
        {
            var k = c.CompId.Trim();
            seenCount.TryGetValue(k, out var n);
            n++;
            seenCount[k] = n;
            merged.Add((c, n, false));

            int dbCount = dbCounts[k];
            if (n == dbCount && asmCounts.TryGetValue(k, out var asmCount) && asmCount > dbCount)
            {
                for (int i = 1; i <= asmCount - dbCount; i++)
                    merged.Add((c, dbCount + i, true));
            }
        }
        // --------------------------------------------------------------------------------

        // Load bounding boxes + Vals per child. stackInfos carries the row VM so each
        // placement can be mapped back to the right row (necessary because multiple rows
        // can share the same CompId after AsmBuild reconciliation).
        var stackInfos = new List<(ChildRowVm RowVm, AssemblyChildRow DbRow, int Copy,
                                    MdmTooling.Core.Models.MdmPrtDocument Doc,
                                    IReadOnlyList<float?> Vals)>();
        var asmIdTrim = loaded.Assembly.Manufact_ID.Trim();
        var rowByStackerKey = new Dictionary<string, ChildRowVm>(StringComparer.OrdinalIgnoreCase);
        // True self-reference is rare: only when CompId is *literally* the full assembly id
        // (e.g. "ASM 615.301;1"). The bare id "615.301" is usually a *different* real component
        // (e.g. the boring bar inside the Kaiser tool) — we must NOT filter that.

        foreach (var (c, copy, fromAsm) in merged)
        {
            var step = _resolver.FindStepFile(c.CompId);
            var mesh = _resolver.FindMdmPrt(c.CompId);
            var dxf  = _resolver.FindDxf(c.CompId);
            // Coverage-Stats zählen physische Komponenten (jede Kopie = eigenes Teil).
            if (step != null) withStep++;
            if (dxf  != null) withDxf++;
            var rowVm = new ChildRowVm
            {
                PosIndex = c.PosIndex,
                CompId = c.CompId,
                GroupNo = c.GroupNo,
                SubGroup = c.SubGroup,
                Description = c.Component?.Description?.Trim(),
                HasStep = step != null,
                HasMesh = mesh != null,
                HasDxf = dxf != null,
                StepPath = step,
                MeshPath = mesh,
                DxfPath = dxf,
                ToolComp = c.Component,
                Copy = copy,
                FromAsmBuild = fromAsm,
            };
            Children.Add(rowVm);

            // Skip true self-reference (assembly listing itself with the FULL id).
            var compIdTrim = c.CompId.Trim();
            var isSelfRef = string.Equals(compIdTrim, asmIdTrim, StringComparison.OrdinalIgnoreCase);

            if (mesh != null && !isSelfRef)
            {
                try
                {
                    var doc = _prtReader.Read(mesh, decodeMesh: true);
                    if (!doc.BoundingBox.IsEmpty)
                    {
                        var vals = ExtractVals(c.Component, null);
                        stackInfos.Add((rowVm, c, copy, doc, vals));
                        rowByStackerKey[StackerKey(compIdTrim, copy)] = rowVm;
                    }
                }
                catch { /* unreadable, skip */ }
            }
        }

        StepCoverage = $"STEP coverage: {withStep}/{merged.Count}   |   DXF coverage: {withDxf}/{merged.Count}";
        asm.ChildrenCount = merged.Count;
        asm.ChildrenWithStep = withStep;
        asm.ChildrenWithDxf = withDxf;
        asm.CoverageEvaluated = true;

        // Place all children via the stacker. Synthetic copies pass "{CompId}~{copy}" so
        // the stacker's CompId-keyed transforms dict gives each its own position; the
        // cumulative cursor advances by NominalLength per copy → two extensions stack.
        var mapping = PropertyMappingLoader.Load(_paths.PropertyMapping);
        var asmVals = ExtractVals(null, loaded.Assembly);
        var ctx = new AssemblyStacker.AssemblyContext(loaded.Assembly.GroupId, asmVals);
        var stacker = new AssemblyStacker(mapping, loaded.MountInserts, ctx);
        var placements = stacker.Place(stackInfos.Select(s => new AssemblyStacker.ChildInput(
            s.DbRow.PosIndex,
            StackerKey(s.DbRow.CompId.Trim(), s.Copy),
            s.Doc.BoundingBox,
            s.Vals,
            s.DbRow.GroupNo,
            s.DbRow.SubGroup,
            s.DbRow.Component?.Description?.Trim(),
            s.DbRow.Component?.KeyWord?.Trim(),
            s.DbRow.Component?.ClampMe?.Trim())));

        // docMap is keyed by stacker key — each copy points to the same Doc reference.
        var docMap = stackInfos.ToDictionary(
            s => StackerKey(s.DbRow.CompId.Trim(), s.Copy),
            s => s.Doc,
            StringComparer.OrdinalIgnoreCase);

        // First placement per stacker key is the "origin" copy whose row gets the
        // initial TranslateX/Y/Z. Wendeplatten multi-copy mount-inserts emit multiple
        // placements that all collapse to the same key (after stripping "#N"), so only
        // the first sets the row; the rest just add visuals.
        var firstSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var p in placements)
        {
            var key = p.CompId.Trim();
            // Strip "#N" suffix used by the stacker for Wendeplatten multi-copy inserts.
            // (AsmBuild duplicates use "~N" instead, which is preserved as part of the key.)
            var hashIdx = key.IndexOf('#');
            if (hashIdx > 0) key = key.Substring(0, hashIdx);
            if (!docMap.TryGetValue(key, out var doc)) continue;

            var visual = AddChildWithTransform(p.CompId, doc, p.TranslateX, p.TranslateY, p.TranslateZ,
                                                p.RotXDeg, p.RotYDeg, p.RotZDeg);
            if (rowByStackerKey.TryGetValue(key, out var row))
            {
                if (visual is ModelVisual3D mv)
                {
                    if (!_visualsByRow.TryGetValue(row, out var list))
                        _visualsByRow[row] = list = new List<ModelVisual3D>();
                    list.Add(mv);
                }

                if (firstSeen.Add(key))
                {
                    _suppressRowEvents = true;
                    row.TranslateX = Math.Round(p.TranslateX, 3);
                    row.TranslateY = Math.Round(p.TranslateY, 3);
                    row.TranslateZ = Math.Round(p.TranslateZ, 3);
                    row.RotXDeg = Math.Round(p.RotXDeg, 3);
                    row.RotYDeg = Math.Round(p.RotYDeg, 3);
                    row.RotZDeg = Math.Round(p.RotZDeg, 3);
                    _origTranslate[row] = (row.TranslateX, row.TranslateY, row.TranslateZ);
                    _origRotation[row]  = (row.RotXDeg, row.RotYDeg, row.RotZDeg);
                    _suppressRowEvents = false;
                    row.PropertyChanged += OnChildRowChanged;
                }
            }
        }

        // OAL = geometrischer max Tip + radial extent für Maßlinien-Offset.
        // Während desselben Loops merken wir uns die Werkzeugspitze (toolTipX) für
        // Component-Level-Maße (Schneidenlänge / Gesamtlänge).
        double maxTip = 0, maxRadial = 0;
        foreach (var p in placements)
        {
            var key = p.CompId.Trim();
            var hashIdx = key.IndexOf('#');
            if (hashIdx > 0) key = key.Substring(0, hashIdx);
            if (!docMap.TryGetValue(key, out var doc)) continue;
            var bb = doc.BoundingBox;
            var tip = p.TranslateX + bb.MaxX;
            if (tip > maxTip) maxTip = tip;
            maxRadial = Math.Max(maxRadial,
                Math.Max(Math.Max(Math.Abs(bb.MinY), Math.Abs(bb.MaxY)),
                         Math.Max(Math.Abs(bb.MinZ), Math.Abs(bb.MaxZ))));
        }
        _oalValue = maxTip;
        _radialExtent = maxRadial;

        // Assembly-spezifische Maße aus property_mapping.json — eine universelle
        // Val→Property-Tabelle, gematcht gegen ToolAssembly.Val*:
        //   dc_val → ASM.Val[N] (Schneidendurchmesser an der Spitze)
        // Component-spezifische Maße (Schneidenlänge, Gesamtlänge) → ComponentDetailVm.
        var asmGm = mapping.FindAssembly();
        _dcValue = ResolveValSlot(asmGm?.DcVal, asmVals) ?? 0;

        // Vorspannlänge / Auskraglänge = OAL_asm − (LF Halter + LF Spannmutter + ZINS Spannzange).
        // Hauptaufnahme = adaptive_item mit dem höchsten PosIndex (= maschinenseitig).
        // - Spannmutter (3:61, ADCNUT) Val4 = LF = Protrusion vor Halter-Stirn.
        //   Beispiel ER-32 (3432.20000): Val4=4.5 → effektive Halter-Stirn 4.5mm vorne.
        // - Spannzange (3:50, ADPCL) Val5 = ZINS = Tool-Insertion-Offset.
        //   Beispiel Gewindebohrzange ER-25 (1425.10000): Val5=-4 → tap reference
        //   ist 4mm INTERN (verkürzt effektive Halter-Stirn um 4mm).
        // Beispiel ASM EP2051302-M10;1: holder.LF=100, Spannmutter.LF=0, Spannzange.ZINS=-4
        //   → effective=96, Vorspannlänge=161-96=65.
        // Beispiel ASM P5279501;3: holder.LF=80, Spannmutter.LF=4.5, Spannzange.ZINS=0
        //   → effective=84.5, Vorspannlänge=114.5-84.5=30.
        double holderLf = 0;
        double spannmutterLf = 0;
        double spannzangeZins = 0;
        var spannmutterRow = Children
            .FirstOrDefault(r => r.ToolComp != null && r.GroupNo == 3 && r.SubGroup == 61);
        if (spannmutterRow?.ToolComp is { } spannmutterComp
            && mapping.Groups.TryGetValue("3:61", out var spannmutterGm))
        {
            var spannmutterVals = ExtractVals(spannmutterComp, null);
            spannmutterLf = ResolveByPropertyName(spannmutterGm, spannmutterVals, "LF") ?? 0;
        }
        var spannzangeRow = Children
            .FirstOrDefault(r => r.ToolComp != null && r.GroupNo == 3 && r.SubGroup == 50);
        if (spannzangeRow?.ToolComp is { } spannzangeComp
            && mapping.Groups.TryGetValue("3:50", out var spannzangeGm))
        {
            var spannzangeVals = ExtractVals(spannzangeComp, null);
            spannzangeZins = ResolveByPropertyName(spannzangeGm, spannzangeVals, "ZINS") ?? 0;
        }
        var holderRow = Children
            .Where(r => r.ToolComp != null)
            .OrderByDescending(r => r.PosIndex)
            .FirstOrDefault(r =>
            {
                var k = $"{r.GroupNo ?? -1}:{r.SubGroup ?? 0}";
                return mapping.Groups.TryGetValue(k, out var gm)
                    && string.Equals(gm.ToolType, "adaptive_item", StringComparison.OrdinalIgnoreCase);
            });
        if (holderRow?.ToolComp != null)
        {
            var hKey = $"{holderRow.GroupNo ?? -1}:{holderRow.SubGroup ?? 0}";
            if (mapping.Groups.TryGetValue(hKey, out var holderGm))
            {
                var hVals = ExtractVals(holderRow.ToolComp, null);
                holderLf = ResolveByPropertyName(holderGm, hVals, "LF") ?? 0;
            }
        }
        var effectiveHolderLf = holderLf + spannmutterLf + spannzangeZins;
        _lfValue = (effectiveHolderLf > 0 && effectiveHolderLf < _oalValue) ? (_oalValue - effectiveHolderLf) : 0;

        UpdateDimensionVisual();

        SceneItems.Add(LightingHelper.CreateCadLightRig());

        // Initiale Selektion: Halter (= höchster PosIndex) — der Component-Viewer
        // zeigt damit direkt nach Assembly-Wahl das Aufnahme-Bauteil.
        SelectedChild = Children.OrderByDescending(r => r.PosIndex).FirstOrDefault();
    }

    private static double? ResolveValSlot(string? slot, IReadOnlyList<float?> vals)
    {
        if (string.IsNullOrEmpty(slot) || !slot.StartsWith("Val", StringComparison.OrdinalIgnoreCase)) return null;
        if (!int.TryParse(slot.AsSpan(3), out var idx)) return null;
        if (idx < 1 || idx > vals.Count) return null;
        return vals[idx - 1];
    }

    private static double? ResolveByPropertyName(GroupMapping gm, IReadOnlyList<float?> vals, string propName)
    {
        if (gm.ValueToProperty == null) return null;
        foreach (var kv in gm.ValueToProperty)
        {
            if (string.Equals(kv.Value, propName, StringComparison.OrdinalIgnoreCase))
                return ResolveValSlot(kv.Key, vals);
        }
        return null;
    }

    partial void OnShowDimensionChanged(bool value) => UpdateDimensionVisual();
    partial void OnShowOriginChanged(bool value) => UpdateOriginVisual();

    private void UpdateOriginVisual()
    {
        if (_originVisual != null) { SceneItems.Remove(_originVisual); _originVisual = null; }
        if (!ShowOrigin) return;
        _originVisual = Visual3DHelpers.BuildOriginAxes();
        SceneItems.Add(_originVisual);
    }

    private void UpdateDimensionVisual()
    {
        if (_dimensionVisual != null)
        {
            SceneItems.Remove(_dimensionVisual);
            _dimensionVisual = null;
        }
        if (!ShowDimension || _oalValue <= 0) return;

        var root = new ModelVisual3D();
        double arrowLen  = Math.Max(3.0, _oalValue * 0.025);
        double arrowDiam = Math.Max(0.6, arrowLen * 0.35);

        // CAD-Konvention: längstes Maß außen, kürzeres innen.
        double zVorspann = _radialExtent + 18.0;
        double zOal      = _radialExtent + 36.0;

        Visual3DHelpers.AddAxialDim(root, 0, _oalValue, zOal,
            $"OAL {_oalValue:F2} mm", arrowLen, arrowDiam);

        if (_lfValue > 0 && _lfValue < _oalValue)
            Visual3DHelpers.AddAxialDim(root, _oalValue - _lfValue, _oalValue, zVorspann,
                $"Vorspannlänge {_lfValue:F2} mm", arrowLen, arrowDiam);

        if (_dcValue > 0)
            Visual3DHelpers.AddDiameterDim(root, _oalValue + arrowLen * 2, _dcValue,
                $"Ø{_dcValue:F2} mm", arrowLen, arrowDiam);

        _dimensionVisual = root;
        SceneItems.Add(_dimensionVisual);
    }

    private static IReadOnlyList<float?> ExtractVals(ToolComp? comp, ToolAssembly? asm)
    {
        var arr = new float?[25];
        if (comp != null)
        {
            arr[0]  = comp.Val1;  arr[1]  = comp.Val2;  arr[2]  = comp.Val3;  arr[3]  = comp.Val4;  arr[4]  = comp.Val5;
            arr[5]  = comp.Val6;  arr[6]  = comp.Val7;  arr[7]  = comp.Val8;  arr[8]  = comp.Val9;  arr[9]  = comp.Val10;
            arr[10] = comp.Val11; arr[11] = comp.Val12; arr[12] = comp.Val13; arr[13] = comp.Val14; arr[14] = comp.Val15;
            arr[15] = comp.Val16; arr[16] = comp.Val17; arr[17] = comp.Val18; arr[18] = comp.Val19; arr[19] = comp.Val20;
            arr[20] = comp.Val21; arr[21] = comp.Val22; arr[22] = comp.Val23; arr[23] = comp.Val24; arr[24] = comp.Val25;
        }
        else if (asm != null)
        {
            arr[0]  = asm.Val1;  arr[1]  = asm.Val2;  arr[2]  = asm.Val3;  arr[3]  = asm.Val4;  arr[4]  = asm.Val5;
            arr[5]  = asm.Val6;  arr[6]  = asm.Val7;  arr[7]  = asm.Val8;  arr[8]  = asm.Val9;  arr[9]  = asm.Val10;
            arr[10] = asm.Val11; arr[11] = asm.Val12; arr[12] = asm.Val13; arr[13] = asm.Val14; arr[14] = asm.Val15;
            arr[15] = asm.Val16; arr[16] = asm.Val17; arr[17] = asm.Val18; arr[18] = asm.Val19; arr[19] = asm.Val20;
            arr[20] = asm.Val21; arr[21] = asm.Val22; arr[22] = asm.Val23; arr[23] = asm.Val24; arr[24] = asm.Val25;
        }
        return arr;
    }

    /// Adds the child mesh/bbox to the scene and returns the created Visual3D so
    /// callers can index it for later transform updates (live-edit of X/Y/Z).
    private Visual3D? AddChildWithTransform(string compId, MdmTooling.Core.Models.MdmPrtDocument doc,
                                            double tx, double ty, double tz,
                                            double rotXDeg = 0, double rotYDeg = 0, double rotZDeg = 0)
    {
        var bb = doc.BoundingBox;
        var color = ColorForId(compId);
        var transform = BuildTransform(tx, ty, tz, rotXDeg, rotYDeg, rotZDeg);

        Visual3D? visual = null;
        // Per-Body-Mesh mit Diffuse-Farben aus MdmPrt; fallback = Hash-Farbe.
        var bodiesVisual = Visual3DHelpers.BuildBodiesVisual(doc, color);
        if (bodiesVisual is ModelVisual3D mvBodies && mvBodies.Children.Count > 0)
        {
            mvBodies.Transform = transform;
            visual = mvBodies;
        }
        else if (doc.Mesh is { Decoded: true } mesh && mesh.Positions.Length > 0)
        {
            var geom = BuildMeshGeometry(mesh);
            var brush = new SolidColorBrush(color);
            visual = new ModelVisual3D
            {
                Content = new GeometryModel3D
                {
                    Geometry = geom,
                    Material = LightingHelper.CreateMetalMaterial(brush),
                    BackMaterial = LightingHelper.CreateMetalMaterial(brush),
                },
                Transform = transform,
            };
        }
        else
        {
            // Fallback: visible bounding-box wireframe + translucent box.
            var rect = new Rect3D(bb.MinX, bb.MinY, bb.MinZ, bb.SizeX, bb.SizeY, bb.SizeZ);
            var maxExtent = Math.Max(bb.SizeX, Math.Max(bb.SizeY, bb.SizeZ));
            SceneItems.Add(new BoundingBoxVisual3D
            {
                BoundingBox = rect,
                Diameter = Math.Max(0.3, maxExtent / 120.0),
                Transform = transform,
            });
            var center = new Point3D((bb.MinX + bb.MaxX) / 2, (bb.MinY + bb.MaxY) / 2, (bb.MinZ + bb.MaxZ) / 2);
            var fallbackBrush = new SolidColorBrush(Color.FromArgb(150, color.R, color.G, color.B));
            visual = new ModelVisual3D
            {
                Content = new GeometryModel3D
                {
                    Geometry = Visual3DHelpers.BuildBoxMesh(center, bb.SizeX, bb.SizeY, bb.SizeZ),
                    Material = LightingHelper.CreateMetalMaterial(fallbackBrush),
                    BackMaterial = LightingHelper.CreateMetalMaterial(fallbackBrush),
                },
                Transform = transform,
            };
        }
        if (visual != null) SceneItems.Add(visual);
        return visual;
    }

    /// Called whenever a ChildRowVm property changes (X/Y/Z edited in the DataGrid).
    /// Computes the delta against the originally-placed translation and shifts every
    /// visual associated with that CompId by that delta.
    private void OnChildRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_suppressRowEvents) return;
        if (sender is not ChildRowVm row) return;
        bool isTranslate = e.PropertyName is nameof(ChildRowVm.TranslateX) or nameof(ChildRowVm.TranslateY) or nameof(ChildRowVm.TranslateZ);
        bool isRotate    = e.PropertyName is nameof(ChildRowVm.RotXDeg)    or nameof(ChildRowVm.RotYDeg)    or nameof(ChildRowVm.RotZDeg);
        if (!isTranslate && !isRotate) return;

        if (!_visualsByRow.TryGetValue(row, out var visuals)) return;

        if (isTranslate)
        {
            if (!_origTranslate.TryGetValue(row, out var orig)) return;
            double dx = row.TranslateX - orig.x;
            double dy = row.TranslateY - orig.y;
            double dz = row.TranslateZ - orig.z;

            foreach (var mv in visuals)
            {
                if (mv.Transform is not Transform3DGroup grp) continue;
                for (int i = grp.Children.Count - 1; i >= 0; i--)
                {
                    if (grp.Children[i] is TranslateTransform3D tt)
                    {
                        grp.Children[i] = new TranslateTransform3D(tt.OffsetX + dx, tt.OffsetY + dy, tt.OffsetZ + dz);
                        break;
                    }
                }
            }
            _origTranslate[row] = (row.TranslateX, row.TranslateY, row.TranslateZ);
        }
        else // isRotate
        {
            if (!_origRotation.TryGetValue(row, out var orig)) return;
            double drx = row.RotXDeg - orig.rx;
            double dry = row.RotYDeg - orig.ry;
            double drz = row.RotZDeg - orig.rz;

            foreach (var mv in visuals)
            {
                if (mv.Transform is not Transform3DGroup grp) continue;
                // Erste 3 Children sind RotX/Y/Z (siehe BuildTransform).
                // Per-Kopie-Ausgangswinkel werden um das User-Delta verschoben,
                // damit z.B. eine Wendeplatte mit 5 Kopien (versch. RotX) als Ganzes
                // weiterrotiert.
                ApplyRotationDelta(grp, axis: new Vector3D(1,0,0), delta: drx);
                ApplyRotationDelta(grp, axis: new Vector3D(0,1,0), delta: dry);
                ApplyRotationDelta(grp, axis: new Vector3D(0,0,1), delta: drz);
            }
            _origRotation[row] = (row.RotXDeg, row.RotYDeg, row.RotZDeg);
        }
    }

    private static void ApplyRotationDelta(Transform3DGroup grp, Vector3D axis, double delta)
    {
        if (delta == 0) return;
        for (int i = 0; i < grp.Children.Count; i++)
        {
            if (grp.Children[i] is RotateTransform3D rt
                && rt.Rotation is AxisAngleRotation3D aa
                && aa.Axis.X == axis.X && aa.Axis.Y == axis.Y && aa.Axis.Z == axis.Z)
            {
                grp.Children[i] = new RotateTransform3D(new AxisAngleRotation3D(axis, aa.Angle + delta));
                return;
            }
        }
    }

    private void AddChildBoundingBox(string compId, string meshPath)
    {
        try
        {
            // Try decoding the real mesh first; fall back to bounding box if not possible.
            var doc = _prtReader.Read(meshPath, decodeMesh: true);
            var bb = doc.BoundingBox;
            if (bb.IsEmpty) return;

            var color = ColorForId(compId);

            if (doc.Mesh is { Decoded: true } mesh && mesh.Positions.Length > 0)
            {
                var geom = BuildMeshGeometry(mesh);
                var brush = new SolidColorBrush(color);
                SceneItems.Add(new ModelVisual3D
                {
                    Content = new GeometryModel3D
                    {
                        Geometry = geom,
                        Material = LightingHelper.CreateMetalMaterial(brush),
                        BackMaterial = LightingHelper.CreateMetalMaterial(brush),
                    },
                });
                return;
            }

            // Fallback: visible bounding-box wireframe + clearly tinted box for multi-body files.
            var rect = new Rect3D(bb.MinX, bb.MinY, bb.MinZ, bb.SizeX, bb.SizeY, bb.SizeZ);
            var maxExtent = Math.Max(bb.SizeX, Math.Max(bb.SizeY, bb.SizeZ));
            SceneItems.Add(new BoundingBoxVisual3D
            {
                BoundingBox = rect,
                Diameter = Math.Max(0.3, maxExtent / 120.0),
            });
            var center = new Point3D((bb.MinX + bb.MaxX) / 2, (bb.MinY + bb.MaxY) / 2, (bb.MinZ + bb.MaxZ) / 2);
            var fallbackBrush = new SolidColorBrush(Color.FromArgb(150, color.R, color.G, color.B));
            SceneItems.Add(new ModelVisual3D
            {
                Content = new GeometryModel3D
                {
                    Geometry = Visual3DHelpers.BuildBoxMesh(center, bb.SizeX, bb.SizeY, bb.SizeZ),
                    Material = LightingHelper.CreateMetalMaterial(fallbackBrush),
                    BackMaterial = LightingHelper.CreateMetalMaterial(fallbackBrush),
                },
            });
        }
        catch { /* unreadable parts silently ignored */ }
    }

    private static Transform3D BuildTransform(double tx, double ty, double tz, double rxDeg, double ryDeg, double rzDeg)
    {
        // Reihenfolge: Z-Rot → Y-Rot → X-Rot → Translate. Children[0] wird in WPF
        // zuerst auf den Mesh-Punkt angewendet, deshalb stehen die LOKALEN Mesh-
        // Orientierungs-Rotationen (KippY=Z, KippX/Plane=Y) vorne, und die Welt-
        // Rotation um die Werkzeugachse (indexAngleDeg=X) als LETZTE Rotation —
        // so wird das schon gekippte Mesh als Ganzes um die Werkzeugachse gedreht
        // und alle Kopien einer Wendeplatte sind reine Index-Rotationen ihrer
        // ersten-Platten-Konfiguration.
        // Translate kommt zum Schluss und sitzt am Index 3 (= last) — wichtig für
        // OnChildRowChanged das den Translate-Block sucht.
        var group = new Transform3DGroup();
        group.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0,0,1), rzDeg)));
        group.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0,1,0), ryDeg)));
        group.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1,0,0), rxDeg)));
        group.Children.Add(new TranslateTransform3D(tx, ty, tz));
        return group;
    }

    private static MeshGeometry3D BuildMeshGeometry(MdmTooling.Core.Models.MeshData mesh)
    {
        var positions = new Point3DCollection(mesh.VertexCount);
        var normals   = new Vector3DCollection(mesh.VertexCount);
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

    private static Color ColorForId(string id)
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

    private static BitmapImage LoadBitmap(string path)
    {
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.UriSource = new Uri(path);
        img.EndInit();
        img.Freeze();
        return img;
    }

    [RelayCommand]
    public async Task ExportGtcAsync()
    {
        if (string.IsNullOrEmpty(SelectedManufactId)) return;

        // 1) Ziel-ZIP vom User abfragen — Default-Filename aus ManufactId,
        //    Default-Verzeichnis aus persistierter Last-Used-Praeferenz.
        var safeName = SelectedManufactId
            .Replace(' ', '_').Replace(';', '_').Replace('.', '_');
        var lastDir = ExportPreferences.LoadLastExportDir();
        var initialDir = !string.IsNullOrEmpty(lastDir) && Directory.Exists(lastDir)
            ? lastDir
            : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title            = "GTC-Paket speichern unter",
            Filter           = "GTC-Paket (*.zip)|*.zip|Alle Dateien (*.*)|*.*",
            DefaultExt       = ".zip",
            FileName         = safeName + ".zip",
            InitialDirectory = initialDir,
            OverwritePrompt  = true,
            AddExtension     = true,
        };
        if (dlg.ShowDialog() != true) return;
        var targetZipPath = dlg.FileName;

        // 2) Staging in %TEMP% — alle Zwischendateien (catalog.json, _assets/,
        //    merged-STPs etc.) leben isoliert dort und werden im finally
        //    gesaeubert. Pro Export ein eigener Guid-Subfolder, damit parallel-
        //    Exporte sich nicht in die Quere kommen.
        var tempRoot = Path.Combine(
            Path.GetTempPath(),
            "MdmToolingViewer",
            "Export-" + Guid.NewGuid().ToString("N"));

        ExportStatus = "Exporting...";
        try
        {
            Directory.CreateDirectory(tempRoot);

            var repo = _repoFactory();
            var loaded = await repo.LoadAsync(SelectedManufactId);
            if (loaded is null) { ExportStatus = "Assembly not found"; return; }

            var mapping = PropertyMappingLoader.Load(_paths.PropertyMapping);
            var docResolver = new DocumentResolver
            {
                StepDir = _paths.StepDir,
                PictureDir = _paths.PictureDir,
                DrawingDir = _paths.DrawingDir,
            };
            var builder = new CatalogBuilder(mapping, docResolver);
            var exporter = new GtcExporter(builder);

            var stack = await Task.Run(() => BuildStackerOutput(loaded, mapping));

            // Wendeplatten-Geometrie in den Cutter-STP einbacken: jede Insert-Kopie
            // bekommt ihre eigene Translation+Rotation (transformiert in die Cutter-
            // lokale Frame), so dass im finalen STP alle 5 Schneiden an der richtigen
            // Stelle sitzen. Der Override sorgt dafür dass die merged.stp statt der
            // Original-STP ins Staging kopiert wird.
            var stepOverrides = await Task.Run(() => BuildStepOverrides(loaded, mapping, stack, docResolver, tempRoot));

            var result = await Task.Run(() => exporter.Export(loaded, new GtcExportOptions(
                OutputDirectory:     tempRoot,
                PropertyMappingPath: _paths.PropertyMapping,
                GtcDllDirectory:     _paths.GtcDllDir,
                AssetSearchPath:     _paths.StepDir,
                StepDir:             _paths.StepDir,
                PictureDir:          _paths.PictureDir,
                DrawingDir:          _paths.DrawingDir,
                AssembliesDir:       _paths.AssembliesDir,
                StrictValidation:    false,
                GenerateZip:         true,
                StepOverrides:       stepOverrides), stack));

            // 3) ZIP aus Temp ins User-Ziel umziehen + Praeferenz updaten.
            if (result.ConverterResult is { Success: true } cr
                && !string.IsNullOrEmpty(cr.ZipPath)
                && File.Exists(cr.ZipPath))
            {
                if (File.Exists(targetZipPath)) File.Delete(targetZipPath);
                File.Move(cr.ZipPath, targetZipPath);
                ExportPreferences.SaveLastExportDir(Path.GetDirectoryName(targetZipPath) ?? "");
                ExportStatus = $"OK — {cr.ProductsWritten}/{cr.ProductsTotal} → {targetZipPath}";
            }
            else if (result.ConverterResult is { } cr2)
            {
                ExportStatus = $"FAILED — {cr2.Error}";
            }
            else
            {
                ExportStatus = "DLL nicht gefunden — kein ZIP erzeugt";
            }
        }
        catch (Exception ex)
        {
            ExportStatus = "Error: " + ex.Message;
        }
        finally
        {
            // Temp-Verzeichnis aufraeumen — best-effort. Falls Files
            // gesperrt sind (Antivirus o.ae.), Windows-TEMP-Cleanup
            // erledigt das eventuell.
            try
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
            catch { /* ignore */ }
        }
    }

    /// Runs the stacker on the loaded assembly and packages the result so the
    /// CatalogBuilder can fill axis_placements per ISO 13399.
    private CatalogBuilder.StackerOutput? BuildStackerOutput(AssemblyWithChildren loaded, PropertyMappingFile mapping)
    {
        var asmIdTrim = loaded.Assembly.Manufact_ID.Trim();
        var stackInfos = new List<(AssemblyChildRow Child, MdmTooling.Core.Models.MdmPrtDocument Doc, IReadOnlyList<float?> Vals)>();
        var bboxes = new Dictionary<string, MdmTooling.Core.Models.BoundingBox>(StringComparer.OrdinalIgnoreCase);

        foreach (var c in loaded.Children)
        {
            var mesh = _resolver.FindMdmPrt(c.CompId);
            if (mesh == null) continue;
            var compIdTrim = c.CompId.Trim();
            var isSelfRef = string.Equals(compIdTrim, asmIdTrim, StringComparison.OrdinalIgnoreCase);
            if (isSelfRef) continue;
            try
            {
                var doc = _prtReader.Read(mesh, decodeMesh: false);
                if (doc.BoundingBox.IsEmpty) continue;
                var vals = ExtractVals(c.Component, null);
                stackInfos.Add((c, doc, vals));
                bboxes[compIdTrim] = doc.BoundingBox;
            }
            catch { /* unreadable */ }
        }
        if (stackInfos.Count == 0) return null;

        var asmVals = ExtractVals(null, loaded.Assembly);
        var ctx = new AssemblyStacker.AssemblyContext(loaded.Assembly.GroupId, asmVals);
        var stacker = new AssemblyStacker(mapping, loaded.MountInserts, ctx);
        var placements = stacker.Place(stackInfos.Select(s => new AssemblyStacker.ChildInput(
            s.Child.PosIndex, s.Child.CompId, s.Doc.BoundingBox, s.Vals,
            s.Child.GroupNo, s.Child.SubGroup,
            s.Child.Component?.Description?.Trim(),
            s.Child.Component?.KeyWord?.Trim(),
            s.Child.Component?.ClampMe?.Trim())));

        // Index placements by trimmed CompId (strip "#N" multi-copy suffix).
        var byId = new Dictionary<string, AssemblyStacker.ChildPlacement>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in placements)
        {
            var key = p.CompId.Trim();
            var hashIdx = key.IndexOf('#');
            if (hashIdx > 0) key = key.Substring(0, hashIdx);
            if (!byId.ContainsKey(key)) byId[key] = p;
        }

        // Assembly OAL = farthest cutting tip along the tool axis (MDM +X).
        // = max over children of (translateX + bbox.MaxX).
        // Assembly DC = 2 × max radial extent in der YZ-Ebene =
        //              2 × max sqrt((ty + cornerY)² + (tz + cornerZ)²) über alle Bbox-
        //              Eckpunkte. Achtung: ist eine OBERSCHRANKE — für zylindrische
        //              Body-Komponenten (deren AABB den Zylinder umschreibt) zu groß
        //              um √2. Der CatalogBuilder bevorzugt deshalb diesen geometrischen
        //              Wert nur, wenn er > 0; sonst fällt er auf den DC des Cutter-
        //              Body-Kindes zurück (per Val→DC-Mapping).
        float oal = 0f;
        float maxRadial = 0f;
        foreach (var p in placements)
        {
            var key = p.CompId.Trim();
            var hashIdx = key.IndexOf('#');
            if (hashIdx > 0) key = key.Substring(0, hashIdx);
            if (!bboxes.TryGetValue(key, out var bb)) continue;
            var tip = p.TranslateX + bb.MaxX;
            if (tip > oal) oal = tip;

            float[] ys = { bb.MinY, bb.MaxY };
            float[] zs = { bb.MinZ, bb.MaxZ };
            foreach (var cy in ys)
            foreach (var cz in zs)
            {
                var wy = p.TranslateY + cy;
                var wz = p.TranslateZ + cz;
                var r = (float)Math.Sqrt(wy * wy + wz * wz);
                if (r > maxRadial) maxRadial = r;
            }
        }
        var dc = 2f * maxRadial;

        return new CatalogBuilder.StackerOutput(byId, bboxes, oal, dc, placements.ToList());
    }

    /// Erzeugt für jede Cutter-Komponente, an der mindestens eine Wendeplatte mountet,
    /// eine merged.stp die das Cutter-Original PLUS alle Wendeplatten-Kopien an ihren
    /// jeweiligen Position+Rotation enthält. Liefert eine Map kanonischer-Asset-Name
    /// → Pfad-zur-merged-Datei zurück, die GtcExporter bevorzugt vor dem normalen
    /// DocumentResolver verwendet.
    private IReadOnlyDictionary<string, string>? BuildStepOverrides(
        AssemblyWithChildren loaded,
        PropertyMappingFile mapping,
        CatalogBuilder.StackerOutput? stack,
        DocumentResolver docResolver,
        string outDir)
    {
        if (stack?.AllPlacements is null || stack.AllPlacements.Count == 0) return null;

        // Gruppiere Insert-Placements nach ihrem HOST-Cutter (über ToolMountInsert.Manufact_ID).
        // Jede Wendeplatten-Zeile in loaded.Children → suche zugehörigen Mount-Insert →
        // dessen Manufact_ID ist der Cutter-Host. Kopien einer Wendeplatte teilen sich
        // ihren Compid (mit "#N"-Suffix für i≥2).
        var mountByPattern = loaded.MountInserts; // already pre-loaded from AssemblyRepository
        var insertsByHost = new Dictionary<string, List<AssemblyStacker.ChildPlacement>>(StringComparer.OrdinalIgnoreCase);

        // Map child CompId → mount-insert host id. Match via ToolMountInsert.MatchInsert
        // (Wildcard-Pattern wie "XDGX175***") gegen Wendeplatten-Beschreibungs/CompId-Felder.
        foreach (var c in loaded.Children)
        {
            if (c.Component is null) continue;
            if (c.GroupNo != 1000 && c.Component.GroupId != 1000) continue;
            var compIdTrim = c.CompId.Trim();
            // Versuche, einen ToolMountInsert-Eintrag zu finden, dessen MatchInsert auf diese
            // Wendeplatte passt. Manufact_ID dieses Eintrags = Host-CompId (= Cutter-Body).
            foreach (var mi in mountByPattern)
            {
                if (string.IsNullOrWhiteSpace(mi.MatchInsert)) continue;
                var pat = mi.MatchInsert.Trim();
                if (!MatchesWildcard(compIdTrim, pat)
                    && !MatchesWildcard(c.Component.Description?.Trim() ?? "", pat)
                    && !MatchesWildcard(c.Component.KeyWord?.Trim() ?? "", pat)
                    && !MatchesWildcard(c.Component.ClampMe?.Trim() ?? "", pat))
                    continue;
                var host = mi.Manufact_ID.Trim();

                // Hole alle Placements für diese Wendeplatte (auch #2..#N Kopien)
                foreach (var p in stack.AllPlacements!)
                {
                    var pKey = p.CompId.Trim();
                    var hash = pKey.IndexOf('#');
                    var pBase = hash > 0 ? pKey.Substring(0, hash) : pKey;
                    if (!string.Equals(pBase, compIdTrim, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!insertsByHost.TryGetValue(host, out var list))
                        insertsByHost[host] = list = new List<AssemblyStacker.ChildPlacement>();
                    list.Add(p);
                }
                break;
            }
        }

        var mergedDir = System.IO.Path.Combine(outDir, "_merged");
        var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (insertsByHost.Count > 0)
            System.IO.Directory.CreateDirectory(mergedDir);

        foreach (var (hostId, insertPlacements) in insertsByHost)
        {
            // Cutter-STP-Quelle (Original) finden
            var canonical = "CAD_" + DocumentResolver.ToFileNameStem(hostId, prefix: "");
            // ToFileNameStem für hostId="AXD4000-063A05RA" → "AXD4000-063A05RA"; mit prefix "CAD_" gehändelt manuell:
            var cutterStem = DocumentResolver.ToFileNameStem(hostId, prefix: "CAD_");
            var cutterCanonical = cutterStem + ".stp";
            if (!docResolver.TryFindSource(cutterCanonical, isAssembly: false, out var cutterSrc) || cutterSrc is null)
                continue;

            // Cutter-Placement im Stacker
            if (!stack.Placements.TryGetValue(hostId, out var cutterPlace)) continue;

            // Insert-STP-Quelle finden (alle Kopien teilen die gleiche Quelle)
            var firstInsertCompId = insertPlacements[0].CompId.Trim();
            var hash0 = firstInsertCompId.IndexOf('#');
            var insertBase = hash0 > 0 ? firstInsertCompId.Substring(0, hash0) : firstInsertCompId;
            var insertCanonical = "CAD_" + DocumentResolver.ToFileNameStem(insertBase, prefix: "") + ".stp";
            // ToFileNameStem ohne prefix gibt nur den base-stem; mit prefix:
            var insertStem = DocumentResolver.ToFileNameStem(insertBase, prefix: "CAD_");
            var insertCanonical2 = insertStem + ".stp";
            if (!docResolver.TryFindSource(insertCanonical2, isAssembly: false, out var insertSrc) || insertSrc is null)
                continue;

            // Insert-Placements in Cutter-LOCAL-Frame: Welt-Position minus Cutter-Welt-Position.
            var stepPlacements = insertPlacements
                .Select(p => new MdmTooling.Core.Formats.StepInsertPlacement(
                    insertSrc,
                    p.TranslateX - cutterPlace.TranslateX,
                    p.TranslateY - cutterPlace.TranslateY,
                    p.TranslateZ - cutterPlace.TranslateZ,
                    p.RotXDeg, p.RotYDeg, p.RotZDeg))
                .ToList();

            var mergedPath = System.IO.Path.Combine(mergedDir, cutterCanonical);
            try
            {
                MdmTooling.Core.Formats.StepMerger.Merge(cutterSrc, stepPlacements, mergedPath);
                overrides[cutterCanonical] = mergedPath;
            }
            catch
            {
                // Merge fehlgeschlagen → Original-STP bleibt im Staging.
            }
        }

        // ER-Spannsystem- ODER PG-Spannsystem-Merge: alle Sub-Komponenten (Spannzange
        // 3:50, Dichtscheibe 3:62, Spannmutter 3:61) werden in den Halter-STP
        // eingebacken — analog zu Wendeplatten im Cutter. Mastercam bekommt einen
        // einzigen Halter-STP der die komplette konzentrische Anordnung enthält,
        // statt N separate Komponenten die über die Chain falsch komponiert werden
        // würden.
        // Trigger: Spannzange (3:50) ist vorhanden — gilt für ER (mit/ohne Dicht-
        // scheibe + Spannmutter) und für PG (Halter+Spannzange, keine Spannmutter).
        var smRowEr = loaded.Children.FirstOrDefault(c =>
            c.Component != null && c.GroupNo == 3 && c.SubGroup == 61);
        var dsRowEr = loaded.Children.FirstOrDefault(c =>
            c.Component != null && c.GroupNo == 3 && c.SubGroup == 62);
        var szRowEr = loaded.Children.FirstOrDefault(c =>
            c.Component != null && c.GroupNo == 3 && c.SubGroup == 50);

        // Halter = nicht-koaxiale, nicht-Group-3, nicht-Group-4-Komponente mit
        // adaptive_item-Mapping und höchstem PosIndex (= maschinenseitig).
        AssemblyChildRow? holderRowEr = null;
        if (szRowEr != null)
        {
            holderRowEr = loaded.Children
                .Where(c => c.Component != null
                         && c.GroupNo != 3 && c.GroupNo != 4 && c.GroupNo != 1000)
                .Select(c =>
                {
                    var m = mapping.Find(c.GroupNo, c.SubGroup) ?? mapping.Find(c.Component!.GroupId, c.Component.SubGroup);
                    return new { Row = c, Mapping = m };
                })
                .Where(x => x.Mapping is not null
                         && string.Equals(x.Mapping.ToolType, "adaptive_item", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.Row.PosIndex)
                .Select(x => x.Row)
                .FirstOrDefault();
        }

        if (holderRowEr != null && stack?.Placements != null
            && stack.Placements.TryGetValue(holderRowEr.CompId.Trim(), out var holderPlace))
        {
            var holderStem = DocumentResolver.ToFileNameStem(holderRowEr.CompId.Trim(), prefix: "CAD_");
            var holderCanonical = holderStem + ".stp";
            if (docResolver.TryFindSource(holderCanonical, isAssembly: false, out var holderSrc) && holderSrc is not null)
            {
                var subPlacements = new List<MdmTooling.Core.Formats.StepInsertPlacement>();
                foreach (var sub in new[] { szRowEr, dsRowEr, smRowEr })
                {
                    if (sub is null) continue;
                    if (!stack.Placements.TryGetValue(sub.CompId.Trim(), out var subPlace)) continue;
                    var subStem = DocumentResolver.ToFileNameStem(sub.CompId.Trim(), prefix: "CAD_");
                    var subCanonical = subStem + ".stp";
                    if (!docResolver.TryFindSource(subCanonical, isAssembly: false, out var subSrc) || subSrc is null)
                        continue;
                    subPlacements.Add(new MdmTooling.Core.Formats.StepInsertPlacement(
                        subSrc,
                        subPlace.TranslateX - holderPlace.TranslateX,
                        subPlace.TranslateY - holderPlace.TranslateY,
                        subPlace.TranslateZ - holderPlace.TranslateZ,
                        subPlace.RotXDeg - holderPlace.RotXDeg,
                        subPlace.RotYDeg - holderPlace.RotYDeg,
                        subPlace.RotZDeg - holderPlace.RotZDeg));
                }

                if (subPlacements.Count > 0)
                {
                    System.IO.Directory.CreateDirectory(mergedDir);
                    var mergedPath = System.IO.Path.Combine(mergedDir, holderCanonical);
                    try
                    {
                        MdmTooling.Core.Formats.StepMerger.Merge(holderSrc, subPlacements, mergedPath);
                        overrides[holderCanonical] = mergedPath;
                    }
                    catch { /* Original bleibt im Staging */ }

                    // Spannzange ist via include_in_catalog=false aus dem Catalog raus.
                    // Ihre Geometrie steckt im merged Halter-STP. Damit Halter→Tool die
                    // Chain bilden kann (Halter hat workpiece SZD-02, Tool hat machine
                    // ZYL-01), muss der Halter die Spannzangen-workpiece-Connection
                    // (ZYL-01) übernehmen — siehe ER-Override im CatalogBuilder.
                }
            }
        }

        return overrides.Count > 0 ? overrides : null;
    }

    private static bool MatchesWildcard(string s, string pattern)
    {
        if (string.IsNullOrEmpty(s) || string.IsNullOrEmpty(pattern)) return false;
        // Trivial wildcard: "*" matches any sequence
        var rx = "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace("\\*", ".*") + "$";
        return System.Text.RegularExpressions.Regex.IsMatch(s, rx, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }
}
