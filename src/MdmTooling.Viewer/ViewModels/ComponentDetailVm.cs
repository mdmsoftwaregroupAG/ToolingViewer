using System.Collections.ObjectModel;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using CommunityToolkit.Mvvm.ComponentModel;
using HelixToolkit.Wpf;
using MdmTooling.Core.Formats;
using MdmTooling.Data.Entities;
using MdmTooling.Gtc.Mapping;
using MdmTooling.Viewer.Services;

namespace MdmTooling.Viewer.ViewModels;

/// Zeigt EIN Bauteil (das in der Children-Tabelle selektierte) isoliert mit
/// component-spezifischen Maßen — Schneidenlänge, Gesamtlänge, DC — die alle
/// aus dem Component-Mapping (`value_to_property`) stammen.
public partial class ComponentDetailVm : ObservableObject
{
    private readonly PartFileResolver _resolver;
    private readonly MdmPrtReader _prtReader = new();

    public ObservableCollection<Visual3D> SceneItems { get; } = new();

    [ObservableProperty] private string title = "(kein Bauteil ausgewählt)";
    [ObservableProperty] private string info = "";
    [ObservableProperty] private bool showDimension = true;
    [ObservableProperty] private bool showDxf = true;
    [ObservableProperty] private bool show3D = true;
    [ObservableProperty] private bool showOrigin = true;
    [ObservableProperty] private bool isTransparent;
    [ObservableProperty] private bool showEdges = true;
    [ObservableProperty] private SectionMode sectionMode;
    [ObservableProperty] private double sectionPosition = 0.5;
    [ObservableProperty] private bool sectionTransparent;
    [ObservableProperty] private bool hasContent;
    [ObservableProperty] private bool hasDxf;

    public bool IsSectionActive => SectionMode != SectionMode.None;

    private readonly SceneVisualState _visualState = new();

    private string? _dxfPath;
    private DxfData? _dxfData;
    private Visual3D? _dxfVisual;
    private Visual3D? _meshVisual;
    private Visual3D? _originVisual;

    public ObservableCollection<DxfLayerToggle> DxfLayers { get; } = new();

    private double _cuttingLen;
    private double _stage1Len;        // Länge erste Stufe / Pilot (LU2 aus Component-Mapping)
    private double _lmaxValue;        // Max. Tiefe (LMAX) — Bohrer
    private double _elMaxValue;       // Einspannlänge max (ELMAX) — Spannzange
    private double _elMinValue;       // Einspannlänge min (ELMIN) — Spannzange
    private double _compTotalLen;
    private double _lfValue;          // Nominallänge (LF) — nur fuer adaptive_items
    private double _helixValue;       // Spiralwinkel (HELIX)
    private double _dcValue;          // Hauptdurchmesser (DC)
    private double _dcPilotValue;     // Pilotdurchmesser (DCBN) — separat sichtbar
    private double _dcMinValue;       // DCBN / DCONMN / DCBX (für Min-Max-Range)
    private double _dcMaxValue;       // DCON / DCBX (Max-Spann-Ø)
    private double _bdValue;          // BD = Körperdurchmesser
    private double _dcxValue;         // DCX = Aussendurchmesser (Eckmesserkopf, separat von DC)
    private double _dmmValue;         // DMM = Schaftdurchmesser (Bohrer / Fräser)
    private double _sigValue;         // Spitzenwinkel (SIG)
    private double _sig2Value;        // Sekundärwinkel (z.B. Stufenbohrer Val6)
    private double _kaprValue;        // KAPR = Anstellwinkel (Eckmesserkopf etc.)
    private double _zpscValue;        // ZPSC = Z-Pos. Schraube
    private double _zefpValue;        // ZEFP = Zähnezahl (informativ)
    private double _reValue;          // RE = Eckenradius (positiv-Zweig von Val7 conditional)
    private double _chwValue;         // CHW = Fasen-Breite (negativ-Zweig von Val7 conditional)
    private string? _gtcClassId;      // Aktuelle gtc_generic_class_id — fuer MC-konsistente Beschriftung
    private bool _isToolItem;         // tool_type == "tool_item" — unterdrueckt Schaft-Bemaßung bei Haltern
    private double _bboxMinX, _bboxMaxX;
    private double _radialExtent;
    private ModelVisual3D? _dimensionVisual;

