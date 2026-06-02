using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HelixToolkit.Wpf;
using MdmTooling.Core.Formats;
using MdmTooling.Data;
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

    /// Technologiedaten-Tab (Schnittwerte) der aktuell selektierten Baugruppe.
    /// Wird in <see cref="LoadAsync"/> bei jedem Baugruppen-Wechsel neu geladen.
    /// Da <see cref="AssemblyDetailVm"/> zwischen Bibliothek und CAM-Liste
    /// geteilt ist, erscheint der Tab automatisch in beiden Workspaces.
    public AssemblyTechnoVm Techno { get; }

    // Maps a row to all visuals belonging to it. Wendeplatten multi-copy inserts and
    // AsmBuild-derived duplicates both end up with multiple visuals; bucketing by row
    // (instead of by CompId string) lets a duplicate row's edited translate propagate
    // only to its own visual, while a Wendeplatte row still moves all its copies.
    private readonly Dictionary<ChildRowVm, List<ModelVisual3D>> _visualsByRow = new();

    /// Cache des im aktuellen LoadAsync geladenen Property-Mappings —
    /// fuer den Hover-Karten-Aufbau wiederverwendet, sodass kein Disk-
    /// Read pro MouseMove anfaellt. Wird im LoadAsync-Reset auf null
    /// gesetzt und nach dem PropertyMappingLoader.Load(...) befuellt.
    private PropertyMappingFile? _hoverMapping;

    /// Re-entrancy-Guard fuer <see cref="LoadAsync"/>. MainVm hat 2 Pfade
    /// die parallel LoadAsync triggern koennen (SwitchDetailToActiveListAsync
    /// beim Workspace-Wechsel + List.PropertyChanged-Handler beim Selection-
    /// Wechsel). Ohne Cancellation laufen beide Calls parallel ihre Mesh-
    /// Add-Pipelines runter → Doppel-Mesh in SceneItems. Beim neuen Call
    /// wird der vorige gecancelt; nach jedem await wird IsCancellationRequested
    /// geprueft und der Call kehrt ohne weitere Visual-Adds zurueck.
    private CancellationTokenSource? _loadCts;

    /// View-Hook fuer den 3D-Snapshot beim HTML-Export. Wird vom
    /// ToolWorkspaceView im Loaded-Handler gesetzt: Funktion die das
    /// aktuelle HelixViewport3D als BitmapSource rendert. Liefert null
    /// wenn das View nicht verfuegbar ist (z.B. anderer Workspace).
    public Func<BitmapSource?>? ViewportSnapshotProvider { get; set; }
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

    [ObservableProperty] private string title = "(keine Baugruppe ausgewählt)";
    [ObservableProperty] private string info = "";
    [ObservableProperty] private string stepCoverage = "";
    [ObservableProperty] private BitmapImage? thumbnail;
    [ObservableProperty] private string exportStatus = "";
    [ObservableProperty] private string? selectedManufactId;
    [ObservableProperty] private bool showDimension = true;
    [ObservableProperty] private bool showOrigin = true;
    [ObservableProperty] private bool isTransparent;
    [ObservableProperty] private bool showEdges = true;
    [ObservableProperty] private SectionMode sectionMode;
    [ObservableProperty] private double sectionPosition = 0.5;
    [ObservableProperty] private bool sectionTransparent;
    [ObservableProperty] private ChildRowVm? selectedChild;
    [ObservableProperty] private HoverInfo? hoverInfo;

    public bool IsSectionActive => SectionMode != SectionMode.None;

    /// True wenn aktuell eine Hover-Karte angezeigt werden soll. Wird vom
    /// XAML-Popup direkt an <c>IsOpen</c> gebunden — Bool-Bindung ist
    /// einfacher als ein Null-zu-Visibility-Converter und triggert beim
    /// Wechsel zuverlaessig die Popup-Reposition.
    public bool IsHoverInfoOpen => HoverInfo != null;

    partial void OnHoverInfoChanged(HoverInfo? value) =>
        OnPropertyChanged(nameof(IsHoverInfoOpen));

    private readonly SceneVisualState _visualState = new();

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

    public AssemblyDetailVm(Func<AssemblyRepository> repoFactory, Func<MdmDbContext> dbFactory,
        PartFileResolver resolver, AppPaths paths)
    {
        _repoFactory = repoFactory;
        _resolver = resolver;
        _paths = paths;
        Techno = new AssemblyTechnoVm(dbFactory);
    }

    public async Task LoadAsync(AssemblyRowVm? asm)
    {
        // Re-entrancy: vorigen Load abbrechen, neuen Token erstellen.
        // Wenn ein vorheriger Call noch im await haengt, kehrt er nach
        // dem Wakeup ueber die ct.IsCancellationRequested-Checks ohne
        // weitere SceneItems.Add zurueck — kein Doppel-Mesh.
        _loadCts?.Cancel();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        // Detach any previous PropertyChanged handlers to avoid leaks/double-fires.
        foreach (var oldRow in Children) oldRow.PropertyChanged -= OnChildRowChanged;
        SceneItems.Clear();
        Children.Clear();
        _visualsByRow.Clear();
        _origTranslate.Clear();
        _origRotation.Clear();
        _dimensionVisual = null;
        _originVisual = null;
        _visualState.Reset();
        _oalValue = 0;
        _lfValue = 0;
        _dcValue = 0;
        _dcxValue = _apmxValue = _luValue = _zefpValue = _kaprValue = 0;
        _radialExtent = 0;
        SelectedChild = null;
        Thumbnail = null;
        ExportStatus = "";
        HoverInfo = null;
        _hoverMapping = null;

        if (asm is null) { Title = "(keine Baugruppe ausgewählt)"; Info = ""; StepCoverage = ""; SelectedManufactId = null; Techno.Clear(); return; }

        SelectedManufactId = asm.ManufactId;
        Title = $"{asm.ManufactId} — {asm.Description}";

        // Schnittdaten-Tab parallel laden (fire-and-forget, eigener DbContext) —
        // analog zu den Komponenten-Detail-Tabs.
        _ = Techno.LoadAsync(asm.ManufactId);

        var thumbPath = _resolver.FindAssemblyThumbnail(asm.ManufactId);
        if (thumbPath != null) Thumbnail = LoadBitmap(thumbPath);

        var repo = _repoFactory();
        var loaded = await repo.LoadAsync(asm.ManufactId);
        if (ct.IsCancellationRequested) return;   // ← Cancellation-Check
        if (loaded is null) { Info = "DB-Ladevorgang fehlgeschlagen."; return; }

        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Gruppe: {loaded.Assembly.GroupId}/{loaded.Assembly.SubGroup}   Auto-ID: {loaded.Assembly.Auto_ID}");
        sb.AppendLine($"Gewicht: {loaded.Assembly.Weight}   Design: {loaded.Assembly.Design?.Trim()}");
        sb.Append($"Bauteile: {loaded.Children.Count}");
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
        MdmTooling.Core.Models.AsmBuildDocument? asmBuildDoc = null;
        if (asmBuildPath != null)
        {
            try
            {
                asmBuildDoc = _asmReader.Read(asmBuildPath);
                foreach (var ch in asmBuildDoc.Children)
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

        StepCoverage = $"STEP-Abdeckung: {withStep}/{merged.Count}   |   DXF-Abdeckung: {withDxf}/{merged.Count}";
        asm.ChildrenCount = merged.Count;
        asm.ChildrenWithStep = withStep;
        asm.ChildrenWithDxf = withDxf;
        asm.CoverageEvaluated = true;

        // Place all children via the stacker. Synthetic copies pass "{CompId}~{copy}" so
        // the stacker's CompId-keyed transforms dict gives each its own position; the
        // cumulative cursor advances by NominalLength per copy → two extensions stack.
        var mapping = PropertyMappingLoader.Load(_paths.PropertyMapping);
        _hoverMapping = mapping;
        var asmVals = ExtractVals(null, loaded.Assembly);
        var ctx = new AssemblyStacker.AssemblyContext(loaded.Assembly.GroupId, asmVals);
        var stacker = new AssemblyStacker(mapping, loaded.MountInserts, ctx);

        // Cross-Section-Offsets aus der .AsmBuild-Datei lesen — fuer
        // Drehmeissel-Halter (PDJNL etc.) liegt im Child[0]-Record bei
        // Floats[14..15] der Y/Z-Versatz des Halters relativ zum HSK-Adapter
        // (Schaft-Centerline vs. Cutting-Tip-Frame). Ohne diesen Offset
        // wuerde der Halter koaxial zur HSK rendern, mit fehl-platzierter
        // Wendeplatte.
        Dictionary<string, (float Y, float Z)>? crossOffsets = null;
        if (asmBuildDoc != null && asmBuildDoc.Children.Count > 0)
        {
            var holderCompId = asmBuildDoc.PartNumber.Trim();
            var firstChild = asmBuildDoc.Children[0];
            if (firstChild.BackInterface is { } bi
                && (Math.Abs(bi.Y) > 1e-3 || Math.Abs(bi.Z) > 1e-3))
            {
                crossOffsets = new Dictionary<string, (float Y, float Z)>(
                    StringComparer.OrdinalIgnoreCase)
                {
                    [holderCompId] = (bi.Y, bi.Z)
                };
            }
        }

        var placements = stacker.Place(stackInfos.Select(s => new AssemblyStacker.ChildInput(
            s.DbRow.PosIndex,
            StackerKey(s.DbRow.CompId.Trim(), s.Copy),
            s.Doc.BoundingBox,
            s.Vals,
            s.DbRow.GroupNo,
            s.DbRow.SubGroup,
            s.DbRow.Component?.Description?.Trim(),
            s.DbRow.Component?.KeyWord?.Trim(),
            s.DbRow.Component?.ClampMe?.Trim())), crossOffsets);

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
            // Mesh-Fallback: wenn der LF-Val-Slot in der DB leer ist (oder das
            // Mapping ihn nicht trifft), aus der Halter-Bbox ableiten — der
            // Halter-Mesh-Origin sitzt per MDM-Konvention auf der Gauge-Line,
            // damit ist bbox.MaxX = Front-Face-X = LF.
            if (holderLf <= 0)
            {
                var hStackerKey = StackerKey(holderRow.CompId.Trim(), holderRow.Copy);
                if (docMap.TryGetValue(hStackerKey, out var hDoc)
                    && hDoc.BoundingBox.MaxX > 0)
                    holderLf = hDoc.BoundingBox.MaxX;
            }
        }
        var effectiveHolderLf = holderLf + spannmutterLf + spannzangeZins;
        _lfValue = (effectiveHolderLf > 0 && effectiveHolderLf < _oalValue) ? (_oalValue - effectiveHolderLf) : 0;

        UpdateDimensionVisual();

        SceneItems.Add(LightingHelper.CreateCadLightRig());

        // Sticky-Preferences (Transparenz / Randkurven / Schnitt / Nullpunkt)
        // auf die frisch gebaute Szene re-applyen — sonst geht z.B. das
        // Nullpunkt-Kreuz beim Item-Wechsel verloren.
        if (IsTransparent) _visualState.ApplyTransparency(SceneItems, true);
        if (!ShowEdges) _visualState.ApplyEdgeVisibility(SceneItems, false);
        if (SectionMode != SectionMode.None) ReapplySection();
        UpdateOriginVisual();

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
    partial void OnIsTransparentChanged(bool value) => _visualState.ApplyTransparency(SceneItems, value);
    partial void OnShowEdgesChanged(bool value) => _visualState.ApplyEdgeVisibility(SceneItems, value);

    partial void OnSectionModeChanged(SectionMode value)
    {
        OnPropertyChanged(nameof(IsSectionActive));
        ReapplySection();
    }

    partial void OnSectionPositionChanged(double value) => ReapplySection();
    partial void OnSectionTransparentChanged(bool value) => ReapplySection();

    private void ReapplySection() =>
        _visualState.ApplySection(SceneItems, SectionMode, SectionPosition, SectionTransparent);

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
        // Layout-Skala fuer Bemassungs-Positionierung (DC-Mass rechts neben
        // OAL, vertikale Stapel-Abstaende). Pfeil-Groesse wird in
        // Visual3DHelpers pro Mass aus der Mass-Laenge abgeleitet.
        double arrowLen = Math.Max(3.0, _oalValue * 0.025);

        // CAD-Konvention: längstes Maß außen, kürzeres innen.
        double zVorspann = _radialExtent + 18.0;
        double zOal      = _radialExtent + 36.0;

        Visual3DHelpers.AddAxialDim(root, 0, _oalValue, zOal,
            $"OAL  {_oalValue:F2} mm", _oalValue);

        // LF — im Assembly-Kontext die Auskraglaenge (OAL_asm − LF_Halter),
        // ISO-Code als Prefix zur Konsistenz mit den Component-Beschriftungen.
        if (_lfValue > 0 && _lfValue < _oalValue)
            Visual3DHelpers.AddAxialDim(root, _oalValue - _lfValue, _oalValue, zVorspann,
                $"LF  {_lfValue:F2} mm", _oalValue);

        if (_dcValue > 0)
            Visual3DHelpers.AddDiameterDim(root, _oalValue + arrowLen * 2, _dcValue,
                $"Ø{_dcValue:F2} mm", _oalValue);

        _dimensionVisual = root;
        SceneItems.Add(_dimensionVisual);
    }

    // Val-Extraktion liegt geteilt in MdmTooling.Gtc.ToolVals (genutzt von dieser
    // Live-Ansicht UND vom GTC-Build) — eine Quelle, keine Duplizierung.
    private static IReadOnlyList<float?> ExtractVals(ToolComp? comp, ToolAssembly? asm)
        => ToolVals.Extract(comp, asm);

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
        var bodiesVisual = Visual3DHelpers.BuildBodiesVisual(doc, color, compId);
        if (bodiesVisual is ModelVisual3D mvBodies && mvBodies.Children.Count > 0)
        {
            mvBodies.Transform = transform;
            visual = mvBodies;
        }
        else if (doc.Mesh is { Decoded: true } mesh && mesh.Positions.Length > 0)
        {
            var geom = BuildMeshGeometry(mesh);
            var brush = new SolidColorBrush(color);
            var fallback = new ModelVisual3D
            {
                Content = new GeometryModel3D
                {
                    Geometry = geom,
                    Material = LightingHelper.CreateMetalMaterial(brush),
                    BackMaterial = LightingHelper.CreateMetalMaterial(brush),
                },
                Transform = transform,
            };
            // Konsistent zum BuildBodiesVisual-Pfad als Body-Root markieren —
            // sonst sieht weder das Hover-Highlight noch der Section-Walk
            // diesen Fallback als Komponente.
            Visual3DHelpers.SetIsBodyRoot(fallback, true);
            visual = fallback;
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

    /// Reverse-Lookup vom 3D-Visual zur ChildRowVm und Auswahl in der
    /// Children-Liste. Vom HoverHighlightBehavior.ClickCommand am
    /// Assembly-Viewport aufgerufen — setzt SelectedChild, was via
    /// existierendem Property-Hook den Bauteil-Viewport rechts aktualisiert.
    /// Bei Wendeplatten-Kopien (mehrere Visuals pro Row) reicht der Hit auf
    /// irgendeine Kopie — alle zeigen dasselbe Bauteil.
    [RelayCommand]
    private void SelectChildByVisual(Visual3D? v)
    {
        if (v is not ModelVisual3D mv) return;
        foreach (var (row, visuals) in _visualsByRow)
        {
            if (visuals.Contains(mv)) { SelectedChild = row; return; }
        }
    }

    /// Hover-Karten-Datenquelle. Vom HoverHighlightBehavior.HoverCommand
    /// gefeuert beim Wechsel der gehoverten Komponente:
    ///   - Visual3D != null + match in _visualsByRow → HoverInfo aufbauen
    ///   - Visual3D == null oder kein Mapping → HoverInfo = null
    /// Beim Wechsel zwischen Komponenten wird HoverInfo erst auf null und
    /// dann auf den neuen Wert gesetzt, damit das XAML-Popup die IsOpen-
    /// Flanke false→true sieht und sich an der neuen Mausposition neu
    /// platziert (WPF-Popup repositioniert sonst nicht).
    [RelayCommand]
    private void UpdateHoverByVisual(Visual3D? v)
    {
        if (v is not ModelVisual3D mv)
        {
            HoverInfo = null;
            return;
        }
        foreach (var (row, visuals) in _visualsByRow)
        {
            if (!visuals.Contains(mv)) continue;
            var info = BuildHoverInfo(row);
            HoverInfo = null;
            HoverInfo = info;
            return;
        }
        HoverInfo = null;
    }

    private HoverInfo BuildHoverInfo(ChildRowVm row)
    {
        var title = $"{row.CompId.Trim()} — {row.Description}";
        var subtitle = $"Gruppe {row.GroupNo}/{row.SubGroup}";

        GroupMapping? gm = null;
        if (_hoverMapping != null && row.GroupNo is { } gn)
        {
            var key = $"{gn}:{row.SubGroup ?? 0}";
            var wildcardKey = $"{gn}:*";
            if (!_hoverMapping.Groups.TryGetValue(key, out gm))
                _hoverMapping.Groups.TryGetValue(wildcardKey, out gm);
        }

        if (gm == null || row.ToolComp is null || gm.ValueToProperty == null)
        {
            return new HoverInfo
            {
                Title = title,
                Subtitle = subtitle + "  (kein Mapping)",
                Properties = Array.Empty<MappedProperty>(),
            };
        }

        var vals = ExtractVals(row.ToolComp, null);
        var props = new List<MappedProperty>();
        foreach (var kv in gm.ValueToProperty.OrderBy(p => SlotIndex(p.Key)))
        {
            var v = ResolveValSlot(kv.Key, vals);
            if (v is null) continue; // leere Val-Slots ueberspringen
            // value_to_property erlaubt mehrere Codes pro Slot via ";"
            // ("LF;OAL"); zeige den ersten als Haupt-Code.
            var firstCode = kv.Value
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault();
            if (string.IsNullOrEmpty(firstCode)) continue;
            props.Add(new MappedProperty(firstCode, v.Value.ToString("F2")));
        }

        return new HoverInfo
        {
            Title = title,
            Subtitle = subtitle,
            Properties = props,
        };
    }

    private static int SlotIndex(string slot)
    {
        if (string.IsNullOrEmpty(slot)) return int.MaxValue;
        if (!slot.StartsWith("Val", StringComparison.OrdinalIgnoreCase)) return int.MaxValue;
        return int.TryParse(slot.AsSpan(3), out var i) ? i : int.MaxValue;
    }

    /// HTML-Datenblatt fuer die aktuell selektierte Asm exportieren.
    /// Speichert nach <c>%USERPROFILE%\OneDrive\Documents\MY MDM\TOOLING\&lt;asm-id&gt;\datasheet.html</c>.
    /// Oeffnet die Datei nach dem Schreiben im Standard-Browser.
    [RelayCommand]
    public Task ExportHtmlAsync() => ExportHtmlAsync(null);

    /// HTML-Datenblatt fuer die aktuell selektierte Asm exportieren.
    /// Optionaler <paramref name="toolNumber"/> wird als T-Nr-Pill im Hero
    /// angezeigt — fuer CAM-Werkzeuglisten-Aufrufe.
    public async Task ExportHtmlAsync(string? toolNumber)
    {
        if (string.IsNullOrEmpty(SelectedManufactId))
        {
            ExportStatus = "Keine Baugruppe selektiert — kein HTML-Export.";
            return;
        }

        try
        {
            ExportStatus = "Erzeuge HTML-Datenblatt …";
            var snapshot = ViewportSnapshotProvider?.Invoke();
            var exporter = new AssemblyHtmlExporter();
            var renderer = new Rendering.ComponentMeshRenderer();
            var path = await exporter.ExportAsync(
                this, snapshot, _hoverMapping, _resolver, renderer, toolNumber);
            ExportStatus = $"HTML-Datenblatt: {path}";
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path)
                {
                    UseShellExecute = true,
                });
            }
            catch { /* Browser-Open ist best-effort */ }
        }
        catch (Exception ex)
        {
            ExportStatus = $"HTML-Export-Fehler: {ex.Message}";
        }
    }

    [RelayCommand]
    public async Task ExportGtcAsync()
    {
        if (string.IsNullOrEmpty(SelectedManufactId)) return;

        // 1) Pre-Export Mapping-Check VOR dem Save-Dialog — sinnlos den User nach
        //    einem Ziel-Pfad zu fragen, wenn die Komponenten gar nicht exportier-
        //    bar sind (kein Eintrag in property_mapping.json → MC kann sie nicht
        //    in die Tool-Chain einsortieren). Repo + Mapping vorab laden, Kinder
        //    pruefen, bei Lücken MessageBox + Abbruch ohne Save-Dialog.
        var preCheckRepo = _repoFactory();
        var preCheckLoaded = await preCheckRepo.LoadAsync(SelectedManufactId);
        if (preCheckLoaded is null) { ExportStatus = "Baugruppe nicht gefunden"; return; }

        var preCheckMapping = PropertyMappingLoader.Load(_paths.PropertyMapping);
        var missing = FindUnmappedChildren(preCheckLoaded, preCheckMapping);
        if (missing.Count > 0)
        {
            var msg = "Folgende Komponenten haben keinen Eintrag in property_mapping.json:\n\n"
                    + string.Join("\n", missing.Select(m => $"  • {m.CompId}  (Group {m.GroupNo}/{m.SubGroup})  {m.Description}"))
                    + "\n\nBitte erst die fehlenden Mappings ergänzen, bevor du den GTC-Export ausführst.";
            System.Windows.MessageBox.Show(msg, "GTC-Export — Mapping fehlt",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
            ExportStatus = $"Abgebrochen — {missing.Count} Komponente(n) ohne Mapping.";
            return;
        }

        // 2) Ziel-ZIP vom User abfragen — Default-Filename aus ManufactId,
        //    Default-Verzeichnis aus persistierter Last-Used-Praeferenz.
        // Sanitize plus ';' separat (FileNameSanitizer behaelt ';' bewusst,
        // weil es im Filesystem zulaessig ist — fuer Default-ZIP-Filenames
        // wirkt es aber zu kryptisch. Daher ';' hier zusaetzlich auf '_'.)
        var safeName = MdmTooling.Core.Util.FileNameSanitizer
            .Sanitize(SelectedManufactId)
            .Replace(';', '_');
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

        // 3) Staging in %TEMP% — alle Zwischendateien (catalog.json, _assets/,
        //    merged-STPs etc.) leben isoliert dort und werden im finally
        //    gesaeubert. Pro Export ein eigener Guid-Subfolder, damit parallel-
        //    Exporte sich nicht in die Quere kommen.
        var tempRoot = Path.Combine(
            Path.GetTempPath(),
            "MdmToolingViewer",
            "Export-" + Guid.NewGuid().ToString("N"));

        ExportStatus = "Exportiere ...";
        try
        {
            Directory.CreateDirectory(tempRoot);
            var (ok, zipPath, status) = await RunGtcBuildAsync(preCheckLoaded, preCheckMapping, tempRoot);

            if (ok && zipPath != null)
            {
                if (File.Exists(targetZipPath)) File.Delete(targetZipPath);
                File.Move(zipPath, targetZipPath);
                ExportPreferences.SaveLastExportDir(Path.GetDirectoryName(targetZipPath) ?? "");
                ExportStatus = $"OK — {status} → {targetZipPath}";
            }
            else
            {
                ExportStatus = status;
            }
        }
        catch (Exception ex)
        {
            ExportStatus = "Fehler: " + ex.Message;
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

    /// Gemeinsamer GTC-Build-Kern (Patches + Stacker + GtcExporter) in das
    /// uebergebene Temp-Verzeichnis. Liefert <c>(ok, zipPath, status)</c> —
    /// <c>zipPath</c> ist der erzeugte ZIP-Pfad im Temp, den der Caller an sein
    /// Ziel verschiebt. Wird von <see cref="ExportGtcAsync"/> (User-ZIP) und
    /// <see cref="ExportGo2CamAsync"/> (Transfer-Verzeichnis) genutzt.
    private async Task<(bool ok, string? zipPath, string status)> RunGtcBuildAsync(
        AssemblyWithChildren loaded, PropertyMappingFile mapping, string tempRoot)
    {
        // Build-Kern liegt geteilt in GtcBuildService — IDENTISCHE Logik fuer
        // GUI (hier) und CLI, keine Duplizierung. Der Viewer mappt nur seine
        // AppPaths auf GtcBuildPaths.
        var paths = new GtcBuildPaths(
            StepDir:             _paths.StepDir,
            PartsDir:            _paths.PartsDir,
            AssembliesDir:       _paths.AssembliesDir,
            PictureDir:          _paths.PictureDir,
            DrawingDir:          _paths.DrawingDir,
            PropertyMappingPath: _paths.PropertyMapping,
            GtcDllDir:           _paths.GtcDllDir);

        var r = await new GtcBuildService().BuildAsync(loaded, mapping, paths, tempRoot);
        return (r.Ok, r.ZipPath, r.Status);
    }

    /// CAM-Liste → "Export GO2cam": exportiert das selektierte Tool als GTC-ZIP
    /// in das Transfer-Verzeichnis (<see cref="AppPaths.GtcTransferDir"/> =
    /// GO2cams ZZPDMGTC) und stoesst GO2cam per Fenster-Message zur Konvertierung
    /// an. Laeuft GO2cam nicht (kein GO2CAMWND-Handle), bleibt das ZIP liegen und
    /// der User wird per Hinweis gebeten, GO2cam zu starten.
    [RelayCommand]
    public async Task ExportGo2CamAsync()
    {
        if (string.IsNullOrEmpty(SelectedManufactId)) return;

        // Pre-Check: gleiche Mapping-Pruefung wie beim GTC-Export.
        var repo = _repoFactory();
        var loaded = await repo.LoadAsync(SelectedManufactId);
        if (loaded is null) { ExportStatus = "Baugruppe nicht gefunden"; return; }

        var mapping = PropertyMappingLoader.Load(_paths.PropertyMapping);
        var missing = FindUnmappedChildren(loaded, mapping);
        if (missing.Count > 0)
        {
            var msg = "Folgende Komponenten haben keinen Eintrag in property_mapping.json:\n\n"
                    + string.Join("\n", missing.Select(m => $"  • {m.CompId}  (Group {m.GroupNo}/{m.SubGroup})  {m.Description}"))
                    + "\n\nBitte erst die fehlenden Mappings ergänzen, bevor du nach GO2cam exportierst.";
            System.Windows.MessageBox.Show(msg, "GO2cam-Export — Mapping fehlt",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
            ExportStatus = $"Abgebrochen — {missing.Count} Komponente(n) ohne Mapping.";
            return;
        }

        var safeName = MdmTooling.Core.Util.FileNameSanitizer.Sanitize(SelectedManufactId).Replace(';', '_');
        var tempRoot = Path.Combine(Path.GetTempPath(), "MdmToolingViewer", "Export-" + Guid.NewGuid().ToString("N"));
        ExportStatus = "Exportiere für GO2cam ...";
        try
        {
            Directory.CreateDirectory(tempRoot);
            var (ok, zipPath, status) = await RunGtcBuildAsync(loaded, mapping, tempRoot);
            if (!ok || zipPath is null) { ExportStatus = status; return; }

            // 1) ZIP ins GO2cam-Transfer-Verzeichnis (ZZPDMGTC) KOPIEREN.
            //    File.Copy statt File.Move: laufwerksuebergreifend robust
            //    (Temp liegt auf C:, Transfer-Dir oft auf D:). Ein cross-volume
            //    File.Move ist Copy+Delete und kann scheitern, solange die native
            //    GTC-DLL/Antivirus noch ein Handle auf das frische ZIP haelt — dann
            //    landet KEIN ZIP im Transfer-Verzeichnis. Copy liest nur die Quelle;
            //    das Temp-ZIP raeumt der finally-Block weg. Das kopierte ZIP ist
            //    byte-identisch zum GTC-Export (gleicher RunGtcBuildAsync-Output).
            Directory.CreateDirectory(_paths.GtcTransferDir);
            var target = Path.Combine(_paths.GtcTransferDir, safeName + ".zip");
            File.Copy(zipPath, target, overwrite: true);
            if (!File.Exists(target))
            {
                ExportStatus = $"GO2cam-Export-Fehler: ZIP nicht im Transfer-Verzeichnis ({target}).";
                return;
            }
            var sizeKb = new FileInfo(target).Length / 1024;

            // 2) Eigenes Fenster-Handle in PDMWND hinterlegen (Rueckkanal fuer GO2cam).
            var mdmHwnd = TryGetMainWindowHandle();
            if (mdmHwnd is { } h)
                MdmRegistry.WriteHkcuDword(MdmRegistry.Go2CamSubKey, MdmRegistry.PdmWndValue, h);

            // 3) GO2cam-Handle aus GO2CAMWND lesen und Konvertierung anstoßen.
            var wnd = MdmRegistry.ReadHkcuHandle(MdmRegistry.Go2CamSubKey, MdmRegistry.Go2CamWndValue);
            if (wnd is { } w && w != 0)
            {
                var res = Go2CamInterop.RaiseAndConvert(new IntPtr(w));
                if (res.Success)
                {
                    // Erfolgsfall: kein Popup — nur Status. Die MessageBox erscheint
                    // bewusst nur im Fehlerfall (Signal fehlgeschlagen / GO2cam läuft nicht).
                    ExportStatus = $"GO2cam: {res.Message} ({status}, {sizeKb} KB) → {target}";
                }
                else
                {
                    ExportStatus = $"Export OK ({target}, {sizeKb} KB), aber GO2cam-Signal fehlgeschlagen: {res.Message}";
                    System.Windows.MessageBox.Show(
                        $"GTC-Paket exportiert nach\n{target}\n\nAber das GO2cam-Signal ist fehlgeschlagen:\n{res.Message}",
                        "GO2cam-Signal fehlgeschlagen", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                }
            }
            else
            {
                ExportStatus = $"GTC exportiert ({status}, {sizeKb} KB) → {target} — GO2cam läuft nicht.";
                System.Windows.MessageBox.Show(
                    $"GTC-Paket wurde nach\n{target}\n({sizeKb} KB) exportiert.\n\nGO2cam scheint nicht zu laufen — bitte GO2cam starten und den Export erneut auslösen.",
                    "GO2cam nicht aktiv", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            ExportStatus = "GO2cam-Export-Fehler: " + ex.Message;
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
            catch { /* ignore */ }
        }
    }

    /// HWND des MDM-Hauptfensters als 32-Bit-Wert (fuer den PDMWND-Registry-
    /// Eintrag). <c>null</c> wenn das Fenster (noch) nicht verfuegbar ist.
    private static int? TryGetMainWindowHandle()
    {
        try
        {
            var w = System.Windows.Application.Current?.MainWindow;
            if (w is null) return null;
            var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
            return h == IntPtr.Zero ? null : (int)h;
        }
        catch { return null; }
    }

    /// Liefert alle Children deren Group:Sub keinen (auch keinen Wildcard-)
    /// Eintrag in property_mapping.json hat. Dient als Pre-Export-Gate —
    /// solange auch nur eine Komponente unbekannt ist, wird der GTC-Export
    /// abgebrochen, weil das Resultat in MC sonst unvollstaendig waere.
    /// Lookup-Reihenfolge wie ueberall: GroupNo (Asm-Side) zuerst, dann
    /// Component.GroupId (Comp-Side) als Fallback.
    private List<(string CompId, int? GroupNo, int? SubGroup, string Description)>
        FindUnmappedChildren(AssemblyWithChildren loaded, PropertyMappingFile mapping)
    {
        var result = new List<(string, int?, int?, string)>();
        foreach (var child in loaded.Children)
        {
            if (child.Component is null) continue;
            var gm = mapping.Find(child.GroupNo, child.SubGroup)
                  ?? mapping.Find(child.Component.GroupId, child.Component.SubGroup);
            if (gm is null)
            {
                result.Add((
                    child.CompId.Trim(),
                    child.GroupNo,
                    child.SubGroup,
                    (child.Component.Description ?? "").Trim()));
            }
        }
        return result;
    }

}
