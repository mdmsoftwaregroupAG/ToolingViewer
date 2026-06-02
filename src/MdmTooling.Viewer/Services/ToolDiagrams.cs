namespace MdmTooling.Viewer.Services;

/// Mapping Sub-Gruppen-Description (DB-ToolGroups.Description) → Dateiname
/// einer Bemassungsskizze in <c>Resources/ParamDiagrams/*.svg</c>. Wird vom
/// <see cref="ParamDiagramLoader"/> aufgeloest und in der Filter-Sektion der
/// Komponenten-Bibliothek gerendert.
///
/// Pflege: nur Substring-Heuristik analog zu
/// <see cref="ToolTaxonomy.GetIconKey"/> — keine eigene Daten-Tabelle, damit
/// neue Sub-Gruppen-Schreibvarianten ohne Code-Pflege funktionieren.
/// Ist nichts gematcht, wird <c>null</c> zurueckgegeben — die UI versteckt
/// dann den Image-Bereich.
public static class ToolDiagrams
{
    /// SVG-Dateiname (mit Endung) fuer eine Sub-Gruppen-Description, oder
    /// <c>null</c> wenn keine Skizze hinterlegt ist. Fallt zurueck auf eine
    /// generische Familie-Skizze, wenn die Sub-Gruppe selbst nicht matcht.
    public static string? GetDiagramFileName(ToolFamily family, string subGroupDescription)
    {
        var sub = (subGroupDescription ?? "").Trim().ToLowerInvariant();

        // ---- Bohrgruppe ----
        if (sub.Contains("wendeplattenbohrer"))                   return "WpBohParams.svg";
        if (sub.Contains("zentrierbohrer"))                       return "ZentrDrillParams.svg";
        if (sub.Contains("stufenbohrer"))                         return "StufenBohDrillParams.svg";
        if (sub.Contains("spiralbohrer"))                         return "SpiBohParams.svg";
        if (sub.Contains("gewindebohrer"))                        return "GewindeDrillParams.svg";
        if (sub.Contains("nc senker") || sub.Contains("ncsenker"))return "NcSenkerDrillParams.svg";
        if (sub.Contains("kegelsenker"))                          return "SenkerDrillParams.svg";
        if (sub.Contains("rückwärtssenker") ||
            sub.Contains("rueckwaertssenker"))                    return "BackSinkDrillParams.svg";
        if (sub.Contains("senkbohrer"))                           return "ZapfensenkerDrillParams.svg";
        if (sub.Contains("reibahle"))                             return "ReibDrillParams.svg";
        if (sub.Contains("bohrstange"))                           return "ExtDrillParams.svg";
        if (sub.Contains("feinbohrkopf") ||
            sub.Contains("aufbohrkopf"))                          return "AusdrehDrillParams.svg";

        // ---- Fräsgruppe ----
        if (sub.Contains("schaftfräser") ||
            sub.Contains("schaftfraeser"))                        return "EndMilParams.svg";
        if (sub.Contains("kugelfräser") ||
            sub.Contains("kugelfraeser"))                         return "BullNoseParams.svg";
        if (sub.Contains("fasenfräser") ||
            sub.Contains("fasenfraeser"))                         return "ChamferMillParams.svg";
        if (sub.Contains("messerkopf"))                           return "FaceMillParams.svg";
        if (sub.Contains("scheibenfräser") ||
            sub.Contains("scheibenfraeser"))                      return "TrennMillParams.svg";
        if (sub.Contains("t-nutenfräser") ||
            sub.Contains("t-nutenfraeser") ||
            sub.Contains("nutenfräser") ||
            sub.Contains("nutenfraeser"))                         return "TNutMillParams.svg";
        if (sub.Contains("radiusfräser konkav") ||
            sub.Contains("radiusfraeser konkav"))                 return "ViertelkreisMillParams.svg";
        if (sub.Contains("schwalbenschwanz"))                     return "SchwalbenschwantzMillParams.svg";
        if (sub.Contains("konikfräser") ||
            sub.Contains("konikfraeser"))                         return "WinkelMillParams.svg";
        if (sub.Contains("lollipop") || sub.Contains("lolipop"))  return "LolipopMillParams.svg";
        if (sub.Contains("eckenradiusfräser") ||
            sub.Contains("eckenradiusfraeser"))                   return "EckMillParams.svg";
        if (sub.Contains("gravier"))                              return "EngraveMillParams.svg";
        if (sub.Contains("gewindefräser") ||
            sub.Contains("gewindefraeser"))                       return "ThreadMillParams.svg";
        if (sub.Contains("tonnenfräser") ||
            sub.Contains("tonnenfraeser"))                        return "KopierfräserMillParams.svg";
        if (sub.Contains("highfeed") || sub.Contains("hochvor"))  return "HighFeedParams.svg";
        if (sub.Contains("kreissegment"))                         return "KreissegmentMillParams.svg";

        // ---- Drehgruppe ----
        if (sub.Contains("aussendreh") || sub.Contains("außendreh")) return "AussenDrehstahlParams.svg";
        if (sub.Contains("innendreh"))                               return "InnenDrehstahlParams.svg";
        if (sub.Contains("einstech") && sub.Contains("aussen"))      return "StechenAussenParams.svg";
        if (sub.Contains("einstech") && sub.Contains("innen"))       return "EinstechenInnenParams.svg";
        if (sub.Contains("einstech") &&
           (sub.Contains("stirn") || sub.Contains("strin")))         return "StechenPlanParams.svg";
        if (sub.Contains("gewindedrehhalter"))                       return "GewAussenParams.svg";
        if (sub.Contains("gewindebohrstange"))                       return "GewInnenParams.svg";
        if (sub.Contains("drehhalter"))                              return "AussenDrehstahlParams.svg";

        // ---- Werkzeughalter / Verlängerungen ----
        if (sub.Contains("verläng") || sub.Contains("verlaeng"))
        {
            if (sub.Contains("schrumpf"))    return "ExtShrinkParams.svg";
            if (sub.Contains("er ") || sub.Contains("er-") ||
                sub.Contains("oz ") || sub.Contains("oz-") ||
                sub.Contains("collet"))      return "ExtColletParams.svg";
            if (sub.Contains("weldon"))      return "ExtWeldonParams.svg";
            if (sub.Contains("abs"))         return "ExtAbsParams.svg";
            if (sub.Contains("capto"))       return "ExtCaptoParams.svg";
            if (sub.Contains("aufsteck") ||
                sub.Contains("kombi") ||
                sub.Contains("dorn"))        return "ExtArborParams.svg";
            if (sub.Contains("kaiser") ||
                sub.Contains("ausdreh"))     return "ExtCkParams.svg";
            if (sub.Contains("konische schraub"))   return "ExtConeFitParams.svg";
            if (sub.Contains("zylindrische schraub"))return "ExtCylindricalFitParams.svg";
            if (sub.Contains("mla") ||
                sub.Contains("garant"))      return "ExtMlaParams.svg";
            if (sub.Contains("morse"))       return "ExtMorseConeParams.svg";
            if (sub.Contains("whistle"))     return "ExtWhistleNotchParams.svg";
            if (sub.Contains("reduzier"))    return "ExtReduzParams.svg";
            if (sub.Contains("bohrfutter"))  return "ExtPgParams.svg";
            if (sub.Contains("bohr"))        return "ExtDrillParams.svg";
        }
        else
        {
            if (sub.Contains("schrumpf"))    return "HolderShrinkParams2.svg";
            if (sub.Contains("tribos"))      return "HolderTribosParams2.svg";
            if (sub.Contains("er-spannzange") ||
                sub.Contains("er spannzange"))return "HolderErColletParams2.svg";
            if (sub.Contains("oz-spannzange") ||
                sub.Contains("oz spannzange"))return "HolderOzColletParams.svg";
            if (sub.Contains("weldon"))      return "HolderWeldonParams2.svg";
            if (sub.Contains("kraftspannfutter"))return "HolderChuckParams.svg";
            if (sub.Contains("mla") ||
                sub.Contains("garant"))      return "HolderMLA_Params.svg";
            if (sub.Contains("morse"))       return "HolderMorseConeParams.svg";
            if (sub.Contains("whistle"))     return "HolderWhistleNotchParams2.svg";
            if (sub.Contains("aufsteck") ||
                sub.Contains("kombi-fräser") ||
                sub.Contains("kombi-fraeser"))return "HolderFraesDornParams2.svg";
            if (sub.Contains("konische schraub"))   return "HolderConeFitScrewParams2.svg";
            if (sub.Contains("zylindrische schraub"))return "HolderCylindricalScrewParams2.svg";
            if (sub.Contains("bohrfutter"))  return "HolderPgParams.svg";
            if (sub.Contains("ht-chuck") ||
                sub.Contains("hd-kraft"))    return "HolderWTEParams.svg";
        }

        // ---- Wendeplatten / Zubehör ----
        if (sub.Contains("wendeplatte"))                             return "WpParams.svg";
        if (sub.Contains("spannmutter") || sub.Contains("dichtscheibe"))
            return "DichtscheibeParams.svg";
        if (sub.Contains("schraube") || sub.Contains("mitnehmer"))   return "SchraubeParams.svg";
        if (sub.Contains("distanz"))                                 return "DistanzRingParams.svg";
        if (sub.Contains("mitnehmer"))                               return "MitnehmerRingParams.svg";
        if (sub.Contains("kühl") || sub.Contains("kuehl"))           return "KühlRingParams.svg";
        if (sub.Contains("spannzange"))                              return "ErSpanzangeParams.svg";

        // ---- Familie-Default (wenn Sub-Gruppe leer oder unbekannt) ----
        return family switch
        {
            ToolFamily.Bohrgruppe       => "SpiBohParams.svg",
            ToolFamily.Fraesgruppe      => "EndMilParams.svg",
            ToolFamily.Drehgruppe       => "AussenDrehstahlParams.svg",
            ToolFamily.Wendeplatten     => "WpParams.svg",
            ToolFamily.Werkzeughalter   => "HolderShrinkParams2.svg",
            ToolFamily.Verlaengerungen  => "ExtShrinkParams.svg",
            ToolFamily.Zubehoerteile    => "ErSpanzangeParams.svg",
            _                           => null,
        };
    }
}
