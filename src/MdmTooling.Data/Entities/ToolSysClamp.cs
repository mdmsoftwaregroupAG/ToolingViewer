using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MdmTooling.Data.Entities;

/// MDM-Master-Tabelle der Spann-/Verbindungs-Codes (Schaftsysteme,
/// Wendeplatten-Sitze, Maschinen-Aufnahmen). Wird von <c>ToolComps.ClampMe</c>
/// (Maschinen-/Aufnahme-Seite) und <c>ToolComps.ClampNext</c> (Werkstueck-/
/// Insert-Seite) referenziert. Codes mit '*' im <see cref="ClampId"/>
/// (z.B. "AOFT 15 T3**") sind Wildcard-Patterns fuer Wendeplatten-Inserts.
[Table("ToolSysClamp")]
public class ToolSysClamp
{
    [MaxLength(32)] public string ClampId { get; set; } = "";
    public int?  ClampId2   { get; set; }
    public int?  Manuf_Code { get; set; }
    /// 1 = Maschinenseite (Schaft/Aufnahme), 0 = Werkstueckseite
    /// (Insert/Wendeplatte/...). NULL bei alten Eintraegen.
    public byte? IsMachine  { get; set; }
    public byte? IsVariaLen { get; set; }
    public byte? IsVariaDia { get; set; }
    public byte? IsUnique   { get; set; }
    [MaxLength(60)] public string? Describe { get; set; }
    public float? Val1 { get; set; } public float? Val2 { get; set; }
    public float? Val3 { get; set; } public float? Val4 { get; set; }
    public float? Val5 { get; set; } public float? Val6 { get; set; }
    public float? Val7 { get; set; } public float? Val8 { get; set; }
    public float? Val9 { get; set; } public float? Val10 { get; set; }
    [MaxLength(36)] public string? UserText { get; set; }
    public int? Flag1 { get; set; }
    public int? Flag2 { get; set; }
    public DateTime? DateCreate { get; set; }
    public DateTime? DateModify { get; set; }
}
