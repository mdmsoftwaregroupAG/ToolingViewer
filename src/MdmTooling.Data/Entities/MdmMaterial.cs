using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MdmTooling.Data.Entities;

/// MDM-Werkstoff-Norm-Tabelle. <c>TechnoValues.PartMaterial</c> →
/// <see cref="MatNormID"/>. Anzeige-Format an der UI:
/// <c>EN ?? DIN ?? StNr</c> ⇒ <c>StNr</c> (z.B. "X5CrNi18-9 ⇒ 1.4301").
///
/// Nicht zu verwechseln mit <see cref="ToolMaterial"/> — das ist der
/// Werkzeug-Schneidstoff (HSS, VHM, ...), nicht der zu zerspanende Werkstoff.
[Table("MDM_MATERIALS")]
public class MdmMaterial
{
    [Key] public int MatNormID { get; set; }

    [MaxLength(50)] public string? BelongsToQuality { get; set; }
    /// SQL-Typ <c>float</c> = C# <c>double</c> (FLOAT(53), 8 Byte). NICHT als
    /// <c>float?</c> mappen — sonst Cast-Exception beim Laden.
    public double? NormsPosition { get; set; }
    public double? MaterialClass { get; set; }

    public short? HBMin { get; set; }
    public short? HBMax { get; set; }
    public short? HVMin { get; set; }
    public short? HVMax { get; set; }
    public short? HRCMin { get; set; }
    public short? HRCMax { get; set; }
    public short? RmMin { get; set; }
    public short? RmMax { get; set; }

    /// Basis-Schnittwerte aus Werkstoff-Datenbank (SQL float = double).
    public double? bvc { get; set; }
    public double? bfz { get; set; }
    public double? bap { get; set; }
    public double? bae { get; set; }

    [MaxLength(50)] public string? StNr { get; set; }
    [MaxLength(50)] public string? EN { get; set; }
    [MaxLength(50)] public string? DIN { get; set; }
    [MaxLength(50)] public string? AFNOR { get; set; }
    [MaxLength(50)] public string? BS { get; set; }
    [MaxLength(50)] public string? UNI { get; set; }
    [MaxLength(50)] public string? CSN { get; set; }
    [MaxLength(50)] public string? JIS { get; set; }
    [MaxLength(50)] public string? SS { get; set; }
    [MaxLength(50)] public string? GOST { get; set; }
    [MaxLength(50)] public string? UNS { get; set; }
    [MaxLength(50)] public string? USA { get; set; }

    [MaxLength(50)] public string? Trademark1 { get; set; }
    [MaxLength(50)] public string? Trademark2 { get; set; }
    [MaxLength(50)] public string? Trademark3 { get; set; }
    [MaxLength(50)] public string? Trademark4 { get; set; }

    public int? Hardness { get; set; }
    [MaxLength(80)] public string? WalterId { get; set; }
    [MaxLength(40)] public string? UserExt { get; set; }

    /// Erstes nicht-leeres Feld aus EN/DIN/StNr — fuer UI-Anzeige.
    [NotMapped]
    public string DisplayName
    {
        get
        {
            string? Pick(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
            var primary = Pick(EN) ?? Pick(DIN) ?? Pick(StNr) ?? $"#{MatNormID}";
            var stnr = Pick(StNr);
            return stnr != null && !primary.Equals(stnr, StringComparison.OrdinalIgnoreCase)
                ? $"{primary} ⇒ {stnr}"
                : primary;
        }
    }
}
