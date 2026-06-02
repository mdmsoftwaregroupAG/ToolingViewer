using CommunityToolkit.Mvvm.ComponentModel;
using MdmTooling.Data.Entities;
using MdmTooling.Gtc.Mapping;
using MdmTooling.Viewer.Services;

namespace MdmTooling.Viewer.ViewModels;

/// View-Model fuer eine Zeile in der Komponenten-Bibliothek. Wrappt
/// einen <see cref="ToolComp"/>-Record + die Top-Familie + Sub-Gruppe
/// aus <see cref="ToolTaxonomy"/>. Die DB-ToolGroups.Description-
/// Spalte landet auf <see cref="GroupDescription"/> (zusaetzliche
/// Anzeige-Info).
public partial class ComponentRowVm : ObservableObject
{
    public ToolComp Source { get; }
    public string GroupDescription { get; }
    public ToolFamily Family { get; }
    public string SubGroup { get; }

    /// Property-Mapping fuer diese Group (MGroup:SGroup). Wird vom
    /// <see cref="ComponentLibraryVm"/> beim Laden gesetzt und vom Filter
    /// genutzt um Val1..Val25 → ISO-Property-Codes (DC, APMX, ...) zu
    /// resolven. <c>null</c> wenn die Group nicht in property_mapping.json
    /// gepflegt ist — die Property-Filter greifen dann fuer diese Row nicht.
    public GroupMapping? GroupMapping { get; }

    public ComponentRowVm(ToolComp source, string groupDescription, ToolFamily family, string subGroup,
        GroupMapping? groupMapping = null)
    {
        Source = source;
        GroupDescription = groupDescription ?? "";
        Family = family;
        SubGroup = subGroup ?? "";
        GroupMapping = groupMapping;
    }

    /// Resolved den Wert eines ISO-13399-Codes aus den Vals dieser Row,
    /// unter Beruecksichtigung des Group-Mappings (Standard- + Conditional-
    /// + Scoped-Properties). <c>null</c> wenn der Code in der Group nicht
    /// gepflegt ist oder der Val-Slot leer ist.
    public float? GetPropertyValue(string isoCode) =>
        ComponentPropertyResolver.GetPropertyValue(Source, GroupMapping, isoCode);

    public string ManufactId => Source.Manufact_ID?.Trim() ?? "";
    public string Description => Source.Description?.Trim() ?? "";
    public string Group => $"{Source.GroupId}/{Source.SubGroup}";
    public string Design => Source.Design?.Trim() ?? "";
    public string FamilyDisplay => Family.DisplayName();
    public string SubGroupDisplay => string.IsNullOrEmpty(SubGroup) ? "Sonstige" : SubGroup;

    public bool MatchesFilter(string? text, ToolFamily? familyFilter, string? subFilter)
    {
        if (familyFilter.HasValue && Family != familyFilter.Value) return false;

        // Sub-Filter: <see cref="SubGroup"/> ist nach dem Aggregat-Mapping
        // in <see cref="ToolTaxonomy"/> konsistent — entweder DB-Description
        // oder der Aggregat-Name. Direkter String-Equals ist die saubere
        // Wahrheit, kein Substring-Hack noetig. Legacy-"M:S"-Pattern
        // (z.B. aus alten hardcoded MenuItems) wird via
        // <see cref="MatchesGroupKeys"/> noch unterstuetzt — falls jemand
        // den FilterByGroupCommand mit so einem Param aus einem externen
        // Aufruf befeuert.
        if (!string.IsNullOrEmpty(subFilter)
            && !string.Equals(SubGroup, subFilter, StringComparison.OrdinalIgnoreCase)
            && !MatchesGroupKeys(subFilter))
            return false;

        if (string.IsNullOrWhiteSpace(text)) return true;
        var t = text.Trim();
        return ManufactId.Contains(t, StringComparison.OrdinalIgnoreCase)
            || Description.Contains(t, StringComparison.OrdinalIgnoreCase)
            || Design.Contains(t, StringComparison.OrdinalIgnoreCase)
            || Group.Contains(t, StringComparison.OrdinalIgnoreCase)
            || FamilyDisplay.Contains(t, StringComparison.OrdinalIgnoreCase)
            || GroupDescription.Contains(t, StringComparison.OrdinalIgnoreCase);
    }

    /// Legacy: subFilter im Format "M:S" (oder Komma-Liste, oder "M:*").
    /// Wird nur noch durchlaufen wenn String-Equals auf SubGroup nicht
    /// matcht — fuer den seltenen Fall, dass ein FilterByGroupCommand
    /// mit M:S-Param befeuert wird (alte XAML-Reste, externe Aufrufe).
    /// Liefert <c>false</c> wenn der subFilter weder ein gueltiger
    /// M:S-Pattern ist noch matcht, sodass der String-Equals-Pfad in
    /// <see cref="MatchesFilter"/> die alleinige Wahrheit bleibt.
    private bool MatchesGroupKeys(string keys)
    {
        if (keys.IndexOf(':') < 0) return false;
        foreach (var token in keys.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = token.Split(':', 2);
            if (parts.Length != 2 || !int.TryParse(parts[0], out var m)) continue;
            if (m != Source.GroupId) continue;
            if (parts[1] == "*") return true;
            if (int.TryParse(parts[1], out var s) && s == Source.SubGroup) return true;
        }
        return false;
    }
}
