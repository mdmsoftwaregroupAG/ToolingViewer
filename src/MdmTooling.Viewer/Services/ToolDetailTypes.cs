using MdmTooling.Data.Entities;

namespace MdmTooling.Viewer.Services;

/// Detail-Typ-Klassifikation aus der DB-Tabelle <c>ToolPropText</c>. Zeilen
/// mit gepflegtem <c>Flags</c>-Wert definieren einen Werkzeug-Untertyp,
/// wobei <c>Flags = ToolGroups.MGroup</c>.
///
/// Beispiel (LangId=1031 = DE):
///   Flags=100 → "Schlichtfräser"     (= MGroup 100)
///   Flags=101 → "Hartmetallfräser"   (= MGroup 101)
///   Flags=102 → "Schruppfräser"
///   Flags=103 → "Spezialfräser"
///   Flags=104 → "Einzahnfräser"
///   Flags=105 → "Linksfräser"
///
/// Damit kann die Filter-Sektion der Komponenten-Bibliothek im "Schaftfräser"-
/// Aggregat (das mehrere MGroups zusammenfasst) eine Detail-Combo
/// anbieten — Schlichtfräser/Hartmetallfräser/.... Andere Sub-Aggregate
/// haben aktuell keine Detail-Typen gepflegt; <see cref="HasDetailTypes"/>
/// liefert dann <c>false</c>, die Combo wird ausgeblendet.
public static class ToolDetailTypes
{
    /// Default-Sprache: 1031 = DE-DE. MDM-Konvention. Wenn die DB nicht-DE
    /// ist, hier aendern oder dynamisch aus den Daten ableiten — fuer den
    /// MDM-Demo-Kontext reicht der Default.
    public const int DefaultLangId = 1031;

    /// MGroup → Detail-Name. Aufgebaut via <see cref="Build"/>.
    private static readonly Dictionary<int, string> _byMGroup = new();

    public static void Build(IEnumerable<ToolPropText> rows, int langId = DefaultLangId)
    {
        _byMGroup.Clear();
        foreach (var r in rows)
        {
            if (r.LangId != langId) continue;
            if (!r.Flags.HasValue || r.Flags.Value <= 0) continue;
            var name = r.Text1?.Trim();
            if (string.IsNullOrEmpty(name)) continue;
            _byMGroup[r.Flags.Value] = name;
        }
    }

    /// Detail-Name fuer eine MGroup, oder <c>null</c> wenn nicht gepflegt.
    public static string? GetName(int mGroup) =>
        _byMGroup.TryGetValue(mGroup, out var n) ? n : null;

    /// Liefert alle Detail-Typen fuer einen Satz von MGroups, gefiltert
    /// auf jene, die wirklich in <see cref="ToolPropText"/> gepflegt sind.
    /// Reihenfolge: nach MGroup aufsteigend (das spiegelt die Original-
    /// MDM-Sortierung im Delphi-UI wider).
    public static IReadOnlyList<DetailType> ForMGroups(IEnumerable<int> mGroups)
    {
        var result = new List<DetailType>();
        foreach (var mg in mGroups.Distinct().OrderBy(x => x))
            if (_byMGroup.TryGetValue(mg, out var name))
                result.Add(new DetailType(mg, name));
        return result;
    }
}

/// Tupel-VM für die Detail-Typ-Combo in der Filter-Sektion.
public sealed record DetailType(int MGroup, string DisplayName);
