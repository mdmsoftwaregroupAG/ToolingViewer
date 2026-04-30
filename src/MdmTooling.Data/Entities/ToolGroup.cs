using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MdmTooling.Data.Entities;

[Table("ToolGroups")]
public class ToolGroup
{
    public int? MGroup { get; set; }
    public int? SGroup { get; set; }
    public int? Lang { get; set; }
    [MaxLength(36)] public string? Description { get; set; }
    public string? Remark { get; set; }
    [MaxLength(50)] public string? FileName { get; set; }
    public int? Status { get; set; }
    [MaxLength(50)] public string? DisplayName { get; set; }
    [MaxLength(80)] public string? DialogImage { get; set; }
    [MaxLength(24)] public string? DIN4000 { get; set; }
}
