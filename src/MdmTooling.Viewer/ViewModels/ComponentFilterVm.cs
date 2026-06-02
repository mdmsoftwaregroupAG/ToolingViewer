using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MdmTooling.Gtc.Mapping;
using MdmTooling.Viewer.Services;

namespace MdmTooling.Viewer.ViewModels;

/// View-Model fuer die Filter-Sektion oberhalb der Komponenten-Tabelle in
/// <c>ComponentLibraryView</c>. Drei Bereiche:
///   1. Bemassungsskizze (SVG via <see cref="ParamDiagramLoader"/>)
///   2. Sub-Gruppen-Dropdown ("Alle Typen" + alle Subs der aktiven Familie)
///   3. Dynamische Property-Filter-Inputs (TextBoxen pro ISO-Code, gemappt
///      via <see cref="GroupMapping.ValueToProperty"/>)
///
/// <see cref="Configure"/> wird vom <see cref="ComponentLibraryVm"/>
/// aufgerufen sobald Family/SubGroup wechselt — danach steht die UI auf der
/// neuen Skizze und die richtigen Filter-Felder sind sichtbar.
public partial class ComponentFilterVm : ObservableObject
{
    /// Wird gefeuert wenn sich ein Filter-Wert oder die Sub-Auswahl aendert.
    /// Der Library-VM haengt sich daran und triggert <c>View.Refresh()</c>.
    public event EventHandler? FilterChanged;

    /// Wenn der User in der Detail-Typ-Combo etwas waehlt: Library-VM soll
    /// seinen SelectedDetailMGroup-State synchron mitfuehren. Trennsignal
    /// vom generischen <see cref="FilterChanged"/>, weil dieser Wechsel
    /// zusaetzlich die Skizze + ggf. das Property-Mapping aktualisiert.
    public event EventHandler<DetailTypeChangedEventArgs>? DetailTypeRequested;

    [ObservableProperty] private ImageSource? diagramImage;
    [ObservableProperty] private string activeTypeName = "Alle Typen";
    [ObservableProperty] private bool hasDiagram;
    [ObservableProperty] private bool hasFilters;
    /// True wenn die aktuelle Sub-Aggregat eine Detail-Typ-Klassifikation
    /// in <see cref="ToolDetailTypes"/> hat (z.B. Schaftfraeser:
    /// Schlichtfraeser/Hartmetallfraeser/...). False sonst — die Combo wird
    /// dann ausgeblendet.
    [ObservableProperty] private bool hasDetailTypes;

    /// Detail-Typen fuer die aktuell aktive Sub-Aggregat. Erste Eintrag
    /// immer <c>"Alle Typen"</c> (MGroup=null). Combo-Items.
    public ObservableCollection<DetailTypeOption> AvailableDetailTypes { get; } = new();

    /// Filter-Eingaben — eine Zeile pro ISO-Property der aktuellen Group.
    public ObservableCollection<PropertyFilterEntry> PropertyFilters { get; } = new();

    private DetailTypeOption? _selectedDetailType;
    public DetailTypeOption? SelectedDetailType
    {
        get => _selectedDetailType;
        set
        {
            if (ReferenceEquals(_selectedDetailType, value)) return;
            _selectedDetailType = value;
            OnPropertyChanged();
            ActiveTypeName = value?.DisplayName ?? "Alle Typen";
            DetailTypeRequested?.Invoke(this, new DetailTypeChangedEventArgs(value?.MGroup));
        }
    }

    /// Default-Codes fuer den Fall dass keine Mappings verfuegbar sind
    /// (sehr neue Familien, leere DB). Sichert dass die Filter-Sektion nie
    /// komplett blank ist — der User sieht immer mindestens DC/OAL/LF/...
    /// Der Filter wertet pro Row trotzdem das row-eigene Mapping aus und
    /// blendet Rows ohne den Code aus, falls der Filter aktiv ist.
    private static readonly string[] _fallbackCodes =
        { "DC", "OAL", "LF", "LU", "APMX", "ZEFP", "RE", "DCON" };

