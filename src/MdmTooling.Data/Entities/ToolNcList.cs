using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MdmTooling.Data.Entities;

/// CAM-Werkzeugliste pro MDM-Operation. Pro `MDM_OP_NO` (Operation) sind mehrere
/// Tool-Assemblies hinterlegt — Reihenfolge im NC-Programm via `T_NO` (CAM-Position).
[Table("Tool_NcLists")]
public class ToolNcList
{
    public int Manuf_Code { get; set; }
    public int MachineGroup { get; set; }
    public int MDM_OP_NO { get; set; }
    [MaxLength(80)] public string ToolAsm_ID { get; set; } = "";
    public int IndexNo { get; set; }
    [MaxLength(80)] public string? Description { get; set; }
    public int? OrderNo { get; set; }
    public int? Slot_No { get; set; }
    public int? T_NO { get; set; }
    [MaxLength(50)] public string? MachId { get; set; }
}
