using MdmTooling.Data.Entities;
using MdmTooling.Gtc.Mapping;

namespace MdmTooling.Viewer.Services;

/// Top-Level-Werkzeugfamilie — entspricht den 9 Ribbon-Filter-Buttons
/// in der Komponenten-Bibliothek.
public enum ToolFamily
{
    Bohrgruppe,
    Fraesgruppe,
    Spezialgruppe,
    Drehgruppe,
    Wendeplatten,
    Werkzeughalter,
    Verlaengerungen,
    Zubehoerteile,
    MiscTools,
}

public static class ToolFamilyExtensions
{
    public static string DisplayName(this ToolFamily g) => g switch
    {
        ToolFamily.Bohrgruppe       => "Bohrgruppe",
        ToolFamily.Fraesgruppe      => "Fräsgruppe",
        ToolFamily.Spezialgruppe    => "Spezialgruppe",
        ToolFamily.Drehgruppe       => "Drehgruppe",
        ToolFamily.Wendeplatten     => "Wendeplatten",
        ToolFamily.Werkzeughalter   => "Werkzeughalter",
        ToolFamily.Verlaengerungen  => "Verlängerungen",
        ToolFamily.Zubehoerteile    => "Zubehörteile",
        ToolFamily.MiscTools        => "Misc. Tools",
        _                           => "Misc. Tools",
    };
}

/// Klassifikation aus der DB-Tabelle <c>ToolGroups</c>. Header-Zeilen mit
/// <c>Description.StartsWith("Gruppe:")</c> definieren Top-Familien;
/// alle Detail-Zeilen mit groesserem (MGroup, SGroup) — bis zur naechsten
/// Header-Zeile — gehoeren zu dieser Familie. Pro Detail-Zeile wird
/// (MGroup, SGroup) → (ToolFamily, Description) gespeichert.
///
/// Mapping Header-Name → ToolFamily-Enum: per Synonym-Substring-Match
/// auf den Header-Text (z.B. "Aufnahmen" → Werkzeughalter, "Bohrer" →
/// Bohrgruppe). Wenn ein Header keinem Pattern entspricht, faellt sein
/// Bereich auf <see cref="ToolFamily.MiscTools"/>.
public static class ToolTaxonomy
{
    /// Mapping: (MGroup, SGroup) → (Family, Sub-Aggregat-Name). Wird per
    /// <see cref="Build"/> aus den DB-ToolGroups-Zeilen aufgebaut, wobei
    /// Aggregate (siehe <see cref="_aggregates"/>) den DB-Description-
    /// Wert ueberschreiben.
    private static readonly Dictionary<(int MGroup, int SGroup), (ToolFamily Family, string Sub)> _byKey = new();

    /// Pro Familie eine sortierte Distinct-Liste der Sub-Aggregat-Namen —
    /// fuer die Ribbon-DropDown-MenuItems.
    private static readonly Dictionary<ToolFamily, List<string>> _subsByFamily = new();

    /// Pro Sub-Aggregat-Name die Liste der enthaltenen MGroups — fuer
    /// die Detail-Typ-Combo (siehe <see cref="ToolDetailTypes"/>).
    private static readonly Dictionary<string, List<int>> _mGroupsByAggregate
        = new(StringComparer.OrdinalIgnoreCase);