    /// Rebuilds Diagramm + Detail-Combo + Filter-Eingaben basierend auf
    /// der aktiven Familie/Sub-Gruppe (im Ribbon gesetzt), den Mappings
    /// im aktuellen Scope, und den Detail-Typen (aus
    /// <see cref="ToolDetailTypes"/>).
    ///
    /// Detail-Combo: nur sichtbar wenn fuer eine der MGroups in der Sub-
    /// Aggregat ein Detail-Typ in <see cref="ToolDetailTypes"/> gepflegt
    /// ist. Sonst <see cref="HasDetailTypes"/>=false → Combo wird im
    /// XAML ausgeblendet.
    ///
    /// Filter-Inputs: Union der ISO-Property-Codes aus allen relevanten
    /// Mappings. Pro Row wird beim Match das row-eigene Mapping genutzt
    /// — Val-Slot-Bedeutung pro Sub-Gruppe ist unterschiedlich.
    public void Configure(
        ToolFamily? family,
        string? subGroup,
        int? selectedDetailMGroup,
        IReadOnlyList<int> aggregateMGroups,
        IReadOnlyList<GroupMapping> relevantMappings)
    {
        // 1. Detail-Typ-Combo: pro MGroup im Aggregat ToolPropText.Text1
        //    holen. Wenn keine Mappings da sind, bleibt die Liste leer
        //    (HasDetailTypes=false → Combo wird ausgeblendet).
        AvailableDetailTypes.Clear();
        AvailableDetailTypes.Add(new DetailTypeOption(null, "Alle Typen"));
        foreach (var dt in ToolDetailTypes.ForMGroups(aggregateMGroups))
            AvailableDetailTypes.Add(new DetailTypeOption(dt.MGroup, dt.DisplayName));

        HasDetailTypes = AvailableDetailTypes.Count > 1;

        // 2. Aktuelle Auswahl synchronisieren (ohne DetailTypeRequested-Event).
        var match = AvailableDetailTypes
            .FirstOrDefault(o => o.MGroup == selectedDetailMGroup)
            ?? AvailableDetailTypes.First();
        _selectedDetailType = match;
        OnPropertyChanged(nameof(SelectedDetailType));

        // 3. Diagram laden — Sub-Description zuerst, sonst Familie-Default.
        var diagramFile = family is { } f
            ? ToolDiagrams.GetDiagramFileName(f, subGroup ?? "")
            : null;
        DiagramImage = ParamDiagramLoader.Load(diagramFile);
        HasDiagram   = DiagramImage != null;

        // 4. Filter-Eingaben — Union der ISO-Codes aus allen relevanten
        //    Mappings. Pro Row wird beim Match das row-eigene Mapping
        //    verwendet, weil die Val-Slot-Bedeutung sich pro Sub-Gruppe
        //    unterscheidet (z.B. Val5 ist OAL bei 30:0, OAL+LF bei 110:0).
        //    Existierende User-Eingaben werden geleert — die alten Codes
        //    sind nach Sub-Wechsel u.U. nicht mehr in der Liste.
        UnsubscribeAll();
        PropertyFilters.Clear();

        var unionCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var gm in relevantMappings)
            foreach (var code in ComponentPropertyResolver.EnumerateMappedCodes(gm))
                unionCodes.Add(code);

        // Fallback wenn noch keine Mappings da sind (DB-load nicht durch,
        // oder Familie ohne einzigen gepflegten Eintrag) — sicherer
        // Default-Set, damit die UI nie ohne Filter dasteht.
        if (unionCodes.Count == 0)
            foreach (var c in _fallbackCodes) unionCodes.Add(c);

        foreach (var code in PropertyLabels.OrderedFilterProperties(unionCodes).Distinct())
        {
            var entry = new PropertyFilterEntry(code, PropertyLabels.FormatLabel(code));
            entry.PropertyChanged += OnFilterEntryChanged;
            PropertyFilters.Add(entry);
        }

        HasFilters     = PropertyFilters.Count > 0;
        ActiveTypeName = match.DisplayName;
        if (string.IsNullOrEmpty(ActiveTypeName)) ActiveTypeName = "Alle Typen";