    public ComponentDetailVm(PartFileResolver resolver)
    {
        _resolver = resolver;
    }

    public void Load(ChildRowVm? child, ToolComp? comp, PropertyMappingFile? mapping)
    {
        SceneItems.Clear();
        _dimensionVisual = null;
        _dxfVisual = null;
        _dxfData = null;
        _originVisual = null;
        _visualState.Reset();
        // Bestehende Layer-Toggles abmelden, sonst feuert IsVisible-PropChanged in den
        // alten Einträgen weiter und ruft UpdateDxfVisual mit veralteten Daten auf.
        foreach (var lt in DxfLayers) lt.PropertyChanged -= OnLayerToggleChanged;
        DxfLayers.Clear();
        _meshVisual = null;
        _dxfPath = null;
        HasDxf = false;
        _cuttingLen = _stage1Len = _lmaxValue = _elMaxValue = _elMinValue = _compTotalLen = _lfValue = 0;
        _dcValue = _dcPilotValue = _dcMinValue = _dcMaxValue = _bdValue = _dcxValue = _dmmValue = 0;
        _sigValue = _sig2Value = _helixValue = 0;
        _kaprValue = _zpscValue = _zefpValue = 0;
        _reValue = _chwValue = 0;
        _gtcClassId = null;
        _isToolItem = false;
        _bboxMinX = _bboxMaxX = _radialExtent = 0;

        if (child is null)
        {
            Title = "(kein Bauteil ausgewählt)";
            Info  = "";
            HasContent = false;
            return;
        }

        Title = $"{child.CompId.Trim()} — {child.Description}";
        Info  = $"Group: {child.GroupNo}/{child.SubGroup}   PosIndex: {child.PosIndex}";

        // DXF unabhängig vom Mesh suchen — funktioniert auch wenn keine MdmPrt vorhanden.
        _dxfPath = _resolver.FindDxf(child.CompId);
        HasDxf = _dxfPath != null;
        if (HasDxf && _dxfPath != null)
        {
            _dxfData = DxfRenderer.Parse(_dxfPath);
            foreach (var name in _dxfData.Layers)
            {
                // Layer "2" und "SK2" standardmäßig ausgeblendet (Hilfslinien-/Skizzen-
                // Layer, die meist nicht im Komponenten-Outline gewünscht sind).
                bool defaultVisible = !IsHiddenByDefault(name);
                var t = new DxfLayerToggle { Name = name, IsVisible = defaultVisible };
                t.PropertyChanged += OnLayerToggleChanged;
                DxfLayers.Add(t);
            }
        }

        var meshPath = _resolver.FindMdmPrt(child.CompId);
        if (meshPath is null)
        {
            Info += "   (no mesh)";
            UpdateDxfVisual();   // DXF trotzdem anzeigen wenn vorhanden
            if (HasDxf) HasContent = true;
            return;
        }

        try
        {
            var doc = _prtReader.Read(meshPath, decodeMesh: true);
            var bb = doc.BoundingBox;
            _bboxMinX = bb.MinX;
            _bboxMaxX = bb.MaxX;
            _radialExtent = Math.Max(
                Math.Max(Math.Abs(bb.MinY), Math.Abs(bb.MaxY)),
                Math.Max(Math.Abs(bb.MinZ), Math.Abs(bb.MaxZ)));

            // Mesh ohne Transform am Origin — pro Body eigene Diffuse-Farbe aus MdmPrt.
            var fallback = Visual3DHelpers.ColorForId(child.CompId);
            _meshVisual = Visual3DHelpers.BuildBodiesVisual(doc, fallback, child.CompId);
            if (Show3D && _meshVisual is ModelVisual3D mv && mv.Children.Count > 0)
                SceneItems.Add(_meshVisual);

            // Component-Maße aus Mapping (value_to_property reverse-lookup).
            // Nutzt Find()-Extension mit Wildcard-Fallback ("M:*") — sonst
            // greift z.B. bei Messerkopf (SubGroup 0..4, Mapping als "130:*"
            // gepflegt) der exakte Lookup nicht und alle Bemassungen fehlen.
            if (mapping != null && comp != null)
            {
                var compGm = mapping.Find(child.GroupNo, child.SubGroup);
                if (compGm != null)
                {
                    var vals = ExtractComponentVals(comp);
                    _gtcClassId = compGm.GtcGenericClassId;
                    _isToolItem = string.Equals(compGm.ToolType, "tool_item",
                                      StringComparison.OrdinalIgnoreCase);
                    // Reibahlen / REASCYLS haben beide ISO-Properties LE
                    // (cutting edge length) UND LU (usable length) als separate
                    // Felder. Form-Label „Schneidenlänge" zeigt LE, „Max. Tiefe"
                    // zeigt LUX (≈LU). Daher LE bevorzugt fuer _cuttingLen,
                    // sonst Fallback auf LU. Fuer Bohrer/Fraeser ohne LE
                    // bleibt LU der Hauptwert wie bisher.
                    _cuttingLen   = ResolveByPropertyName(compGm, vals, "LE")
                                  ?? ResolveByPropertyName(compGm, vals, "LU")   ?? 0;
                    _stage1Len    = ResolveByPropertyName(compGm, vals, "LU2")  ?? 0;
                    // GTC-Standard: APMX = Max. Schnitttiefe (Bohrer/Fräser).
                    // Fallback „LMAX" für Legacy-Mappings; zusätzlich LU als
                    // Letzter Fallback fuer Reibahlen wo APMX nicht gepflegt
                    // ist und LU semantisch die Max-Tiefe darstellt.
                    _lmaxValue    = ResolveByPropertyName(compGm, vals, "APMX")
                                  ?? ResolveByPropertyName(compGm, vals, "LMAX")
                                  ?? (_cuttingLen > 0 && ResolveByPropertyName(compGm, vals, "LE") is not null
                                       ? ResolveByPropertyName(compGm, vals, "LU") : null)
                                  ?? 0;
                    _elMaxValue   = ResolveByPropertyName(compGm, vals, "ELMAX") ?? 0;
                    _elMinValue   = ResolveByPropertyName(compGm, vals, "ELMIN") ?? 0;
                    _compTotalLen = ResolveByPropertyName(compGm, vals, "OAL")   ?? 0;
                    // Nominallänge LF — nur fuer adaptive_items (Halter / Adapter)
                    // anzeigen. Bei tool_items (Schneiden) hat LF teils fragwuer-
                    // dige Werte (z.B. P8207503: Val9=6) und ueberschneidet sich
                    // semantisch mit OAL — deshalb dort unterdruecken.
                    _lfValue      = string.Equals(compGm.ToolType, "adaptive_item",
                                          StringComparison.OrdinalIgnoreCase)
                                    ? ResolveByPropertyName(compGm, vals, "LF") ?? 0
                                    : 0;
                    _dcValue      = ResolveByPropertyName(compGm, vals, "DC")  ?? 0;
                    _dcPilotValue = ResolveByPropertyName(compGm, vals, "DCBN") ?? 0;
                    _dcMinValue   = _dcPilotValue > 0 ? _dcPilotValue
                                  : ResolveByPropertyName(compGm, vals, "DCONMN") ?? 0;
                    _dcMaxValue   = ResolveByPropertyName(compGm, vals, "DCON") ?? 0;
                    // DCBX = "Diameter clamping max" (Spannzange) → wie DCON.
                    if (_dcMaxValue <= 0)
                        _dcMaxValue = ResolveByPropertyName(compGm, vals, "DCBX") ?? 0;
                    _bdValue      = ResolveByPropertyName(compGm, vals, "BD")  ?? 0;
                    _dcxValue     = ResolveByPropertyName(compGm, vals, "DCX") ?? 0;
                    _kaprValue    = ResolveScopedPropertyValue(compGm, vals, "KAPR")
                                  ?? ResolveByPropertyName(compGm, vals, "KAPR") ?? 0;
                    _zpscValue    = ResolveByPropertyName(compGm, vals, "ZPSC") ?? 0;
                    _zefpValue    = ResolveByPropertyName(compGm, vals, "ZEFP") ?? 0;
                    // Schaft-Durchmesser nur fuer tool_items (Cutter/Drills/Taps),
                    // NICHT fuer adaptive_items (Halter/Adapter) — sonst wuerde
                    // bei einem HSK-A63-Halter dessen DCON=63 als "Schaft 63 mm"
                    // fehlbeschriftet, weil Halter ein machine-Connection-DCON
                    // tragen ohne selbst einen Werkzeug-Schaft zu haben.
                    // Bei tool_items: bevorzugt machine-side DCON, Fallback DMM.
                    _dmmValue     = _isToolItem
                                    ? (ResolveConnectionPropertyValue(compGm, vals, "machine", "DCON")
                                       ?? ResolveByPropertyName(compGm, vals, "DMM") ?? 0)
                                    : 0;
                    _sigValue     = ResolveByPropertyName(compGm, vals, "SIG")   ?? 0;
                    _sig2Value    = ResolveByPropertyName(compGm, vals, "SIG2")  ?? 0;
                    // GTC-Standard: FHA = Drallwinkel/Helix angle. Fallback "HELIX" für Legacy.
                    _helixValue   = ResolveByPropertyName(compGm, vals, "FHA")
                                  ?? ResolveByPropertyName(compGm, vals, "HELIX") ?? 0;
                    // Eckenradius (RE) / Fase (CHW) sind ein vorzeichen-abhaengiges
                    // Pair auf demselben Val-Slot (typisch Val7 fuer Schaftfraeser /
                    // Eckradiusfraeser): Val7>0 → RE, Val7<0 → CHW (immer als
                    // positiver Betrag emittiert). Genau einer von beiden ist >0.
                    var cond = ResolveConditionalValue(compGm, vals);
                    if (cond is { } c)
                    {
                        if (string.Equals(c.Code, "RE", StringComparison.OrdinalIgnoreCase))
                            _reValue = c.Value;
                        else if (string.Equals(c.Code, "CHW", StringComparison.OrdinalIgnoreCase))
                            _chwValue = c.Value;
                    }
                }
            }

            // Schaft-Ø Mesh-Fallback: wenn weder DMM (value_to_property) noch
            // DCON (machine-Connection-Interface) gepflegt sind, geometrisch
            // aus dem Mesh ableiten — max. radiale Ausdehnung sqrt(y²+z²) der
            // Vertices im linken X-Slice (Schaft-Ende bei MinX). Greift fuer
            // Drills wo Val10 in der DB leer ist. Nur fuer tool_items —
            // Halter haben keinen Schaft im Werkzeug-Sinn.
            if (_isToolItem && _dmmValue <= 0)
                _dmmValue = MdmTooling.Core.Models.MeshGeometry.DeriveShankDiameter(doc);

            UpdateDimensionVisual();
            UpdateDxfVisual();

            SceneItems.Add(LightingHelper.CreateCadLightRig());

            // Sticky-Preferences (Transparenz / Randkurven / Schnitt / Nullpunkt)
            // auf die frisch gebaute Szene re-applyen — sonst geht z.B. das
            // Nullpunkt-Kreuz beim Item-Wechsel verloren.
            if (IsTransparent) _visualState.ApplyTransparency(SceneItems, true);
            if (!ShowEdges) _visualState.ApplyEdgeVisibility(SceneItems, false);
            if (SectionMode != SectionMode.None) ReapplySection();
            UpdateOriginVisual();

            HasContent = true;
        }
        catch
        {
            Info += "   (mesh unreadable)";
            HasContent = false;
        }
    }