    /// Sub-Aggregat-Definitionen. Mehrere DB-MGroups werden im UI
    /// unter EINEM Sub-Item zusammengefasst, weil das Original Delphi-
    /// MDM-Programm sie als Detail-Varianten desselben Werkzeugtyps
    /// behandelt (Schlichtfraeser/Hartmetallfraeser/.. sind alle
    /// "Schaftfraeser").
    /// Format: { "Aggregat-Name" → [MGroup1, MGroup2, ...] }.
    /// Die Detail-Typ-Combo in der Filter-Sektion zeigt dann die per
    /// <see cref="ToolPropText"/>.Flags zur jeweiligen MGroup gepflegten
    /// Anzeigenamen ("Schlichtfraeser", "Hartmetallfraeser", ...).
    private static readonly Dictionary<string, int[]> _aggregates =
        new(StringComparer.OrdinalIgnoreCase)
    {
        // ---- Bohrgruppe ----
        // Gewindebohrer-Aggregat — alle Norm-Varianten
        // (40=metrisch, 41=metrisch Fein, 42=UNF, 43=Trapez, 44=INCH,
        //  45=UNC, 46=UNF, 47=UNEF, 48=NPT, 49=Helicoil).
        ["Gewindebohrer"] = new[] { 40, 41, 42, 43, 44, 45, 46, 47, 48, 49 },
        // Gewindeformer-Aggregat (50, 51 mit gleicher Description in der DB,
        // 52=metrisch Fein, 53=INCH).
        ["Gewindeformer"] = new[] { 50, 51, 52, 53 },

        // ---- Fraesgruppe ----
        // Schaftfraeser-Aggregat — DB-Descriptions:
        //   100=Schaftfraeser, 101=Schaftfraeser Hartmetall,
        //   102=Schaftfraeser schruppen, 103=Schaftfraeser Spezial,
        //   104=Schaftfraeser Einzahn, 105=Schaftfraeser links,
        //   106=(kein ToolGroups-Eintrag, aber existierende Comps).
        // Detail-Typen (ToolPropText.Flags=100..105) werden in der Filter-
        // Sektion als Combo angeboten (Schlichtfraeser/Hartmetallfraeser/...).
        ["Schaftfräser"] = new[] { 100, 101, 102, 103, 104, 105, 106 },
        // Gewindefraeser-Aggregat — alle Norm-Varianten (240..249).
        ["Gewindefräser"] = new[] { 240, 241, 242, 243, 244, 245, 246, 247, 248, 249 },
    };

    /// Lookup: MGroup → Aggregat-Name. Inverse von <see cref="_aggregates"/>,
    /// einmalig beim Klassen-Init aufgebaut.
    private static readonly Dictionary<int, string> _aggregateByMGroup;

    static ToolTaxonomy()
    {
        _aggregateByMGroup = new Dictionary<int, string>();
        foreach (var (name, mgroups) in _aggregates)
            foreach (var m in mgroups)
                _aggregateByMGroup[m] = name;
    }

    /// Aus der ToolGroups-Tabelle der DB die Klassifikation aufbauen.
    /// Sortierung nach (MGroup, SGroup) ist wichtig — Header gilt fuer
    /// alle nachfolgenden Detail-Zeilen bis zum naechsten Header.
    /// Aggregat-Mappings (z.B. "Schaftfraeser" = MGroup 100..106) werden
    /// HIER eingewoben: die DB-Description wird durch den Aggregat-Namen
    /// ersetzt, sodass im Ribbon EIN Sub-Item statt 6 erscheinen.
    public static void Build(IEnumerable<ToolGroup> groups)
    {
        _byKey.Clear();
        _subsByFamily.Clear();
        _mGroupsByAggregate.Clear();

        var sorted = groups
            .Where(g => g.MGroup.HasValue)
            .OrderBy(g => g.MGroup!.Value)
            .ThenBy(g => g.SGroup ?? 0)
            .ToList();

        var currentFamily = ToolFamily.MiscTools;
        foreach (var g in sorted)
        {
            var desc = (g.Description ?? "").Trim();
            if (IsHeader(desc))
            {
                // Header — Familie umschalten.
                currentFamily = MatchHeaderToFamily(StripHeaderPrefix(desc));
                continue;
            }

            // Detail-Zeile — der aktuell offenen Familie zuordnen.
            // Bei leerer Description fallback auf "Sonstige".
            var mGroup = g.MGroup!.Value;
            var key = (mGroup, g.SGroup ?? 0);

            // Aggregat-Lookup: wenn diese MGroup in einem Aggregat steckt,
            // ueberschreibt der Aggregat-Name die DB-Description.
            var subName = _aggregateByMGroup.TryGetValue(mGroup, out var agg)
                ? agg : desc;

            _byKey[key] = (currentFamily, subName);

            if (!string.IsNullOrEmpty(subName))
            {
                if (!_subsByFamily.TryGetValue(currentFamily, out var list))
                    _subsByFamily[currentFamily] = list = new List<string>();
                if (!list.Contains(subName, StringComparer.OrdinalIgnoreCase))
                    list.Add(subName);

                if (!_mGroupsByAggregate.TryGetValue(subName, out var mgList))
                    _mGroupsByAggregate[subName] = mgList = new List<int>();
                if (!mgList.Contains(mGroup))
                    mgList.Add(mGroup);
            }
        }

        // Aggregate-MGroups, die KEINEN ToolGroups-Eintrag haben (z.B.
        // MGroup=106 ohne Description), trotzdem unter dem Aggregat
        // sammeln — die Comps existieren in der DB und sollen vom Sub-
        // Filter erfasst werden.
        foreach (var (name, mgroups) in _aggregates)
        {
            if (!_mGroupsByAggregate.TryGetValue(name, out var list))
                _mGroupsByAggregate[name] = list = new List<int>();
            foreach (var m in mgroups)
                if (!list.Contains(m))
                    list.Add(m);
        }
    }