        FilterChanged?.Invoke(this, EventArgs.Empty);
    }

    /// Prueft ob eine Row alle aktiven Property-Filter erfuellt. Toleranz
    /// fuer Float-Vergleich: 0.01 — passt zu MDM-Praxis (Vals sind in mm,
    /// Maesse selten &lt;0.05 genau). Resolve-Strategie: row-eigenes
    /// <see cref="ComponentRowVm.GroupMapping"/>, NICHT ein Filter-VM-
    /// globales Mapping — verschiedene Sub-Gruppen mappen Val-Slots
    /// unterschiedlich, das row-eigene Mapping ist die einzige korrekte
    /// Wahrheit pro Row.
    public bool MatchesRow(ComponentRowVm row)
    {
        if (PropertyFilters.Count == 0) return true;

        foreach (var f in PropertyFilters)
        {
            // Min/Max bilden die Filter-Range. Ist beides null → kein
            // Filter aktiv (leere oder ungueltige Eingabe). Wird in
            // PropertyFilterEntry.OnInputChanged konsistent gesetzt.
            if (f.Min is null && f.Max is null) continue;

            var actual = row.GetPropertyValue(f.Code);
            // Row hat diesen Code nicht gemappt → kann den Filter
            // definitiv nicht erfuellen, also raus aus der Liste.
            if (actual is null) return false;

            if (f.Min is { } min && actual.Value < min) return false;
            if (f.Max is { } max && actual.Value > max) return false;
        }
        return true;
    }

    /// Setzt alle Filter-Inputs zurueck (Behaelt aber Sub-Auswahl + Diagram).
    [RelayCommand]
    private void ResetFilters()
    {
        var changed = false;
        foreach (var f in PropertyFilters)
        {
            if (string.IsNullOrEmpty(f.Input)) continue;
            f.Input = "";
            changed = true;
        }
        if (changed) FilterChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnFilterEntryChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // Refresh nur bei Aenderungen die das Filter-Ergebnis beeinflussen.
        // Min/Max sind die Wahrheitsquelle; IsActive ist nur abgeleitet
        // (fuer Validation-Visuals im XAML), triggert aber kein Refresh
        // mehr direkt — sonst doppeltes Refresh pro Eingabe.
        if (e.PropertyName != nameof(PropertyFilterEntry.Min)
            && e.PropertyName != nameof(PropertyFilterEntry.Max)) return;
        FilterChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UnsubscribeAll()
    {
        foreach (var f in PropertyFilters) f.PropertyChanged -= OnFilterEntryChanged;
    }
}

/// Eintrag in der Detail-Typ-Combo. <see cref="MGroup"/>=null bedeutet
/// "Alle Typen" (kein Detail-Filter, alle MGroups der Sub-Aggregat sichtbar).
public sealed class DetailTypeOption
{
    public int? MGroup { get; }
    public string DisplayName { get; }

    public DetailTypeOption(int? mGroup, string displayName)
    {
        MGroup      = mGroup;
        DisplayName = displayName;
    }

    public override string ToString() => DisplayName;
}

/// Event-Args fuer <see cref="ComponentFilterVm.DetailTypeRequested"/>.
public sealed class DetailTypeChangedEventArgs : EventArgs
{
    public int? MGroup { get; }
    public DetailTypeChangedEventArgs(int? mGroup) => MGroup = mGroup;
}

/// Eine Zeile in der Filter-Sektion: Code (z.B. "DC"), DE-Label
/// ("Durchmesser (DC)"), User-Eingabe als Text, geparste Min/Max-Range.
///
/// Unterstuetzte Eingabe-Formate (Komma → Punkt-Konvertierung implizit):
///   ""             → kein Filter (Min=null, Max=null)
///   "20"           → exakt 20 (±0.01 Toleranz)
///   "20-25"        → Bereich [20, 25]
///   "20..25"       → Bereich [20, 25] (alternative Notation)
///   ">20" / ">=20" → groesser / groesser-gleich 20
///   "&lt;20" / "&lt;=20" → kleiner / kleiner-gleich 20
///   "20+"          → 20 oder mehr (Kurzform fuer ">=20")
///   "20-"          → 20 oder mehr (Kurzform fuer ">=20", Halbrange)
///
/// <see cref="IsActive"/> ist nur fuers UI-Feedback (z.B. roter Border bei
/// nicht-leerem aber unparsbarem Input). Die Filterlogik nutzt direkt
/// <see cref="Min"/>/<see cref="Max"/>.
public partial class PropertyFilterEntry : ObservableObject
{
    public string Code  { get; }
    public string Label { get; }

    /// Kleine Toleranz fuer Single-Value-Filter ("20" matcht 19.99..20.01).
    /// Die DB speichert MDM-Vals als <c>real</c> (float32) — Rundungsfehler
    /// im Bereich von 1e-5 sind realistisch, 0.01 ist eine konservative
    /// Praxis-Toleranz.
    private const float ExactTolerance = 0.01f;

