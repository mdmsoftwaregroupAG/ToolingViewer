using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MdmTooling.Data.Entities;

/// MDM-Werkstueck-/Karte. Verknuepft per <see cref="MainCardNumber"/> mit
/// <see cref="CamOperation"/>.CAM_CARD_ID. Liefert Teilename, Zeichnungs-
/// und Artikelnummer fuer den Verwendungsnachweis im Komponenten-Tab.
[Table("CAM_CARD")]
public class CamCard
{
    [Key] public int MainCardNumber { get; set; }
    [MaxLength(80)] public string? CardName    { get; set; }
    [MaxLength(40)] public string? DrawingNo   { get; set; }
    [MaxLength(8)]  public string? Version     { get; set; }
    [MaxLength(40)] public string? ArticleNo   { get; set; }
    [MaxLength(40)] public string? OrderNo     { get; set; }
    [MaxLength(40)] public string? Project     { get; set; }
    public DateTime? Created { get; set; }
    public DateTime? Changed { get; set; }
}
