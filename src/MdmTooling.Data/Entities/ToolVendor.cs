using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MdmTooling.Data.Entities;

/// MDM-Hersteller-Tabelle. ToolComps.Manuf_Code → ToolVendor.VendorID.
/// VendorName ist nchar(36) und kommt mit Trailing-Spaces — IMMER trimmen.
[Table("ToolVendor")]
public class ToolVendor
{
    [Key] public int VendorID { get; set; }
    [MaxLength(36)] public string VendorName { get; set; } = "";
    public int? Tag { get; set; }
    public int? Status { get; set; }
    [MaxLength(24)] public string? AdressId { get; set; }
}