    [ObservableProperty] private string input = "";
    [ObservableProperty] private float? min;
    [ObservableProperty] private float? max;
    [ObservableProperty] private bool isActive;

    public PropertyFilterEntry(string code, string label)
    {
        Code  = code;
        Label = label;
    }

    partial void OnInputChanged(string value)
    {
        var (newMin, newMax, ok) = Parse(value);
        if (ok)
        {
            // Reihenfolge: Min/Max ZUERST setzen, weil
            // ComponentFilterVm.MatchesRow direkt darauf schaut.
            Min = newMin;
            Max = newMax;
            IsActive = newMin.HasValue || newMax.HasValue;
        }
        else
        {
            IsActive = false;
            Min = null;
            Max = null;
        }
    }

    /// Parst die User-Eingabe. Liefert (Min, Max, ok). <c>ok=false</c>
    /// signalisiert "konnte nicht parsen" — Caller setzt dann die Range
    /// hart auf null/null und visualisiert ggf. einen Fehler. Leere
    /// Eingabe gilt als gueltig (ok=true) mit Min=null/Max=null
    /// (= kein Filter).
    private static (float? Min, float? Max, bool Ok) Parse(string raw)
    {
        var s = (raw ?? "").Trim();
        if (string.IsNullOrEmpty(s)) return (null, null, true);

        // Komma als Dezimaltrenner zulassen (DE-Eingabe-Konvention).
        s = s.Replace(',', '.');

        // ">=", "<=" zuerst pruefen (vor "<", ">"), sonst matcht ">" zuerst.
        if (s.StartsWith(">=", StringComparison.Ordinal))
            return TryNum(s[2..]) is { } v1 ? (v1, (float?)null, true) : (null, null, false);
        if (s.StartsWith("<=", StringComparison.Ordinal))
            return TryNum(s[2..]) is { } v2 ? ((float?)null, v2, true) : (null, null, false);
        if (s.StartsWith(">", StringComparison.Ordinal))
            return TryNum(s[1..]) is { } v3 ? (v3, (float?)null, true) : (null, null, false);
        if (s.StartsWith("<", StringComparison.Ordinal))
            return TryNum(s[1..]) is { } v4 ? ((float?)null, v4, true) : (null, null, false);

        // "X.." / "X..Y" Range mit Doppel-Punkt. Eindeutig — keine Kollision
        // mit Negativen oder Float-Trennzeichen.
        var dotIdx = s.IndexOf("..", StringComparison.Ordinal);
        if (dotIdx > 0)
            return ParseRangeParts(s[..dotIdx], s[(dotIdx + 2)..]);

        // "X+" — Kurzform fuer ">=X". Praktische MDM-Konvention.
        if (s.EndsWith("+", StringComparison.Ordinal))
            return TryNum(s[..^1]) is { } v5 ? (v5, (float?)null, true) : (null, null, false);

        // "X-" → ">=X" (Halbrange offen oben, MDM-Konvention).
        // "X-Y" → Range. Aber "-X" am Anfang waere Negativ — nicht
        // unterstuetzen, weil Geometrie-Properties (DC, OAL, ...) immer
        // positiv sind.
        var dashIdx = s.IndexOf('-', 1);  // ab Index 1 → "-X" wird kein Range
        if (dashIdx > 0)
        {
            var rightPart = s[(dashIdx + 1)..];
            if (rightPart.Length == 0)
                return TryNum(s[..dashIdx]) is { } v6 ? (v6, (float?)null, true) : (null, null, false);
            return ParseRangeParts(s[..dashIdx], rightPart);
        }

        // Single-Value → exakter Match mit Toleranz.
        if (TryNum(s) is { } v)
            return (v - ExactTolerance, v + ExactTolerance, true);

        return (null, null, false);
    }

    private static (float? Min, float? Max, bool Ok) ParseRangeParts(string a, string b)
    {
        var lo = TryNum(a);
        var hi = TryNum(b);
        if (lo is null || hi is null) return (null, null, false);
        // Wenn der User die Grenzen vertauscht ("25-20"), normalisieren.
        if (lo.Value > hi.Value) (lo, hi) = (hi, lo);
        return (lo, hi, true);
    }

    private static float? TryNum(string s)
    {
        return float.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            ? v : null;
    }
}
