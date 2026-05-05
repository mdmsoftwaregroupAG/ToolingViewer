using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MdmTooling.Data.Entities;

/// MDM-Schnittwerte je Komponente. Beziehung zu <see cref="ToolComp"/> ueber
/// <c>Tool_ID = ToolComps.Manufact_ID.TrimEnd()</c> (Manufact_ID ist nchar(32)
/// rechts mit Leerzeichen aufgefuellt; Tool_ID ist nvarchar(40) bereits
/// getrimmt). N Zeilen pro Komponente — eine pro Werkstoff × Variante.
///
/// Schluessel-Eigenheit: der DB-PK ist composite ueber 10 Spalten inkl. der
/// Schnittwerte selbst (RadialDepth, AxialDepth, SpeedVc, SpeedRpm, FeedFz).
/// Fuer EF wird stattdessen die Identity-Spalte <see cref="Auto_ID"/> als
/// Single-Key konfiguriert — ist bereits eindeutig und stabil ueber Updates
/// hinweg, solange wir nicht selber INSERT/DELETE-Round-Trip beim Aendern
/// PK-relevanter Felder machen (siehe ComponentTechnoRepository.SaveAsync).
///
/// Val-Slots fuer Bohrer (ToolType=10) — empirisch belegt aus Komponente
/// 122630 8,6 (Hallo Velo / Hallo 2):
///   Val1 = Vf      (mm/min)  - Vorschubgeschwindigkeit
///   Val3 = P       (kW)      - Leistung
///   Val4 = z                  - Schneidenanzahl
///   Val5 = fz      (mm)      - Spandicke
///   Val6 = F↓      (mm/min)  - Eintauchvorschub
///   Val7 = F↑      (mm/min)  - Rueckzugsvorschub
///   Val2,8-10                 - reserviert
[Table("TechnoValues")]
public class ToolTechnoValue
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Auto_ID { get; set; }

    public int Manuf_Code { get; set; }
    [MaxLength(40)] public string Tool_ID { get; set; } = "";
    public int ToolType { get; set; }
    public int MachineGroup { get; set; }

    /// FK auf <c>MDM_MATERIALS.MatNormID</c> — gefraester/gebohrter Werkstoff.
    public int PartMaterial { get; set; }

    /// ae — radiale Schnitttiefe.
    public float RadialDepth { get; set; }
    /// ap — axiale Schnitttiefe.
    public float AxialDepth { get; set; }
    /// Vc — Schnittgeschwindigkeit (m/min).
    public float SpeedVc { get; set; }
    /// n — Drehzahl (1/min).
    public float SpeedRpm { get; set; }
    /// fn — Vorschub pro Umdrehung (mm/U). Spaltenname "FeedFz" ist legacy
    /// und irrefuehrend; bei Bohrer-Datensaetzen liegt hier fn, nicht fz.
    public float FeedFz { get; set; }

    public float? Val1 { get; set; }
    public float? Val2 { get; set; }
    public float? Val3 { get; set; }
    public float? Val4 { get; set; }
    public float? Val5 { get; set; }
    public float? Val6 { get; set; }
    public float? Val7 { get; set; }
    public float? Val8 { get; set; }
    public float? Val9 { get; set; }
    public float? Val10 { get; set; }

    [Timestamp] public byte[]? TimeStamps { get; set; }

    [MaxLength(80)] public string? Describe { get; set; }
    public int? Status { get; set; }
    [MaxLength(32)] public string? User1 { get; set; }
    [MaxLength(32)] public string? User2 { get; set; }
    public string? WebService { get; set; }
}
