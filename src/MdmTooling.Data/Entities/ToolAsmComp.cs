using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MdmTooling.Data.Entities;

[Table("ToolAsmComps")]
public class ToolAsmComp
{
    public int AsmNoId { get; set; }
    public int PosIndex { get; set; }
    [MaxLength(32)] public string CompId { get; set; } = "";

    public int? GroupNo { get; set; }
    public int? SubGroup { get; set; }
    public int? Count { get; set; }
    public DateTime? Created { get; set; }
    public DateTime? Modified { get; set; }
    [MaxLength(8)] public string? Visum { get; set; }
    public int? Flags { get; set; }
    public int? Status { get; set; }
}
