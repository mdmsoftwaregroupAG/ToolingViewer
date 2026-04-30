using CommunityToolkit.Mvvm.ComponentModel;
using MdmTooling.Data.Entities;
using MdmTooling.Data.Repositories;

namespace MdmTooling.Viewer.ViewModels;

/// View-model for a row in the children DataGrid: wraps AssemblyChildRow and
/// adds STEP/Mesh-existence indicators + editable per-component translation.
public partial class ChildRowVm : ObservableObject
{
    public int PosIndex { get; init; }
    public string CompId { get; init; } = "";
    public int? GroupNo { get; init; }
    public int? SubGroup { get; init; }
    public string? Description { get; init; }
    public bool HasStep { get; init; }
    public bool HasMesh { get; init; }
    public bool HasDxf { get; init; }
    public string? StepPath { get; init; }
    public string? MeshPath { get; init; }
    public string? DxfPath { get; init; }
    public ToolComp? ToolComp { get; init; }

    /// 1 = primary (DB-backed) row. ≥2 = synthetic copy injected because the .AsmBuild
    /// file contains more occurrences of this CompId than ToolAsmComps does. The DB
    /// is left untouched; the extra copies live only in the view + stacker input.
    public int Copy { get; init; } = 1;
    public bool FromAsmBuild { get; init; }

    /// Translation (mm) along the tool axis. Computed by the stacker; user-editable.
    /// When changed, AssemblyDetailVm updates the corresponding 3D visual transform.
    [ObservableProperty] private double translateX;
    [ObservableProperty] private double translateY;
    [ObservableProperty] private double translateZ;

    /// Rotation (deg) um die jeweilige MDM-Achse. Bei Wendeplatten mit mehreren
    /// Kopien zeigt die Zelle die Rotation der ersten Kopie (i=0). Edit wirkt
    /// als Delta auf alle Kopien dieser Zeile (analog Translate).
    [ObservableProperty] private double rotXDeg;
    [ObservableProperty] private double rotYDeg;
    [ObservableProperty] private double rotZDeg;

    public string StepIndicator => HasStep ? "OK" : "missing";
    public string MeshIndicator => HasMesh ? "OK" : "missing";
    public string DxfIndicator => HasDxf ? "OK" : "missing";
    public string SourceIndicator => FromAsmBuild ? "AsmBuild" : "DB";
}
