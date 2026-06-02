using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MdmTooling.Data.Entities;

/// MDM-Audit-/Event-Log. Pro Aenderung an einer Komponente
/// (Anlage/Aenderung/Loeschung/Bestand/...) wird ein Eintrag geschrieben.
/// EventType ist ein int-Code; Mapping auf Klartext im
/// <see cref="MdmTooling.Data.Repositories.ComponentDetailRepository"/>.
[Table("ToolEventLog")]
public class ToolEventLog
{
    [MaxLength(32)] public string? Manufact_ID { get; set; }
    public int  EventId  { get; set; }
    public int? EventType { get; set; }
    [MaxLength(32)] public string? UserName { get; set; }
    public int?    ValInt1 { get; set; }
    public int?    ValInt2 { get; set; }
    public double? Value1  { get; set; }
    public double? Value2  { get; set; }
    public DateTime? TimeAndDate { get; set; }
    [MaxLength(80)]
    public string? InfoText { get; set; }
    public string? Remark   { get; set; }
}