    /// Alle Sub-Aggregat-Namen einer Familie (fuer Ribbon-DropDown-Items).
    public static IReadOnlyList<string> GetSubs(ToolFamily family) =>
        _subsByFamily.TryGetValue(family, out var list) ? list : Array.Empty<string>();

    /// Alle MGroups die zu einem Sub-Aggregat-Namen gehoeren. Wird vom
    /// FilterVm gebraucht um die Detail-Typ-Combo (ToolPropText) zu
    /// fuellen und Detail-Filter auf <c>ToolComp.GroupId</c> anzuwenden.
    public static IReadOnlyList<int> GetMGroupsForSub(string subName) =>
        _mGroupsByAggregate.TryGetValue(subName, out var list)
            ? list : Array.Empty<int>();

    /// Klassifikation pro ToolComp. Lookup-First aus der DB-Map; wenn die
    /// Komponenten-Group nicht in der ToolGroups-Tabelle steht (selten,
    /// aber moeglich bei verwaisten DB-Eintraegen), Heuristik-Fallback.
    public static (ToolFamily Family, string Sub) Classify(GroupMapping? gm, ToolComp comp)
    {
        var key = (comp.GroupId, comp.SubGroup);
        if (_byKey.TryGetValue(key, out var hit)) return hit;

        // Fallback-Heuristik fuer DB-Groups ohne ToolGroups-Eintrag.
        if (comp.GroupId == 1000) return (ToolFamily.Wendeplatten, "");
        if (string.Equals(gm?.GtcGenericClassId, "ITINSRT", StringComparison.OrdinalIgnoreCase))
            return (ToolFamily.Wendeplatten, "");

        var classId = gm?.GtcGenericClassId;
        if (!string.IsNullOrEmpty(classId))
        {
            if (classId.StartsWith("MIL", StringComparison.OrdinalIgnoreCase)) return (ToolFamily.Fraesgruppe, "");
            if (classId.StartsWith("DRL", StringComparison.OrdinalIgnoreCase)) return (ToolFamily.Bohrgruppe, "");
            if (classId.StartsWith("TAP", StringComparison.OrdinalIgnoreCase)) return (ToolFamily.Bohrgruppe, "");
            if (classId.StartsWith("TRN", StringComparison.OrdinalIgnoreCase)) return (ToolFamily.Drehgruppe, "");
            if (classId.StartsWith("LAT", StringComparison.OrdinalIgnoreCase)) return (ToolFamily.Drehgruppe, "");
        }

        if (string.Equals(gm?.ToolType, "adaptive_item", StringComparison.OrdinalIgnoreCase))
            return (ToolFamily.Werkzeughalter, "");

        return (ToolFamily.MiscTools, "");
    }

