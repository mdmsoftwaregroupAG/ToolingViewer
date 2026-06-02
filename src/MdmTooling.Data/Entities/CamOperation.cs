using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MdmTooling.Data.Entities;

/// MDM-Operation (Aufspannung / Bearbeitungsschritt) auf einer Werkstueck-
/// Karte. Verknuepft per <see cref="CAM_OP_ID"/> mit
/// <see cref="ToolNcList"/>.MDM_OP_NO. Liefert OpDescription
/// ("1ste Aufspannung", ...) + Maschinen-Name fuer den Verwendungsnachweis.
[Table("CAM_OPERATION")]
public class CamOperation
{
    [Key] public int CAM_OP_ID { get; set; }
    public int  CAM_CARD_ID { get; set; }
    public int? OpNo        { get; set; }
    [MaxLength(60)] public string? OpDescription { get; set; }
    [MaxLength(40)] public string? Machine       { get; set; }
    [MaxLength(40)] public string? Programmer    { get; set; }
    [MaxLength(40)] public string? Operator      { get; set; }
    public int? NcPrgNumber { get; set; }
    public DateTime? Created { get; set; }
    public DateTime? Changed { get; set; }
}