    partial void OnShowDimensionChanged(bool value) => UpdateDimensionVisual();
    partial void OnShowDxfChanged(bool value) => UpdateDxfVisual();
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

    partial void OnShow3DChanged(bool value)
    {
        if (_meshVisual is null) return;
        if (value && !SceneItems.Contains(_meshVisual)) SceneItems.Add(_meshVisual);
        else if (!value) SceneItems.Remove(_meshVisual);
    }

    private void UpdateOriginVisual()
    {
        if (_originVisual != null) { SceneItems.Remove(_originVisual); _originVisual = null; }
        if (!ShowOrigin) return;
        _originVisual = Visual3DHelpers.BuildOriginAxes();
        SceneItems.Add(_originVisual);
    }

    private void UpdateDxfVisual()
    {
        if (_dxfVisual != null) { SceneItems.Remove(_dxfVisual); _dxfVisual = null; }
        if (!ShowDxf || _dxfData is null) return;

        var visible = new HashSet<string>(
            DxfLayers.Where(l => l.IsVisible).Select(l => l.Name),
            StringComparer.OrdinalIgnoreCase);

        _dxfVisual = DxfRenderer.BuildVisual(_dxfData, visible);
        if (_dxfVisual != null) SceneItems.Add(_dxfVisual);
    }