    /// Icon-Resource-Key fuer eine Sub-Description. Erst exakter Match,
    /// dann Substring-Heuristik. Default <c>di_Undefined</c>. Die Icon-
    /// Keys entsprechen den DrawingImage-Resourcen in
    /// <c>Resources/Icons/_all.xaml</c> ("di_Drill", "di_EndMill", ...).
    public static string GetIconKey(string description)
    {
        if (string.IsNullOrWhiteSpace(description)) return "di_Undefined";
        var d = description.Trim();

        // Exakte Matches (User-spezifische Description-Werte).
        if (_iconByExactDesc.TryGetValue(d, out var key)) return key;

        // Substring-Heuristik — case-insensitive, in Reihenfolge der
        // Spezifizitaet (laengere Pattern zuerst um z.B. "Wendeplatten-
        // bohrer" vor "bohrer" zu matchen).
        var l = d.ToLowerInvariant();
        if (l.Contains("wendeplattenbohrer")) return "di_WpDrill";
        if (l.Contains("zentrierbohrer"))     return "di_CenterDrill";
        if (l.Contains("stufenbohrer"))       return "di_Drill";
        if (l.Contains("spiralbohrer"))       return "di_Drill";
        if (l.Contains("gewindebohrer"))      return "di_Tap";
        if (l.Contains("nc senker"))          return "di_NcSink";
        if (l.Contains("kegelsenker"))        return "di_CounterSink";
        if (l.Contains("rückwärtssenker") ||
            l.Contains("rueckwaertssenker"))  return "di_BackSink";
        if (l.Contains("senkbohrer"))         return "di_CounterBore";
        if (l.Contains("reibahle"))           return "di_Reamer";
        if (l.Contains("bohrstange"))         return "di_AxialBoring";
        if (l.Contains("feinbohrkopf") ||
            l.Contains("aufbohrkopf"))        return "di_RadialBoring";

        if (l.Contains("schaftfräser") ||
            l.Contains("schaftfraeser"))      return "di_EndMill";
        if (l.Contains("kugelfräser") ||
            l.Contains("kugelfraeser"))       return "di_BallNose";
        if (l.Contains("fasenfräser") ||
            l.Contains("fasenfraeser"))       return "di_ChamferMill";
        if (l.Contains("messerkopf"))         return "di_FaceMill";
        if (l.Contains("scheibenfräser") ||
            l.Contains("scheibenfraeser"))    return "di_Slitting";
        if (l.Contains("t-nutenfräser") ||
            l.Contains("t-nutenfraeser") ||
            l.Contains("nutenfräser") ||
            l.Contains("nutenfraeser"))       return "di_SlotMill";
        if (l.Contains("radiusfräser konkav")||
            l.Contains("radiusfraeser konkav"))return "di_RadiusMillKonkav";
        if (l.Contains("schwalbenschwanz"))   return "di_DoveMill";
        if (l.Contains("konikfräser") ||
            l.Contains("konikfraeser"))       return "di_ConicalMill";
        if (l.Contains("lollipop"))           return "di_Lollipop";
        if (l.Contains("eckenradiusfräser") ||
            l.Contains("eckenradiusfraeser")) return "di_RadiusMill";
        if (l.Contains("gravier"))            return "di_Engrave";
        if (l.Contains("gewindefräser") ||
            l.Contains("gewindefraeser"))     return "di_ThreadMill";
        if (l.Contains("tonnenfräser") ||
            l.Contains("tonnenfraeser"))      return "di_BarellMill";

        if (l.Contains("aussendreh") ||
            l.Contains("außendreh"))          return "di_TurnOuter";
        if (l.Contains("innendreh"))          return "di_TurnInner";
        if (l.Contains("einstech") &&
            l.Contains("aussen"))             return "di_Grooving";
        if (l.Contains("einstech") &&
            l.Contains("innen"))              return "di_InnerGroove";
        if (l.Contains("einstech") &&
            (l.Contains("stirn") ||
             l.Contains("strin")))            return "di_GroovingFront";
        if (l.Contains("gewindedrehhalter"))  return "di_Thread";
        if (l.Contains("gewindebohrstange"))  return "di_ThreadInner";

        if (l.Contains("weldon"))             return l.Contains("verläng") || l.Contains("verlaeng") ? "di_WeldonShank" : "di_WeldonHolder";
        if (l.Contains("abs"))                return l.Contains("verläng") || l.Contains("verlaeng") ? "di_ABSShank" : "di_ABSHolder";
        if (l.Contains("kaiser") ||
            l.Contains("ausdreh"))            return l.Contains("verläng") || l.Contains("verlaeng") ? "di_KaiserCKShank" : "di_KaiserCKHolder";
        if (l.Contains("capto"))              return l.Contains("verläng") || l.Contains("verlaeng") ? "di_CaptoShank" : "di_CaptoHolder";
        if (l.Contains("whistle"))            return l.Contains("verläng") || l.Contains("verlaeng") ? "di_WhistleNotchShank" : "di_WhistleNotchHolder";
        if (l.Contains("schrumpf"))           return l.Contains("verläng") || l.Contains("verlaeng") ? "di_ShrinkShank" : "di_ShrinkHolder";
        if (l.Contains("tribos"))             return "di_TribosHolder";
        if (l.Contains("er-spannzange") ||
            l.Contains("er spannzange"))      return l.Contains("verläng") || l.Contains("verlaeng") ? "di_ErColletShank" : "di_ErColletHolder";
        if (l.Contains("oz-spannzange") ||
            l.Contains("oz spannzange"))      return l.Contains("verläng") || l.Contains("verlaeng") ? "di_OzColletShank" : "di_OzColletHolder";
        if (l.Contains("kraftspannfutter"))   return l.Contains("verläng") || l.Contains("verlaeng") ? "di_CpColletShank" : "di_CpColletHolder";
        if (l.Contains("mla") ||
            l.Contains("garant"))             return l.Contains("verläng") || l.Contains("verlaeng") ? "di_MicroGarantShank" : "di_MicroGarantHolder";
        if (l.Contains("morse"))              return l.Contains("verläng") || l.Contains("verlaeng") ? "di_MorseTaperShank" : "di_MorseTaperHolder";
        if (l.Contains("aufsteckdorn") ||
            l.Contains("kombi-fräser") ||
            l.Contains("kombi-fraeser"))      return l.Contains("verläng") || l.Contains("verlaeng") ? "di_MillArborShank" : "di_MillArborHolder";
        if (l.Contains("topcut") ||
            l.Contains("konische schraub"))   return l.Contains("verläng") || l.Contains("verlaeng") ? "di_TopCutShank" : "di_TopCutHolder";
        if (l.Contains("zylindrische schraub"))return l.Contains("verläng") || l.Contains("verlaeng") ? "di_CylindricalScrewShank" : "di_CylindricalScrewHolder";
        if (l.Contains("ht-chuck") ||
            l.Contains("hd-kraft"))           return l.Contains("verläng") || l.Contains("verlaeng") ? "di_HTChuckShank" : "di_HTChuckHolder";
        if (l.Contains("bohrfutter"))         return l.Contains("verläng") || l.Contains("verlaeng") ? "di_DrillChuckShank" : "di_DrillChuckHolder";
        if (l.Contains("drehhalter"))         return "di_TurnHolder";
        if (l.Contains("reduzier"))           return "di_ReduceSleeve";

        if (l.Contains("wendeplatte"))        return "di_Insert";
        if (l.Contains("spannzange"))         return "di_clamping";
        if (l.Contains("schraube") ||
            l.Contains("mitnehmer"))          return "di_Screw";
        if (l.Contains("messen"))             return "di_Measure";

        return "di_Undefined";
    }

