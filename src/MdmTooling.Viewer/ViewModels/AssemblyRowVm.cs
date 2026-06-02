using CommunityToolkit.Mvvm.ComponentModel;
using MdmTooling.Data.Entities;
using MdmTooling.Viewer.Services;

namespace MdmTooling.Viewer.ViewModels;

/// Row in the assemblies DataGrid — adds search filtering helpers and
/// aggregated STEP-coverage that is computed lazily on demand.
public partial class AssemblyRowVm : ObservableObject
{
    public ToolAssembly Source { get; }

    [ObservableProperty] private int childrenCount;
    [ObservableProperty] private int childrenWithStep;
    [ObservableProperty] private int childrenWithDxf;
    [ObservableProperty] private bool coverageEvaluated;

    /// Drei-Zustand: null = noch nicht evaluiert, true = alle Children im Mapping
    /// gefunden (gruen), false = mindestens ein Child hat keinen Mapping-Eintrag
    /// in property_mapping.json (rot). Wird im selben Coverage-Lauf gesetzt wie
    /// STEP/DXF.
    [ObservableProperty] private bool? mappingComplete;

    /// CAM-Liste-Felder (nur belegt wenn die Zeile aus Tool_NcLists stammt).
    [ObservableProperty] private int? camTNo;
    [ObservableProperty] private int? camIndexNo;
    [ObservableProperty] private int? camOrderNo;
    [ObservableProperty] private string? camDescription;

    public AssemblyRowVm(ToolAssembly src) { Source = src; }

    /// Familien-Klassifikation der Baugruppe nach ihrer Schneidkomponente —
    /// vom <see cref="AssemblyListVm"/> nach dem Laden gesetzt (via
    /// <see cref="MdmTooling.Viewer.Services.AssemblyClassifier"/>). Treibt
    /// den Ribbon-Familienfilter im Bibliothek-Tab.
    public ToolFamily? Family { get; set; }
    public string SubGroup { get; set; } = "";
    public string FamilyDisplay => Family?.DisplayName() ?? "—";

    public string ManufactId => Source.Manufact_ID.Trim();
    public string Description => Source.Description?.Trim() ?? "";
    public string Group => $"{Source.GroupId}/{Source.SubGroup}";
    public string Design => Source.Design?.Trim() ?? "";
    public float? Weight => Source.Weight;

    public string CoverageText
        => CoverageEvaluated ? $"{ChildrenWithStep}/{ChildrenCount}" : "...";

    public string DxfCoverageText
        => CoverageEvaluated ? $"{ChildrenWithDxf}/{ChildrenCount}" : "...";

    /// Punkt-Char fuer die Map-Spalte. „…" solange noch nicht ausgewertet,
    /// sonst „●" (Farbe wird per DataTrigger im XAML gesteuert).
    public string MappingDot
        => MappingComplete is null ? "..." : "●";

    /// Tooltip-Text fuer die Map-Spalte — laesst sich in der Liste hovern.
    public string MappingTooltip => MappingComplete switch
    {
        true  => "Alle Komponenten im property_mapping.json eingetragen.",
        false => "Mindestens eine Komponente fehlt im property_mapping.json.",
        _     => "Mapping-Status noch nicht ausgewertet — Coverage-Lauf starten."
    };

    /// Familien-/Untergruppen-Filter (Ribbon Bibliothek-Tab) plus Textsuche.
    /// Spiegelt <see cref="ComponentRowVm.MatchesFilter(string?, ToolFamily?, string?)"/>.
    public bool MatchesFilter(string? text, ToolFamily? familyFilter, string? subFilter)
    {
        if (familyFilter.HasValue && Family != familyFilter.Value) return false;
        if (!string.IsNullOrEmpty(subFilter)
            && !string.Equals(SubGroup, subFilter, StringComparison.OrdinalIgnoreCase))
            return false;
        return MatchesFilter(text);
    }

    public bool MatchesFilter(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return true;
        var t = text.Trim();
        return ManufactId.Contains(t, StringComparison.OrdinalIgnoreCase)
            || Description.Contains(t, StringComparison.OrdinalIgnoreCase)
            || Design.Contains(t, StringComparison.OrdinalIgnoreCase)
            || Group.Contains(t, StringComparison.OrdinalIgnoreCase);
    }

    partial void OnChildrenWithStepChanged(int value) => OnPropertyChanged(nameof(CoverageText));
    partial void OnChildrenWithDxfChanged(int value)  => OnPropertyChanged(nameof(DxfCoverageText));
    partial void OnChildrenCountChanged(int value)
    {
        OnPropertyChanged(nameof(CoverageText));
        OnPropertyChanged(nameof(DxfCoverageText));
    }
    partial void OnCoverageEvaluatedChanged(bool v)
    {
        OnPropertyChanged(nameof(CoverageText));
        OnPropertyChanged(nameof(DxfCoverageText));
    }

    partial void OnMappingCompleteChanged(bool? value)
    {
        OnPropertyChanged(nameof(MappingDot));
        OnPropertyChanged(nameof(MappingTooltip));
    }
}
