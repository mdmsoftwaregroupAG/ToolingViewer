using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MdmTooling.Data.Entities;

/// MDM-Kuehlmittel-Lookup. <c>ToolComps.Coolant</c> → <see cref="CoolId"/>.
/// Beispiele: 1=Kein, 2=Normal, 3=Adapter, 4=Innenkuehlung IKZ, ...
[Table("ToolCoolant")]
public class ToolCoolant
{
    [Key] public int CoolId { get; set; }
    [MaxLength(24)] public string  CoolText      { get; set; } = "";
    [MaxLength(16)] public string? CoolCamCode   { get; set; }
    public double?  CoolPressure { get; set; }
    public string?  Remarks      { get; set; }
}