    private void OnLayerToggleChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DxfLayerToggle.IsVisible))
            UpdateDxfVisual();
    }

    private static bool IsHiddenByDefault(string layerName)
        => layerName.Equals("2", StringComparison.OrdinalIgnoreCase)
        || layerName.Equals("SK2", StringComparison.OrdinalIgnoreCase);

    private void UpdateDimensionVisual()
    {
        if (_dimensionVisual != null)
        {
            SceneItems.Remove(_dimensionVisual);
            _dimensionVisual = null;
        }
        if (!ShowDimension) return;
        if (_compTotalLen <= 0 && _cuttingLen <= 0 && _lfValue <= 0 && _zpscValue <= 0
            && _dcValue <= 0 && _dcMaxValue <= 0 && _dcxValue <= 0) return;

        var root = new ModelVisual3D();
        double oal = Math.Max(_bboxMaxX - _bboxMinX, Math.Max(_compTotalLen, _lfValue));
        // Bauteil-Skala fuer Bemassungs-Positionierung UND fuer Pfeil-
        // Groesse (Visual3DHelpers cap't intern auf die jeweilige Mass-
        // Laenge — kleine Masse bekommen kleine Pfeile, grosse normale).
        double arrowLen  = Math.Max(2.0, oal * 0.025);

        // ─── Axiale Maße sammeln, nach Länge sortieren (längstes außen) ───
        // Beschriftung folgt ISO-13399 / PLIB-Property-Codes — kompakt und
        // tool-typ-unabhaengig. LU bleibt LU egal ob Bohrer oder Fraeser;
        // die fruehere MC-aligned doppelte Beschriftungs-Konvention
        // (LU↔APMX getauscht je nach gtc_generic_class_id) ist hier nicht
        // mehr noetig, weil der Code direkt das Property identifiziert.
        var axials = new List<(double XStart, double XEnd, string Label, double Length)>();
        if (_compTotalLen > 0)
            axials.Add((_bboxMinX, _bboxMinX + _compTotalLen, $"OAL  {_compTotalLen:F2} mm", _compTotalLen));
        // LF — Nominallänge bei adaptive_item-Komponenten (Halter / Adapter),
        // ab Bbox-Origin nach +X gemessen (= Gauge-Line bis Front-Face). Nur
        // wenn != OAL, sonst doppelte Bemaßung.
        if (_lfValue > 0 && Math.Abs(_lfValue - _compTotalLen) > 0.01)
            axials.Add((0, _lfValue, $"LF  {_lfValue:F2} mm", _lfValue));
        if (_cuttingLen > 0)
            axials.Add((_bboxMaxX - _cuttingLen, _bboxMaxX, $"LU  {_cuttingLen:F2} mm", _cuttingLen));
        if (_stage1Len > 0)
            axials.Add((_bboxMaxX - _stage1Len, _bboxMaxX, $"LU2  {_stage1Len:F2} mm", _stage1Len));
        if (_lmaxValue > 0)
            axials.Add((_bboxMaxX - _lmaxValue, _bboxMaxX, $"APMX  {_lmaxValue:F2} mm", _lmaxValue));
        if (_elMaxValue > 0)
            axials.Add((_bboxMaxX - _elMaxValue, _bboxMaxX, $"ELMAX  {_elMaxValue:F2} mm", _elMaxValue));
        if (_elMinValue > 0)
            axials.Add((_bboxMaxX - _elMinValue, _bboxMaxX, $"ELMIN  {_elMinValue:F2} mm", _elMinValue));
        // ZPSC — Z-Pos. Schraube, vom Bauteil-Origin in +X gemessen.
        if (_zpscValue > 0)
            axials.Add((_bboxMinX, _bboxMinX + _zpscValue, $"ZPSC  {_zpscValue:F2} mm", _zpscValue));
        // Längstes zuerst in der Liste — bekommt aber den HÖCHSTEN Z (außen).
        axials.Sort((a, b) => b.Length.CompareTo(a.Length));

        const double zStep = 14.0;
        double zBase = _radialExtent + 8.0;
        for (int i = 0; i < axials.Count; i++)
        {
            // i=0 (längstes) → zBase + (count-1)*zStep (außen)
            double z = zBase + (axials.Count - 1 - i) * zStep;
            var a = axials[i];
            Visual3DHelpers.AddAxialDim(root, a.XStart, a.XEnd, z, a.Label, oal);
        }

        // ─── Durchmesser-Maße sammeln, nach Wert sortieren, in X gestaffelt ───
        // DC bleibt das pure "Ø<wert>" — Hauptdurchmesser ist in CAD-
        // Zeichnungen Default; alle weiteren Durchmesser bekommen ihren
        // ISO-Code als Prefix damit klar ist welcher Wert gemeint ist.
        var dias = new List<(double Dia, string Label)>();
        if (_dcValue > 0)
        {
            dias.Add((_dcValue, $"Ø{_dcValue:F2} mm"));
            if (_dcPilotValue > 0 && Math.Abs(_dcPilotValue - _dcValue) > 1e-3)
                dias.Add((_dcPilotValue, $"DCBN  Ø{_dcPilotValue:F2} mm"));
        }
        else if (_dcMinValue > 0 && _dcMaxValue > _dcMinValue + 1e-3)
        {
            // Bohrfutter / ER-Spannzangenfutter mit echtem Bereich.
            dias.Add((_dcMaxValue, $"DCON  Ø{_dcMinValue:F2}–{_dcMaxValue:F2} mm"));
        }
        else if (_dcMaxValue > 0)
        {
            // Min == Max (z.B. PG-Spannzange, fester Spann-Ø) → einzelner Wert.
            dias.Add((_dcMaxValue, $"DCON  Ø{_dcMaxValue:F2} mm"));
        }
        else if (_dcMinValue > 0)
        {
            dias.Add((_dcMinValue, $"DCON  Ø{_dcMinValue:F2} mm"));
        }

        // BD (Spannzange-Body, Halter-Body etc.) — Aussendurchmesser.
        if (_bdValue > 0)
            dias.Add((_bdValue, $"BD  Ø{_bdValue:F2} mm"));
        // DCX = expliziter zweiter Aussendurchmesser (Eckmesserkopf, ≠ DC).
        if (_dcxValue > 0 && Math.Abs(_dcxValue - _dcValue) > 1e-3)
            dias.Add((_dcxValue, $"DCX  Ø{_dcxValue:F2} mm"));

        // DMM — Schaftdurchmesser (Bohrer / Fräser), separat AM SCHAFT-ENDE
        // links gerendert damit es nicht mit den Schneid-Durchmessern auf
        // der rechten Seite kollidiert.
        if (_dmmValue > 0)
        {
            double xShank = _bboxMinX - arrowLen * 2;
            Visual3DHelpers.AddDiameterDim(root, xShank, _dmmValue,
                $"DMM  Ø{_dmmValue:F2} mm", oal);
        }
        // Kleinster zuerst → links neben dem Werkzeug, größerer weiter außen rechts.
        dias.Sort((a, b) => a.Dia.CompareTo(b.Dia));

        double diaXBase = _bboxMaxX + arrowLen * 2;
        double diaXStep = arrowLen * 6;
        for (int i = 0; i < dias.Count; i++)
        {
            Visual3DHelpers.AddDiameterDim(root, diaXBase + i * diaXStep, dias[i].Dia,
                dias[i].Label, oal);
        }

        // ─── Winkel-Annotationen UNTER dem Werkzeug (negative Z), gestapelt ───
        // Eckenradius (RE) und Fase (CHW) sind technisch Längen, werden aber im
        // selben Annotation-Stack als reine Text-Label gerendert (zu klein für
        // sinnvolle Pfeil-Bemaßung am Schneideneck).
        var angles = new List<(double Value, string Label)>();
        if (_sigValue > 0)   angles.Add((_sigValue,   $"SIG  {_sigValue:F0}°"));
        if (_sig2Value > 0)  angles.Add((_sig2Value,  $"SIG2  {_sig2Value:F0}°"));
        if (_helixValue > 0) angles.Add((_helixValue, $"FHA  {_helixValue:F0}°"));
        if (_kaprValue > 0)  angles.Add((_kaprValue,  $"KAPR  {_kaprValue:F0}°"));
        if (_reValue > 0)    angles.Add((_reValue,    $"RE  {_reValue:F2} mm"));
        if (_chwValue > 0)   angles.Add((_chwValue,   $"CHW  {_chwValue:F2} mm"));
        if (_zefpValue > 0)  angles.Add((_zefpValue,  $"ZEFP  {_zefpValue:F0}"));
        angles.Sort((a, b) => b.Value.CompareTo(a.Value));
        for (int i = 0; i < angles.Count; i++)
            AddAngleLabel(root, _bboxMaxX, -(_radialExtent + 8 + i * 12), angles[i].Label);

        _dimensionVisual = root;
        SceneItems.Add(root);
    }

    private static void AddAngleLabel(ModelVisual3D root, double x, double z, string text)
    {
        // Bemassungs-Plane = XY-Welt-Ebene (Z=0). Der historische "z"-Parameter
        // bezeichnet den senkrechten Offset zur Werkzeug-Achse — landet auf
        // der Y-Komponente in der neuen Display-Ebene.
        root.Children.Add(new BillboardTextVisual3D
        {
            Position = new Point3D(x, z, 0),
            Text = text,
            Foreground = System.Windows.Media.Brushes.Black,
            FontSize = 13,
            FontWeight = System.Windows.FontWeights.Normal,
        });
    }

    private static IReadOnlyList<float?> ExtractComponentVals(ToolComp c)
    {
        return new float?[]
        {
            c.Val1, c.Val2, c.Val3, c.Val4, c.Val5, c.Val6, c.Val7, c.Val8, c.Val9, c.Val10,
            c.Val11, c.Val12, c.Val13, c.Val14, c.Val15, c.Val16, c.Val17, c.Val18, c.Val19, c.Val20,
            c.Val21, c.Val22, c.Val23, c.Val24, c.Val25,
        };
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
            // value_to_property erlaubt mehrere Codes pro Slot via Semikolon
            // ("LF;OAL"), beide werden hier gegen propName gematcht.
            foreach (var code in kv.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (string.Equals(code, propName, StringComparison.OrdinalIgnoreCase))
                    return ResolveValSlot(kv.Key, vals);
        }
        return null;
    }

    private static double? ResolveScopedPropertyValue(GroupMapping gm, IReadOnlyList<float?> vals, string propName)
    {
        if (gm.ScopedProperties == null) return null;
        foreach (var (slot, scoped) in gm.ScopedProperties)
        {
            if (string.Equals(scoped.Code, propName, StringComparison.OrdinalIgnoreCase))
                return ResolveValSlot(slot, vals);
        }
        return null;
    }

    /// Misst den Schaft-Ø geometrisch aus dem Mesh als 2 × max. radiale
    /// Ausdehnung sqrt(y²+z²) der Vertices im linken X-Slice (= Schaft-Ende
    /// bei MinX, weil MDM-Konvention Tip→MaxX, Maschine→MinX). Slice-Breite
    /// = min(10% der X-Länge, 5 mm) — schmal genug damit der Cutter-Body
    /// nicht miterfasst wird, aber breit genug um genug Vertices auf der
    /// Schaft-Mantelfläche zu haben. Wird als Fallback genutzt wenn weder
    /// DMM noch DCON im Mapping gepflegt sind.
    // Schaft-Ø-Ableitung liegt jetzt geteilt in MdmTooling.Core.Models.MeshGeometry
    // (genutzt von dieser Detailansicht UND vom GTC-Build in GtcBuildService) —
    // eine Quelle, keine Duplizierung.

    /// Liest den vorzeichen-abhaengig zugeordneten Property-Wert aus
    /// `conditional_value_to_property` — typisch fuer Val7 bei Fraesern
    /// (Val7>0 → RE/Eckenradius, Val7<0 → CHW/Fase). Liefert (Code, |Wert|)
    /// fuer den ersten matchenden Slot, oder null wenn nichts greift.
    private static (string Code, double Value)? ResolveConditionalValue(
        GroupMapping gm, IReadOnlyList<float?> vals)
    {
        if (gm.ConditionalValueToProperty == null) return null;
        foreach (var (slot, cond) in gm.ConditionalValueToProperty)
        {
            var v = ResolveValSlot(slot, vals);
            if (v is null || v == 0) continue;
            var code = v > 0 ? cond.Positive : cond.Negative;
            if (string.IsNullOrEmpty(code)) continue;
            return (code!, Math.Abs(v.Value));
        }
        return null;
    }

    /// Liest einen Property-Wert aus einem connection_interface mit gegebener Seite
    /// ("machine" oder "workpiece"). Fuer 101:0 z.B. liefert das Val1=DCON aus dem
    /// machine-Interface — der Schaft-Ø, der in das ER-Spannfutter geht.
    private static double? ResolveConnectionPropertyValue(
        GroupMapping gm, IReadOnlyList<float?> vals, string side, string propName)
    {
        if (gm.ConnectionInterfaces == null) return null;
        foreach (var iface in gm.ConnectionInterfaces)
        {
            if (!string.Equals(iface.Side, side, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var kv in iface.ValueToProperty)
            {
                foreach (var code in kv.Value.Split(';',
                             StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (string.Equals(code, propName, StringComparison.OrdinalIgnoreCase))
                        return ResolveValSlot(kv.Key, vals);
                }
            }
        }
        return null;
    }
}