    private static readonly Dictionary<string, string> _iconByExactDesc =
        new(StringComparer.OrdinalIgnoreCase);

    private static bool IsHeader(string desc) =>
        desc.StartsWith("Gruppe:", StringComparison.OrdinalIgnoreCase);

    private static string StripHeaderPrefix(string desc)
    {
        var idx = desc.IndexOf(':');
        return idx < 0 ? desc : desc.Substring(idx + 1).Trim();
    }

    /// Synonym-Match: Header-Text → ToolFamily. Toleriert Schreibvarianten
    /// (Bohrer/Bohrgruppe/Bohren), Plural/Singular, ohne und mit Umlauten.
    /// Wenn nichts matcht → MiscTools.
    private static ToolFamily MatchHeaderToFamily(string headerName)
    {
        var n = headerName.ToLowerInvariant();
        if (n.Contains("bohr") && !n.Contains("zubeh"))            return ToolFamily.Bohrgruppe;
        if (n.Contains("fräs") || n.Contains("fraes"))             return ToolFamily.Fraesgruppe;
        if (n.Contains("spezial"))                                 return ToolFamily.Spezialgruppe;
        if (n.Contains("dreh"))                                    return ToolFamily.Drehgruppe;
        if (n.Contains("wendeplatte"))                             return ToolFamily.Wendeplatten;
        if (n.Contains("aufnahme") || n.Contains("halter"))        return ToolFamily.Werkzeughalter;
        if (n.Contains("verläng") || n.Contains("verlaeng"))       return ToolFamily.Verlaengerungen;
        if (n.Contains("zubehör") || n.Contains("zubehoer"))       return ToolFamily.Zubehoerteile;
        if (n.Contains("misc") || n.Contains("sonst"))             return ToolFamily.MiscTools;
        return ToolFamily.MiscTools;
    }
}
