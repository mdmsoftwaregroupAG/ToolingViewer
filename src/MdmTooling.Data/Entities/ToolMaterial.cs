using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MdmTooling.Data.Entities;

/// MDM-Werkstoff-/Schneidstoff-Tabelle. <c>ToolComps.CutMaterial</c> →
/// <see cref="IdentNo"/>. Beispiele: 0=INSERT, 1=ALU, 2=BB7210, ...
[Table("ToolMaterial")]
public class ToolMaterial
{
    [Key] public int IdentNo { get; set; }
    [MaxLength(24)] public string Material      { get; set; } = "";
    [MaxLength(36)] public string? Manufacturer { get; set; }
    public string? Application { get; set; }
}
