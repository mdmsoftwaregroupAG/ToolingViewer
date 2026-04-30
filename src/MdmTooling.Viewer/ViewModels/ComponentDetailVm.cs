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
    [ObservableProperty] private bool showOrigin;
    [ObservableProperty] private bool hasContent;
    [ObservableProperty] private bool hasDxf;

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
    private double _lfValue;          // Nominallänge (LF aus Component-Mapping)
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
            _meshVisual = Visual3DHelpers.BuildBodiesVisual(doc, fallback);
            if (Show3D && _meshVisual is ModelVisual3D mv && mv.Children.Count > 0)
                SceneItems.Add(_meshVisual);

            // Component-Maße aus Mapping (value_to_property reverse-lookup).
            if (mapping != null && comp != null)
            {
                var compKey = $"{child.GroupNo ?? -1}:{child.SubGroup ?? 0}";
                if (mapping.Groups.TryGetValue(compKey, out var compGm))
                {
                    var vals = ExtractComponentVals(comp);
                    _cuttingLen   = ResolveByPropertyName(compGm, vals, "LU")   ?? 0;
                    _stage1Len    = ResolveByPropertyName(compGm, vals, "LU2")  ?? 0;
                    // GTC-Standard: APMX = Max. Schnitttiefe (Bohrer/Fräser).
                    // Fallback "LMAX" für Legacy-Mappings.
                    _lmaxValue    = ResolveByPropertyName(compGm, vals, "APMX")
                                  ?? ResolveByPropertyName(compGm, vals, "LMAX")  ?? 0;
                    _elMaxValue   = ResolveByPropertyName(compGm, vals, "ELMAX") ?? 0;
                    _elMinValue   = ResolveByPropertyName(compGm, vals, "ELMIN") ?? 0;
                    _compTotalLen = ResolveByPropertyName(compGm, vals, "OAL")   ?? 0;
                    _lfValue      = ResolveByPropertyName(compGm, vals, "LF")  ?? 0;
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
                    _dmmValue     = ResolveByPropertyName(compGm, vals, "DMM") ?? 0;
                    _sigValue     = ResolveByPropertyName(compGm, vals, "SIG")   ?? 0;
                    _sig2Value    = ResolveByPropertyName(compGm, vals, "SIG2")  ?? 0;
                    // GTC-Standard: FHA = Drallwinkel/Helix angle. Fallback "HELIX" für Legacy.
                    _helixValue   = ResolveByPropertyName(compGm, vals, "FHA")
                                  ?? ResolveByPropertyName(compGm, vals, "HELIX") ?? 0;
                }
            }

            UpdateDimensionVisual();
            UpdateDxfVisual();

            SceneItems.Add(LightingHelper.CreateCadLightRig());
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
        double arrowLen  = Math.Max(2.0, oal * 0.025);
        double arrowDiam = Math.Max(0.5, arrowLen * 0.35);

        // ─── Axiale Maße sammeln, nach Länge sortieren (längstes außen) ───
        var axials = new List<(double XStart, double XEnd, string Label, double Length)>();
        if (_compTotalLen > 0)
            axials.Add((_bboxMinX, _bboxMinX + _compTotalLen, $"Gesamtlänge {_compTotalLen:F2} mm", _compTotalLen));
        // Nominallänge nur anzeigen wenn sie sich VON der Gesamtlänge unterscheidet
        // (bei Bauteilen wie Taps ist LF == OAL — kein zweiter redundanter Bemaßungs-Pfeil).
        if (_lfValue > 0 && Math.Abs(_lfValue - _compTotalLen) > 0.01)
            axials.Add((0, _lfValue, $"Nominallänge {_lfValue:F2} mm", _lfValue));
        if (_cuttingLen > 0)
            axials.Add((_bboxMaxX - _cuttingLen, _bboxMaxX, $"Schneidenlänge {_cuttingLen:F2} mm", _cuttingLen));
        if (_stage1Len > 0)
            axials.Add((_bboxMaxX - _stage1Len, _bboxMaxX, $"Länge erste Stufe {_stage1Len:F2} mm", _stage1Len));
        if (_lmaxValue > 0)
            axials.Add((_bboxMaxX - _lmaxValue, _bboxMaxX, $"Max. Tiefe {_lmaxValue:F2} mm", _lmaxValue));
        if (_elMaxValue > 0)
            axials.Add((_bboxMaxX - _elMaxValue, _bboxMaxX, $"Einspannlänge max {_elMaxValue:F2} mm", _elMaxValue));
        if (_elMinValue > 0)
            axials.Add((_bboxMaxX - _elMinValue, _bboxMaxX, $"Einspannlänge min {_elMinValue:F2} mm", _elMinValue));
        // Z-Pos. Schraube — vom Bauteil-Origin in +X gemessen.
        if (_zpscValue > 0)
            axials.Add((_bboxMinX, _bboxMinX + _zpscValue, $"Z-Pos. Schraube {_zpscValue:F2} mm", _zpscValue));
        // Längstes zuerst in der Liste — bekommt aber den HÖCHSTEN Z (außen).
        axials.Sort((a, b) => b.Length.CompareTo(a.Length));

        const double zStep = 14.0;
        double zBase = _radialExtent + 8.0;
        for (int i = 0; i < axials.Count; i++)
        {
            // i=0 (längstes) → zBase + (count-1)*zStep (außen)
            double z = zBase + (axials.Count - 1 - i) * zStep;
            var a = axials[i];
            Visual3DHelpers.AddAxialDim(root, a.XStart, a.XEnd, z, a.Label, arrowLen, arrowDiam);
        }

        // ─── Durchmesser-Maße sammeln, nach Wert sortieren, in X gestaffelt ───
        var dias = new List<(double Dia, string Label)>();
        if (_dcValue > 0)
        {
            dias.Add((_dcValue, $"Ø{_dcValue:F2} mm"));
            if (_dcPilotValue > 0 && Math.Abs(_dcPilotValue - _dcValue) > 1e-3)
                dias.Add((_dcPilotValue, $"Ø{_dcPilotValue:F2} mm (Pilot)"));
        }
        else if (_dcMinValue > 0 && _dcMaxValue > _dcMinValue + 1e-3)
        {
            // Bohrfutter / ER-Spannzangenfutter mit echtem Bereich.
            dias.Add((_dcMaxValue, $"Ø{_dcMinValue:F2} – {_dcMaxValue:F2} mm"));
        }
        else if (_dcMaxValue > 0)
        {
            // Min == Max (z.B. PG-Spannzange, fester Spann-Ø) → einzelner Wert.
            dias.Add((_dcMaxValue, $"Ø{_dcMaxValue:F2} mm"));
        }
        else if (_dcMinValue > 0)
        {
            dias.Add((_dcMinValue, $"Ø{_dcMinValue:F2} mm"));
        }

        // Außendurchmesser BD (Spannzange-Body, Halter-Body etc.) — separat mit Suffix.
        if (_bdValue > 0)
            dias.Add((_bdValue, $"Ø{_bdValue:F2} mm (Außen)"));
        // DCX = explizit anderer Aussendurchmesser (Eckmesserkopf, Sonderfall ≠ DC).
        if (_dcxValue > 0 && Math.Abs(_dcxValue - _dcValue) > 1e-3)
            dias.Add((_dcxValue, $"Ø{_dcxValue:F2} mm (Außen)"));

        // Schaftdurchmesser DMM (Bohrer / Fräser) — separat AM SCHAFT-ENDE links rendern,
        // damit es nicht mit den Schneid-Durchmessern auf der rechten Seite kollidiert.
        if (_dmmValue > 0)
        {
            double xShank = _bboxMinX - arrowLen * 2;
            Visual3DHelpers.AddDiameterDim(root, xShank, _dmmValue,
                $"Ø{_dmmValue:F2} mm (Schaft)", arrowLen, arrowDiam);
        }
        // Kleinster zuerst → links neben dem Werkzeug, größerer weiter außen rechts.
        dias.Sort((a, b) => a.Dia.CompareTo(b.Dia));

        double diaXBase = _bboxMaxX + arrowLen * 2;
        double diaXStep = arrowLen * 6;
        for (int i = 0; i < dias.Count; i++)
        {
            Visual3DHelpers.AddDiameterDim(root, diaXBase + i * diaXStep, dias[i].Dia,
                dias[i].Label, arrowLen, arrowDiam);
        }

        // ─── Winkel-Annotationen UNTER dem Werkzeug (negative Z), gestapelt ───
        var angles = new List<(double Value, string Label)>();
        if (_sigValue > 0)   angles.Add((_sigValue,   $"Spitzenwinkel {_sigValue:F0}°"));
        if (_sig2Value > 0)  angles.Add((_sig2Value,  $"Sekundärwinkel {_sig2Value:F0}°"));
        if (_helixValue > 0) angles.Add((_helixValue, $"Spiralwinkel {_helixValue:F0}°"));
        if (_kaprValue > 0)  angles.Add((_kaprValue,  $"Anstellwinkel {_kaprValue:F0}°"));
        if (_zefpValue > 0)  angles.Add((_zefpValue,  $"Zähnezahl {_zefpValue:F0}"));
        angles.Sort((a, b) => b.Value.CompareTo(a.Value));
        for (int i = 0; i < angles.Count; i++)
            AddAngleLabel(root, _bboxMaxX, -(_radialExtent + 8 + i * 12), angles[i].Label);

        _dimensionVisual = root;
        SceneItems.Add(root);
    }

    private static void AddAngleLabel(ModelVisual3D root, double x, double z, string text)
    {
        root.Children.Add(new BillboardTextVisual3D
        {
            Position = new Point3D(x, 0, z),
            Text = text,
            Foreground = System.Windows.Media.Brushes.Black,
            FontSize = 14,
            FontWeight = System.Windows.FontWeights.SemiBold,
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
}
