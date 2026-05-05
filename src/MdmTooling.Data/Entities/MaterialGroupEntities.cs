using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MdmTooling.Data.Entities;

/// MDM-Werkstoff-Hierarchie Top-Level. Beispiel: GroupDescriptor "1" = Stahl,
/// "5" = Aluminium. Kein FK zu MaterialGroup2 — die Hierarchie ist im
/// Descriptor-Code selbst kodiert (Punkt-getrennt).
[Table("MaterialGroup1")]
public class MaterialGroup1
{
    [Key]
    [MaxLength(50)] public string GroupDescriptor { get; set; } = "";

    [MaxLength(100)] public string? GroupDE { get; set; }
    [MaxLength(100)] public string? GroupEN { get; set; }
}

/// 2. Hierarchie-Ebene. SubGroupDescriptor-Format: "&lt;group1&gt;.&lt;idx&gt;"
/// (z.B. "1.2" = Stahl/Baustahl).
[Table("MaterialGroup2")]
public class MaterialGroup2
{
    [Key]
    [MaxLength(50)] public string SubGroupDescriptor { get; set; } = "";

    [MaxLength(50)] public string? SubGroupDE { get; set; }
    [MaxLength(50)] public string? SubGroupEN { get; set; }
}

/// 3. Hierarchie-Ebene (Quality). QualityDescriptor-Format: "&lt;group1&gt;.&lt;group2&gt;.&lt;idx&gt;"
/// (z.B. "1.2.1" = Stahl/Baustahl/unlegiert &lt; 500 N/mm²).
/// <see cref="MdmMaterial.BelongsToQuality"/> referenziert diesen Descriptor.
[Table("MaterialGroup3")]
public class MaterialGroup3
{
    [Key]
    [MaxLength(50)] public string QualityDescriptor { get; set; } = "";

    [MaxLength(50)] public string? QualityDE { get; set; }
    [MaxLength(50)] public string? QualityEN { get; set; }
}
