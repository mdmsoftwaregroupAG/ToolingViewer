using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MdmTooling.Data.Entities;

/// MDM-Schnittwerte je BAUGRUPPE (Assembly). Beziehung zur
/// <see cref="ToolAssembly"/> ueber <c>ToolAsm_ID = ToolAssembly.Manufact_ID</c>
/// (bereits getrimmt, nvarchar(40)). N Zeilen pro Baugruppe — eine pro
/// Werkstoff (<see cref="PartMaterial"/>) × Variante (<see cref="Priority"/>).
///
/// Anders als <see cref="ToolTechnoValue"/> (Komponenten) gibt es KEINE
/// benannten Schnittwert-Spalten — alles steckt in Val1..Val15. Die Belegung
/// wurde datengetrieben aus MDM_DB_DEMO hergeleitet und ueber alle 66 Zeilen
/// per n = Vc·1000/(π·D) und vf = n·fn verifiziert:
///   Val1 = Vc   (m/min)   - Schnittgeschwindigkeit
///   Val2 = fn   (mm/U)    - Vorschub pro Umdrehung
///   Val3 = Vf   (mm/min)  - Vorschubgeschwindigkeit
///   Val4 = F↑   (mm/min)  - Rueckzugsvorschub
///   Val5 = F↓   (mm/min)  - Eintauchvorschub
///   Val6 = n    (1/min)   - Drehzahl
///   Val7 = ae   (mm)      - radiale Schnitttiefe (bei Bohrer = Ø)
///   Val8 = ap   (mm)      - axiale Schnitttiefe (Bohrtiefe)
///   Val9..Val15           - ungenutzt
///
/// DB-PK = (Manuf_Code, MachineGroup, ToolAsm_ID, PartMaterial, Priority) —
/// enthaelt NICHT die Val-Spalten, daher ist Speichern unkritisch. Wir nutzen
/// dennoch DELETE-all + INSERT-all (siehe AssemblyTechnoRepository.SaveAsync)
/// fuer eine einfache, konsistente Variantenpflege.
[Table("ToolCutValues")]
public class ToolCutValue
{
    public int Manuf_Code { get; set; }
    public int MachineGroup { get; set; }
    [MaxLength(40)] public string ToolAsm_ID { get; set; } = "";

    /// FK auf <c>MDM_MATERIALS.MatNormID</c> — bearbeiteter Werkstoff.
    public int PartMaterial { get; set; }

    /// Eindeutige Varianten-Ordnungszahl innerhalb (Baugruppe × Werkstoff);
    /// Teil des PK. Im UI nur zur Sortierung verwendet.
    public int Priority { get; set; }

    public float? Val1 { get; set; } public float? Val2 { get; set; } public float? Val3 { get; set; }
    public float? Val4 { get; set; } public float? Val5 { get; set; } public float? Val6 { get; set; }
    public float? Val7 { get; set; } public float? Val8 { get; set; } public float? Val9 { get; set; }
    public float? Val10 { get; set; } public float? Val11 { get; set; } public float? Val12 { get; set; }
    public float? Val13 { get; set; } public float? Val14 { get; set; } public float? Val15 { get; set; }

    public int? Status { get; set; }
    [MaxLength(32)] public string? User1 { get; set; }
    [MaxLength(32)] public string? User2 { get; set; }
    public string? Remark { get; set; }

    [Timestamp] public byte[]? TimeStamps { get; set; }
}
