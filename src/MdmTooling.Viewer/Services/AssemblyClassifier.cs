using MdmTooling.Data.Entities;
using MdmTooling.Data.Repositories;
using MdmTooling.Gtc.Mapping;

namespace MdmTooling.Viewer.Services;

/// Klassifiziert eine komplette Baugruppe (<see cref="ToolAssembly"/>) in
/// eine <see cref="ToolFamily"/> + Sub-Gruppe — und zwar nach ihrer
/// SCHNEIDKOMPONENTE (dem eigentlichen Werkzeug-Kind), nicht nach Halter
/// oder Zubehoer.
///
/// Die Schneidkomponenten-Auswahl spiegelt die bereits vorhandene Domaenen-
/// logik wider:
///   - Primaer (analog <c>AssemblyStacker</c>): das Kind, dessen GroupId mit
///     der GroupId der Baugruppe uebereinstimmt (= das Werkzeug, nach dem die
///     Baugruppe benannt ist), Wendeplatten (Group 1000) ausgeschlossen.
///   - Fallback (analog <c>CatalogBuilder</c>): erstes Kind, das im Mapping
///     als <c>tool_item</c> gefuehrt ist (kein ITINSRT-Insert, kein Group 1000).
///   - Letzter Ausweg: die (GroupId, SubGroup) der Baugruppe selbst.
///
/// Die finale Einordnung uebernimmt <see cref="ToolTaxonomy.Classify"/> —
/// identisch zur Komponenten-Bibliothek.
public static class AssemblyClassifier
{
    public static (ToolFamily Family, string Sub) ClassifyAssembly(
        int asmGroupId, int asmSubGroup,
        IReadOnlyList<AsmChildGroup> children,
        PropertyMappingFile mapping)
    {
        // 1. Primaer: Schneidkind = Kind mit GroupId == Assembly.GroupId.
        (int GroupId, int SubGroup)? cutter = children
            .Where(c => c.ChildGroupId == asmGroupId && c.ChildGroupId != 1000)
            .OrderBy(c => c.PosIndex)
            .Select(c => ((int GroupId, int SubGroup)?)(c.ChildGroupId, c.ChildSubGroup))
            .FirstOrDefault();

        // 2. Fallback: erstes als tool_item gemapptes Schneidwerkzeug.
        cutter ??= children
            .OrderBy(c => c.PosIndex)
            .Select(c => new { c, gm = mapping.Find(c.ChildGroupId, c.ChildSubGroup) })
            .Where(x => x.c.ChildGroupId != 1000
                && x.gm is not null
                && string.Equals(x.gm!.ToolType, "tool_item", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(x.gm.GtcGenericClassId, "ITINSRT", StringComparison.OrdinalIgnoreCase))
            .Select(x => ((int GroupId, int SubGroup)?)(x.c.ChildGroupId, x.c.ChildSubGroup))
            .FirstOrDefault();

        // 3. Letzter Ausweg: Baugruppe selbst.
        var key = cutter ?? (asmGroupId, asmSubGroup);

        var gm = mapping.Find(key.GroupId, key.SubGroup);
        var stub = new ToolComp { GroupId = key.GroupId, SubGroup = key.SubGroup };
        return ToolTaxonomy.Classify(gm, stub);
    }
}
