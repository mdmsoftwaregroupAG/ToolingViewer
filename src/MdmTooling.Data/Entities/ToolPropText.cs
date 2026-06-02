using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MdmTooling.Data.Entities;

/// MDM-Lookup-Tabelle für mehrsprachige Property-Texte und (per Flags-Spalte
/// codiert) klassifikatorische Werkzeug-Detail-Typen. Genutzt vom Original
/// Delphi-MDM-Programm als generischer Lookup nach LangId+TextId.
///
/// Für die Komponenten-Bibliothek interessant sind die Detail-Typen: Zeilen
/// mit gepflegtem <see cref="Flags"/>-Wert (≥100, ≤199 in der Demo-DB)
/// definieren Werkzeug-Untertypen, wobei <c>Flags = ToolGroups.MGroup</c>
/// die Verknüpfung zu den eigentlichen Komponenten herstellt. Beispiel
/// (LangId=1031 = DE):
///
///   TextId=551, Text1="Schlichtfräser",   Flags=100  (= MGroup 100)
///   TextId=552, Text1="Hartmetallfräser", Flags=101  (= MGroup 101)
///   ...
///
/// Damit lässt sich aus einer Aggregat-Sub-Gruppe (z.B. "Schaftfräser",
/// MGroups 100-105) eine Detail-Combo zusammenbauen.
[Table("ToolPropText")]
public class ToolPropText
{
    public int? LangId  { get; set; }
    public int? TextId  { get; set; }
    [MaxLength(36)] public string? Text1     { get; set; }
    [MaxLength(16)] public string? TextShort { get; set; }
    [MaxLength(8)]  public string? Prefix    { get; set; }
    [MaxLength(8)]  public string? Postfix   { get; set; }
    public int? Status  { get; set; }
    public int? Flags   { get; set; }
    public string? Remarks { get; set; }
    [MaxLength(36)] public string? ISO_DIN       { get; set; }
    [MaxLength(16)] public string? ISO_DIN_SHORT { get; set; }
}
