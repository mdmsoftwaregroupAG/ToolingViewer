namespace MdmTooling.Viewer.Services;

/// Mapping ISO-13399-Property-Code → deutscher Anzeigename. Wird von der
/// Filter-Sektion in der Komponenten-Bibliothek genutzt — die Eingabefelder
/// labeln dort z.B. <c>"Durchmesser (DC)"</c> statt nur <c>"DC"</c>.
///
/// Pflege-Quelle: <c>plib_property_registry.json</c> + property_mapping.json.
/// Wenn ein Code hier nicht gepflegt ist, faellt <see cref="GetGerman"/> auf
/// den Code selbst zurueck — die Filter-Box bleibt funktional, nur der Label
/// ist dann roh.
public static class PropertyLabels
{
    private static readonly Dictionary<string, string> _de = new(StringComparer.OrdinalIgnoreCase)
    {
        // --- Geometrie / Schnittwerte ---
        ["DC"]     = "Durchmesser",
        ["DCX"]    = "Aussendurchmesser",
        ["DCB"]    = "Bohrungsdurchmesser",
        ["DCBN"]   = "Bohrungs-Ø min.",
        ["DCBX"]   = "Bohrungs-Ø max.",
        ["DCON"]   = "Schaftdurchmesser",
        ["DMM"]    = "Schaft-Ø (Mech.)",
        ["DN"]     = "Halsdurchmesser",
        ["BD"]     = "Body-Durchmesser",
        ["BBD"]    = "Body-Bezugs-Ø",

        // --- Längen ---
        ["OAL"]    = "Gesamtlänge",
        ["LF"]     = "Funktionslänge",
        ["LU"]     = "Max. Tiefe",
        ["LU2"]    = "Max. Tiefe 2.Stufe",
        ["LCF"]    = "Schneidkantenlänge",
        ["L"]      = "Länge",
        ["LB"]     = "Spannlänge",
        ["LBN"]    = "Halslänge",
        ["LN"]     = "Länge Freischnitt",
        ["LPR"]    = "Vorspannlänge",
        ["LS"]     = "Schaftlänge",
        ["LSC"]    = "Einspannlänge",
        ["LSCMN"]  = "Einspannlänge min.",
        ["APMX"]   = "Schneidenlänge",
        ["LAS"]    = "Tool-Assembly-Länge",
        ["OVHX"]   = "Auskragung max.",
        ["PLEN"]   = "Plug-Länge",
        ["BL"]     = "Schraubenlänge",

        // --- Winkel ---
        ["FHA"]    = "Spiralwinkel",
        ["SIG"]    = "Spitzenwinkel",
        ["SIG2"]   = "Spitzenwinkel 2",
        ["GAMF"]   = "Spanwinkel",
        ["KAPR"]   = "Einstellwinkel",
        ["PANG"]   = "Lead-Winkel",
        ["BHTA"]   = "Halter-Winkel",
        ["AHF"]    = "Anschlagwinkel",
        ["RAR"]    = "Winkel Rechts",
        ["RAL"]    = "Winkel Links",

        // --- Schneidenanzahl ---
        ["ZEFP"]   = "Zähnezahl",
        ["ZEFF"]   = "Zähnezahl wirksam",
        ["NOF"]    = "Nutenzahl",
        ["ZINS"]   = "Anzahl Inserts",
        ["ZPSC"]   = "Plattenanzahl",

        // --- Form-Eckwerte ---
        ["RE"]     = "Eckenradius",
        ["EPSR"]   = "Eckenwinkel",
        ["CHW"]    = "Fasenbreite",
        ["TP"]     = "Plattendicke",
        ["IC"]     = "Inscribed Circle",

        // --- Allgemein / Material / Drehzahl ---
        ["WT"]     = "Gewicht",
        ["RPMX"]   = "Drehzahl max.",
        ["BMC"]    = "Schnittmaterial",
        ["HAND"]   = "Drehrichtung",
        ["MTP"]    = "Material-Typ",
        ["NOI"]    = "Anzahl Inserts",
        ["CEDC"]   = "Center-Schneide",
        ["DPC"]    = "Detail-Code",
        ["FTM"]    = "Fasen-Typ",

        // --- Limits / Coolant ---
        ["ELMAX"]  = "Spannbereich max.",
        ["ELMIN"]  = "Spannbereich min.",
    };

    /// Deutscher Anzeigename. Faellt auf den Code zurueck wenn unbekannt —
    /// damit bleibt die UI funktional auch ohne Eintrag, der Code ist dann
    /// selbst der Label-Hinweis.
    public static string GetGerman(string isoCode)
    {
        if (string.IsNullOrEmpty(isoCode)) return "";
        return _de.TryGetValue(isoCode, out var de) ? de : isoCode;
    }

    /// Voller Filter-Label im Stil <c>"Durchmesser (DC)"</c>. Wenn der
    /// Code in keinem Dictionary steht, nur <c>"DC"</c>.
    public static string FormatLabel(string isoCode)
    {
        if (string.IsNullOrEmpty(isoCode)) return "";
        return _de.TryGetValue(isoCode, out var de) ? $"{de} ({isoCode})" : isoCode;
    }

    /// Ist dieser Code als Filter-Property sinnvoll?  Ja fuer Geometrie,
    /// Längen, Winkel, Schneidenanzahl, Eckwerte. Nein fuer reine
    /// String-/Code-Properties (HAND, BMC, MTP, BBD, DPC, FTM) — diese
    /// sind nicht-numerisch und gehoeren nicht in eine Number-Filter-UI.
    public static bool IsFilterable(string isoCode)
    {
        if (string.IsNullOrEmpty(isoCode)) return false;
        return _excludeFromFilter.Contains(isoCode) is false;
    }

    private static readonly HashSet<string> _excludeFromFilter =
        new(StringComparer.OrdinalIgnoreCase)
    {
        "HAND", "BMC", "MTP", "BBD", "DPC", "FTM", "CCMS",
    };

    /// Default-Reihenfolge fuer die Filter-Eingaben. Codes, die hier nicht
    /// gelistet sind, werden alphabetisch hinter den gelisteten angefuegt
    /// (siehe <see cref="OrderedFilterProperties"/>). Reihenfolge ergibt
    /// sich aus dem MDM-UI-Konvention der Eigenschaften-Tabs (DC zuerst,
    /// dann Längen, dann Winkel, dann Zähne).
    private static readonly string[] _defaultOrder =
    {
        "DC", "DCX", "DCB", "DCON", "DMM",
        "APMX", "LU", "LF", "OAL", "L", "LCF", "LU2", "LB", "LBN", "LS", "LSC",
        "FHA", "SIG", "SIG2", "GAMF", "KAPR",
        "ZEFP", "ZEFF", "NOF",
        "RE", "CHW", "EPSR",
        "BD", "DCBN", "DCBX",
    };

    /// Liefert die uebergebenen Codes in Default-Order, alle nicht gelisteten
    /// alphabetisch hinten dran. Filtert ueber <see cref="IsFilterable"/>.
    public static IEnumerable<string> OrderedFilterProperties(IEnumerable<string> codes)
    {
        var set = new HashSet<string>(codes.Where(IsFilterable), StringComparer.OrdinalIgnoreCase);
        foreach (var code in _defaultOrder)
            if (set.Remove(code))
                yield return code;
        foreach (var code in set.OrderBy(c => c, StringComparer.OrdinalIgnoreCase))
            yield return code;
    }
}
