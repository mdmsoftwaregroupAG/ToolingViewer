using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MdmTooling.Data.Entities;

/// Achtung: SQL-Spaltennamen entsprechen NICHT den Form-Feldern im Tooling-Editor.
/// Verifiziertes Mapping (Form-Feld → DB-Spalte) anhand AXD4000-063A05RA mit allen
/// Werten gefüllt:
///   Pos. X                → PositionX
///   Pos. Y                → PositionY
///   Pos. Z                → PositionZ
///   Start Angle           → StartAngleZ
///   Rotationswinkel (Z)   → RotAngleZ        (Step-Winkel pro Kopie um Werkzeugachse)
///   Winkel (Plane)        → RotAngleXY
///   Kippwinkel (X)        → TiltAngle        ← Spaltenname ist generisch
///   Kippwinkel (Y)        → CopyZAngle       ← KOMPLETT misleading!
/// CopyZDistance / CopyZCount / RotCountZ werden vom Form nicht benutzt.
[Table("ToolMountInsert")]
public class ToolMountInsert
{
    [MaxLength(32)] public string Manufact_ID { get; set; } = "";
    public int InsertNo { get; set; }
    [MaxLength(50)] public string? MatchInsert { get; set; }
    [MaxLength(80)] public string? Describe { get; set; }
    public int? AssemblyCode { get; set; }
    public int? Status { get; set; }
    public int? Amount { get; set; }
    /// Form-Feld "Kippwinkel (X)" — Kippung um die DB-X-Achse (= MDM-Y nach
    /// Position-Mapping DB.X→MDM.Y).
    public double? TiltAngle { get; set; }
    public double? PositionX { get; set; }
    public double? PositionY { get; set; }
    public double? PositionZ { get; set; }
    /// Form-Feld "Winkel (Plane)" — statische Drehung in der XY-Ebene.
    public double? RotAngleXY { get; set; }
    /// Form-Feld "Rotationswinkel (Z)" — Step-Winkel BETWEEN copies um die Werkzeugachse.
    public double? RotAngleZ { get; set; }
    public int? RotCountZ { get; set; }
    public double? CopyZDistance { get; set; }
    /// Form-Feld "Kippwinkel (Y)" — Kippung um die DB-Y-Achse (= MDM-Z nach
    /// Position-Mapping DB.Y→MDM.Z). Der SQL-Spaltenname „CopyZAngle" ist
    /// historisch und hat NICHTS mit dem tatsächlichen Inhalt zu tun.
    public double? CopyZAngle { get; set; }
    public int? CopyZCount { get; set; }
    public double? StartAngleZ { get; set; }
}
