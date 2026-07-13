using System.Text.Json;
using System.Text.Json.Serialization;

namespace MdmTooling.Gtc.Mapping;

/// User-maintained mapping file (property_mapping.json) that tells us
/// for each ToolGroup (MGroup:SGroup) how to translate Val1..Val25 into
/// GTC / ISO-13399 property symbols (DC, OAL, KAPR, etc.).
/// The user fills this in iteratively per group — there is intentionally
/// no documentation, so we keep it data-driven.
public class PropertyMappingFile
{
    [JsonPropertyName("version")] public int Version { get; set; } = 1;

    /// Component-Mappings — Schlüssel "MGroup:SGroup", gematcht gegen ToolComp.Val*.
    [JsonPropertyName("groups")]
    public Dictionary<string, GroupMapping> Groups { get; set; } = new();

    /// Assembly-Mapping — EINE flache Val→Property-Tabelle, gilt universell für
    /// alle Assemblies (gematcht gegen ToolAssembly.Val*). Im Gegensatz zu den
    /// Component-Groups ist das KEIN Dictionary nach Group-Key — die Val-Slot-
    /// Bedeutung in der ToolAssembly-Tabelle ist konsistent über alle Records.
    [JsonPropertyName("assembly_mapping")]
    public GroupMapping? AssemblyMapping { get; set; }
}

public class GroupMapping
{
    /// Human-readable note (e.g. "Stufenbohrer HSS DIN1897 90°")
    [JsonPropertyName("description")] public string? Description { get; set; }

    /// GTC generic class id, e.g. "MILSQS" for square shoulder mills.
    [JsonPropertyName("gtc_generic_class_id")] public string? GtcGenericClassId { get; set; }

    /// GTC vendor class id, e.g. "ADPRS_MHSKA63_WZYL01" — vendor-specific code
    /// composed from the generic class id + connection codes per GTC norm.
    [JsonPropertyName("gtc_vendor_class_id")] public string? GtcVendorClassId { get; set; }

    /// Override für die GTC-Klasse der GESAMT-Assembly (nicht dieses Bauteils).
    /// Normalerweise erbt die Assembly ihre Klasse vom Schneid-Werkzeug-Kind
    /// (z.B. Halter TRNTHEI). Manche Werkzeuge werden aber nach der OPERATION
    /// klassifiziert: eine Einstech-/Stech-Platte (INSCPRFG, "Wendeplatten
    /// Einstechen") macht die Assembly zu TRNPEI (External parting and grooving
    /// tool), unabhängig von der Halter-Klasse. Setzt ein beliebiges Child-Mapping
    /// dieses Feld, gewinnt es für die Assembly-Klasse. Sandvik-konform
    /// (Vorlage.p21: Assembly = TRNPEI, Halter = TRNTHEI).
    [JsonPropertyName("assembly_class")] public string? AssemblyClass { get; set; }

    /// "tool_item" | "adaptive_item" | "assembly"
    [JsonPropertyName("tool_type")] public string ToolType { get; set; } = "tool_item";

    /// Map from "Val1".."Val25" to ISO-13399 property symbol (e.g. "DC", "OAL", "KAPR").
    [JsonPropertyName("value_to_property")]
    public Dictionary<string, string> ValueToProperty { get; set; } = new();

    /// Constant properties per group, e.g. {"BMC":"S","HAND":"R","DPC":"1"}.
    /// Values may be string, int, or float — emitted verbatim into the product JSON.
    [JsonPropertyName("static_properties")]
    public Dictionary<string, object>? StaticProperties { get; set; }

    /// Parser, der ISO-13399-Code-Properties aus dem BEZEICHNUNGS-String der
    /// Komponente (oder der Manufact_ID) extrahiert — die ISO-5608-/Sandvik-Codes
    /// stecken im Namen (z.B. "254RG-16CC01-110", "QS-266-RFA2525-16C",
    /// "ECO SCLCR2525X09"), NICHT in Val-Slots. Jede benannte Regex-Gruppe wird
    /// auf einen Property-Code abgebildet; eine optionale value_maps-Tabelle
    /// uebersetzt das gefangene Token in seinen ISO-Wert (z.B. Plattentyp-Token
    /// "RG" → insert shape code "T").
    [JsonPropertyName("designation_parser")]
    public DesignationParser? DesignationParser { get; set; }

    /// Erzwingt für einzelne ISO-Property-Codes eine bestimmte PLIB-Klasse (BSU)
    /// in der p21 — Override der `parent_class_bsu` aus der Property-Registry.
    /// Nötig, weil derselbe Code je nach Kontext zu unterschiedlichen Klassen
    /// gehört: z.B. die Identitäts-Properties einer Wendeplatte (insert shape/seat/
    /// interface) liegen bei Sandvik unter der Insert-Klasse 71DDA089C8D1E, am
    /// Halter aber dieselben Codes als Sitz-Beschreibung unter 71D0808DA853B.
    /// GO2cam liest den Insert-TYP aus dieser Klasse — ohne korrekte Bindung wird
    /// die Platte als falscher Typ erkannt. Map: Property-Code → PLIB-BSU. Wird im
    /// Catalog-JSON als {"value":.., "class_bsu":".."} emittiert (vom gtcparser
    /// ausgewertet).
    [JsonPropertyName("property_classes")]
    public Dictionary<string, string>? PropertyClasses { get; set; }

    /// Map from a ToolComp DB COLUMN (not a Val slot) to an ISO-13399 property,
    /// e.g. {"Direction":"HAND","User4":"OMG"}. Some tool attributes live in
    /// dedicated columns rather than Val1..Val25 — most importantly HAND in the
    /// coded <c>Direction</c> column (0 = R / right, 1 = L / left, NULL = unset).
    /// Supported columns: Direction (→ "R"/"L"), User1..User4, Design, KeyWord,
    /// Weight. Empty/NULL columns emit nothing. Multiple codes per column via ';'.
    [JsonPropertyName("column_to_property")]
    public Dictionary<string, string>? ColumnToProperty { get; set; }

    /// Map from "Val1".."Val25" to a ISO-13399 property with a name_scope, e.g.
    ///   "Val5": {"code":"KAPR","name_scope":"titp"}
    /// becomes
    ///   "KAPR": { "value": <Val5>, "name_scope": "titp" }
    [JsonPropertyName("scoped_properties")]
    public Dictionary<string, ScopedPropertyTemplate>? ScopedProperties { get; set; }

    /// Vorzeichen-abhängige Properties — z.B. Schaftfräser-Konvention "Val7 < 0
    /// = Fase, Val7 > 0 = Eckenradius". GTC will den Wert IMMER positiv haben,
    /// und Fase vs Radius sind unterschiedliche Properties (CHW vs RE).
    /// Beispiel:
    ///   "Val7": { "positive": "RE", "negative": "CHW" }
    /// → Val7 = +0.5  → "RE": 0.5
    /// → Val7 = -0.3  → "CHW": 0.3   (absoluter Wert)
    /// → Val7 = 0     → keine Property emittiert
    [JsonPropertyName("conditional_value_to_property")]
    public Dictionary<string, ConditionalProperty>? ConditionalValueToProperty { get; set; }

    /// Optional connection interfaces (machine side, workpiece side)
    [JsonPropertyName("connection_interfaces")]
    public List<ConnectionInterfaceTemplate>? ConnectionInterfaces { get; set; }

    // ---- Stack-positioning hints (auto-detectable from bbox correlation) ----

    /// Which Val slot ("Val1".."Val25") holds the Overall Length (OAL)?
    [JsonPropertyName("oal_val")] public string? OalVal { get; set; }

    /// Which Val slot holds the Functional Length (Auskraglänge)?
    [JsonPropertyName("lf_val")] public string? LfVal { get; set; }

    /// Which Val slot holds the Length-Shank-Connection (Einstecktiefe)?
    [JsonPropertyName("lsc_val")] public string? LscVal { get; set; }

    /// Which Val slot holds the Cutting Diameter / main Diameter?
    [JsonPropertyName("dc_val")] public string? DcVal { get; set; }

    /// Tool axis in the local mesh coordinate system: 'X', 'Y', or 'Z'.
    [JsonPropertyName("axis")] public string Axis { get; set; } = "X";

    /// True once auto-detected (not user-confirmed yet).
    [JsonPropertyName("auto_detected")] public bool AutoDetected { get; set; }

    /// Wenn `false`, werden alle Children dieser Group beim Catalog-Export
    /// übersprungen (kein eigenes Product, nicht in Subsets). Default `true`.
    /// Nützlich für Mechanik-Teile (Wendeplatten, Schrauben), die nur in MDM
    /// für die Stückliste/3D-Visualisierung gebraucht werden, aber NICHT als
    /// eigenständige GTC-Items emittiert werden sollen — analog zu Sandvik.
    [JsonPropertyName("include_in_catalog")] public bool IncludeInCatalog { get; set; } = true;

    /// ClampMe-basierte Overrides — innerhalb derselben (Group:Sub) gibt es
    /// Tool-Varianten, die mechanisch unterschiedliche Connection-Schnittstellen
    /// haben (z.B. 130:2 enthält Multifunktionsfräser MIT Face-Mill-Arbor
    /// (ClampMe=ZYLB22) UND Eckmesserkopf-Einschraubfräser (ClampMe=M12).
    /// Beide unterscheiden sich nicht durch Group/Sub, sondern durch
    /// `ToolComps.ClampMe`. Hier kann pro ClampMe-Wert ein Override-Block
    /// stehen, der gtc_vendor_class_id und/oder den machine-Connection-Code
    /// auf den realen Wert anpasst. Skip wenn ClampMe leer oder kein Match.
    [JsonPropertyName("clamp_me_overrides")]
    public Dictionary<string, ClampMeOverride>? ClampMeOverrides { get; set; }

    /// Optionale Normalisierungstabelle für datengetriebene Connection-Codes
    /// (siehe <see cref="ConnectionInterfaceTemplate.FromDb"/>). Der DB-String
    /// (z.B. "PolyMill P20" mit Leerzeichen, gemischter Schreibweise) wird hier
    /// auf einen GTC-konformen Code (z.B. "POLY-P20") gemappt. Wenn die
    /// DB-Strings bereits GTC-konform sind, kann das Feld leer bleiben.
    [JsonPropertyName("connection_aliases")]
    public Dictionary<string, string>? ConnectionAliases { get; set; }

    /// Welcher Val-Slot bestimmt die CSW-Distanz (Werkstück-Connection-Position
    /// entlang der Tool-Achse) bei adaptive_items? Default: LF (sonst OAL, sonst
    /// Mesh-Länge). Nötig wenn der nächste Komponenten-Sitz NICHT bei LF liegt —
    /// z.B. modulare Bohrkörper, deren WP-Spitze an der Front (OAL) sitzt, nicht
    /// bei der Funktionslänge.
    [JsonPropertyName("csw_val")] public string? CswVal { get; set; }

    /// Wenn true: PCS-Origin = vom Stacker berechnete Position (TranslateX),
    /// statt [0,0,0]. Nötig für Komponenten, die NICHT über die Connection-Kette
    /// platziert werden können (z.B. modularer Bohrkörper: sein Nullpunkt muss an
    /// der Halter-Nominallänge liegen — exakt die Stacker-Cumulative-Position).
    /// CSW folgt dann auf die Mesh-Front (TranslateX + bbox.MaxX).
    [JsonPropertyName("pcs_from_stack")] public bool PcsFromStack { get; set; }

    /// Per-Varianten-Overrides innerhalb derselben Group:Sub. Sammelgruppen (z.B.
    /// 35:0, 2:71) enthalten strukturell unterschiedliche Werkzeuge mit
    /// abweichenden Val-Layouts/Klassen/Connections. Eine Variante matcht über
    /// <c>ToolComp.ClampMe</c>/<c>ClampNext</c> (Substring, case-insensitive) und
    /// überschreibt die angegebenen Felder; nicht gesetzte Felder erben vom Basis-
    /// Mapping. Die ERSTE matchende Variante gewinnt.
    [JsonPropertyName("variants")] public List<GroupVariant>? Variants { get; set; }
}

/// Per-Komponente-Override innerhalb einer <see cref="GroupMapping"/>, ausgewählt
/// über einen Substring-Match auf ClampMe/ClampNext. Nur gesetzte (non-null)
/// Felder überschreiben das Basis-Mapping.
public class GroupVariant
{
    /// Substring der in <c>ToolComp.ClampMe</c> vorkommen muss (case-insensitive).
    /// Leer/null = keine ClampMe-Bedingung.
    [JsonPropertyName("match_clamp_me")]   public string? MatchClampMe { get; set; }
    /// Substring der in <c>ToolComp.ClampNext</c> vorkommen muss (case-insensitive).
    [JsonPropertyName("match_clamp_next")] public string? MatchClampNext { get; set; }

    [JsonPropertyName("gtc_generic_class_id")] public string? GtcGenericClassId { get; set; }
    [JsonPropertyName("gtc_vendor_class_id")]  public string? GtcVendorClassId { get; set; }
    [JsonPropertyName("value_to_property")]    public Dictionary<string, string>? ValueToProperty { get; set; }
    [JsonPropertyName("static_properties")]    public Dictionary<string, object>? StaticProperties { get; set; }
    [JsonPropertyName("conditional_value_to_property")] public Dictionary<string, ConditionalProperty>? ConditionalValueToProperty { get; set; }
    [JsonPropertyName("connection_interfaces")] public List<ConnectionInterfaceTemplate>? ConnectionInterfaces { get; set; }
    [JsonPropertyName("oal_val")] public string? OalVal { get; set; }
    [JsonPropertyName("lf_val")]  public string? LfVal { get; set; }
    [JsonPropertyName("csw_val")] public string? CswVal { get; set; }
    [JsonPropertyName("dc_val")]  public string? DcVal { get; set; }
    [JsonPropertyName("pcs_from_stack")] public bool? PcsFromStack { get; set; }
}

/// Tool-Varianten innerhalb derselben Group:Sub, unterschieden via
/// <c>ToolComps.ClampMe</c>. Greift in <c>CatalogBuilder</c> nach den
/// Default-Werten aus <c>GroupMapping</c>.
public class ClampMeOverride
{
    /// Override für gtc_vendor_class_id (z.B. "MILSQI_MZYL10" statt "MILSQI_MFDA22").
    [JsonPropertyName("gtc_vendor_class_id")]
    public string? GtcVendorClassId { get; set; }

    /// Override für den machine-Connection-Code (z.B. "ZYL-10" statt "FDA22").
    [JsonPropertyName("machine_connection_code")]
    public string? MachineConnectionCode { get; set; }
}

public class ConnectionInterfaceTemplate
{
    [JsonPropertyName("side")]            public string Side { get; set; } = "machine";

    /// Statischer Connection-Code-Default (z.B. "HSK-A63"). Wird genutzt, wenn
    /// <see cref="FromDb"/> nicht gesetzt ist oder das DB-Feld leer ist.
    [JsonPropertyName("connection_code")] public string ConnectionCode { get; set; } = "";

    /// Datengetriebene Connection-Code-Quelle pro Komponente — erlaubt N
    /// verschiedene Schnittstellen innerhalb derselben Group:Sub ohne pro-Variante-
    /// Override. Akzeptiert "ClampMe" (= ToolComp.ClampMe, typisch Maschinenseite)
    /// und "ClampNext" (= ToolComp.ClampNext, typisch Werkstückseite). Ist ein
    /// Wert in der DB gepflegt, wird er — ggf. via <see cref="GroupMapping.ConnectionAliases"/>
    /// normalisiert — als Connection-Code emittiert. Ansonsten Fallback auf
    /// <see cref="ConnectionCode"/>.
    [JsonPropertyName("from_db")] public string? FromDb { get; set; }

    [JsonPropertyName("value_to_property")]
    public Dictionary<string, string> ValueToProperty { get; set; } = new();

    /// Connection-side constants, e.g. {"DCON":63,"LSC":50} for HSK-A63.
    [JsonPropertyName("static_properties")]
    public Dictionary<string, object>? StaticProperties { get; set; }
}

/// Regex-getriebener Bezeichnungs-Parser (siehe <see cref="GroupMapping.DesignationParser"/>).
public class DesignationParser
{
    /// Quelle des Strings: "designation" (= ToolComp.Description, Default) oder
    /// "id" (= ToolComp.Manufact_ID).
    [JsonPropertyName("source")] public string Source { get; set; } = "designation";

    /// .NET-Regex mit benannten Gruppen, gematcht gegen den Quell-String.
    [JsonPropertyName("pattern")] public string Pattern { get; set; } = "";

    /// Map Regex-Gruppenname → ISO-Property-Code(s) (';'-getrennt). Der gefangene
    /// (ggf. via <see cref="ValueMaps"/> uebersetzte) STRING wird emittiert.
    [JsonPropertyName("groups")] public Dictionary<string, string> Groups { get; set; } = new();

    /// Optionale Pro-Gruppe-Uebersetzung des gefangenen Tokens auf den emittierten
    /// Wert (z.B. {"shape":{"RG":"T"}}). Nicht gemappte Captures werden verbatim
    /// emittiert.
    [JsonPropertyName("value_maps")] public Dictionary<string, Dictionary<string, string>>? ValueMaps { get; set; }
}

public class ScopedPropertyTemplate
{
    [JsonPropertyName("code")]       public string Code { get; set; } = "";
    [JsonPropertyName("name_scope")] public string NameScope { get; set; } = "";
}

public class ConditionalProperty
{
    /// Property-Code wenn Val > 0 (z.B. "RE" für Eckenradius).
    [JsonPropertyName("positive")] public string? Positive { get; set; }
    /// Property-Code wenn Val < 0 (z.B. "CHW" für Fasen-Breite). Wert wird absolut emittiert.
    [JsonPropertyName("negative")] public string? Negative { get; set; }
}

/// Wrapper emitted into the catalog as `{ "value": <num>, "name_scope": "<scope>" }`.
/// Used so System.Text.Json gives the exact GTC-norm shape for KAPR-like properties.
public class ScopedValue
{
    [JsonPropertyName("value")]      public object? Value { get; set; }
    [JsonPropertyName("name_scope")] public string NameScope { get; set; } = "";
}

/// Wrapper emitted into the catalog as `{ "value": <v>, "class_bsu": "<bsu>" }`.
/// Forces a property under a specific PLIB class in the P21 (see
/// <see cref="GroupMapping.PropertyClasses"/>).
public class ClassedValue
{
    [JsonPropertyName("value")]         public object? Value { get; set; }
    [JsonPropertyName("class_bsu")]     public string ClassBsu { get; set; } = "";
    [JsonPropertyName("class_version")] public string? ClassVersion { get; set; }
}

public static class PropertyMappingLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static PropertyMappingFile Load(string path)
    {
        if (!File.Exists(path)) return new PropertyMappingFile();
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<PropertyMappingFile>(json, Options)
               ?? new PropertyMappingFile();
    }

    public static void Save(string path, PropertyMappingFile file)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, JsonSerializer.Serialize(file, Options));
    }

    /// Nur exakter Match "MGroup:SGroup" (kein Wildcard-Fallback).
    public static GroupMapping? FindExact(this PropertyMappingFile f, int? mGroup, int? sGroup)
    {
        if (mGroup is null) return null;
        return f.Groups.TryGetValue($"{mGroup}:{sGroup ?? 0}", out var exact) ? exact : null;
    }

    /// Nur Wildcard-Match "MGroup:*" (matcht jeden Sub-Group derselben Hauptgruppe).
    public static GroupMapping? FindWildcard(this PropertyMappingFile f, int? mGroup)
    {
        if (mGroup is null) return null;
        return f.Groups.TryGetValue($"{mGroup}:*", out var wc) ? wc : null;
    }

    public static GroupMapping? Find(this PropertyMappingFile f, int? mGroup, int? sGroup)
        // 1. Exakter Match "MGroup:SGroup". 2. Wildcard-Fallback "MGroup:*".
        => f.FindExact(mGroup, sGroup) ?? f.FindWildcard(mGroup);

    /// Mapping-Auflösung für eine Assembly-Komponente: bevorzugt einen EXAKTEN
    /// Treffer auf der maßgeblichen ToolComps-Gruppe der Komponente vor einem
    /// WILDCARD-Treffer auf der Assembly-seitigen ToolAsmComps-Gruppe. Behebt den
    /// Fall, dass ToolAsmComps eine weniger spezifische/veraltete Sub-Group führt
    /// (z.B. 1000:0), deren Wildcard (1000:*) sonst die echte exakte Komponenten-
    /// Klasse (z.B. 1000:12) verdeckt. Reihenfolge:
    ///   exact(child) → exact(comp) → wildcard(child) → wildcard(comp).
    /// Ist child==comp, verhält es sich identisch zu <see cref="Find"/>.
    public static GroupMapping? FindForComponent(this PropertyMappingFile f,
        int? childMGroup, int? childSGroup, int? compMGroup, int? compSGroup)
        => f.FindExact(childMGroup, childSGroup)
           ?? f.FindExact(compMGroup, compSGroup)
           ?? f.FindWildcard(childMGroup)
           ?? f.FindWildcard(compMGroup);

    /// Assembly-Mapping — EIN Eintrag, gilt für ALLE Assemblies.
    public static GroupMapping? FindAssembly(this PropertyMappingFile f) => f.AssemblyMapping;
}

/// Pure-function-Resolver fuer datengetriebene Connection-Codes und die
/// Sandvik-konforme Vendor-Class-ID-Komposition. Kein I/O, keine
/// externe Abhaengigkeit ausser dem Mapping-Modell — damit testbar
/// ohne DB-Setup.
public static class ConnectionResolver
{
    /// Liefert den Connection-Code fuer ein <see cref="ConnectionInterfaceTemplate"/>
    /// unter Beruecksichtigung der per-Komponente DB-Felder
    /// <c>ToolComp.ClampMe</c>/<c>ToolComp.ClampNext</c> und einer optionalen
    /// <see cref="GroupMapping.ConnectionAliases"/>-Normalisierung.
    /// Reihenfolge:
    ///  1. <see cref="ConnectionInterfaceTemplate.FromDb"/> = "ClampMe"|"ClampNext"
    ///     → DB-Wert (getrimmed). Leerer Wert faellt durch zu Schritt 2.
    ///  2. Static-Default <see cref="ConnectionInterfaceTemplate.ConnectionCode"/>.
    ///  3. <c>null</c> wenn beides leer.
    /// Aliases greifen NUR auf den DB-Pfad — Static-Defaults sind bereits
    /// vom Autor GTC-konform gepflegt.
    public static string? ResolveConnectionCode(
        ConnectionInterfaceTemplate iface,
        GroupMapping gm,
        string? clampMe,
        string? clampNext)
    {
        var raw = iface.FromDb switch
        {
            null => null,
            _ when string.Equals(iface.FromDb, "ClampMe",   System.StringComparison.OrdinalIgnoreCase) => clampMe?.Trim(),
            _ when string.Equals(iface.FromDb, "ClampNext", System.StringComparison.OrdinalIgnoreCase) => clampNext?.Trim(),
            _ => null,
        };
        if (!string.IsNullOrEmpty(raw))
        {
            if (gm.ConnectionAliases is not null
                && gm.ConnectionAliases.TryGetValue(raw, out var aliased)
                && !string.IsNullOrEmpty(aliased))
                return aliased;
            return raw;
        }
        return string.IsNullOrWhiteSpace(iface.ConnectionCode) ? null : iface.ConnectionCode;
    }

    /// Substituiert <c>{ClampMe}</c> / <c>{ClampNext}</c>-Platzhalter im
    /// Vendor-Class-ID-Template per Komponente. Reihenfolge:
    /// <list type="number">
    ///  <item>DB-Wert (<c>comp.ClampMe</c> bzw. <c>comp.ClampNext</c>) lesen
    ///        und trimmen.</item>
    ///  <item>Optional via <see cref="GroupMapping.ConnectionAliases"/>
    ///        normalisieren (z.B. <c>"PolyMill P20" → "POLY-P20"</c>).</item>
    ///  <item>Bindestriche entfernen (Sandvik-Konvention im Vendor-Token:
    ///        <c>"POLY-P20" → "POLYP20"</c>, <c>"HSK-A63" → "HSKA63"</c>).</item>
    /// </list>
    /// Beispiel: Template <c>"ADPRS_M{ClampMe}_W{ClampNext}"</c> mit
    /// <c>ClampMe="ZYLS16"</c> und Alias <c>"ZYLS16"→"ZYL-01"</c> sowie
    /// <c>ClampNext="HORN-V06"</c> liefert <c>"ADPRS_MZYL01_WHORNV06"</c>.
    /// Wenn ein DB-Feld leer ist, wird der Platzhalter durch den Leerstring
    /// ersetzt — der Aufrufer sollte dann ggf. fehlerhafte Vendor-IDs
    /// (z.B. doppelte Unterstriche) erkennen.
    /// Enthaelt das Template keine Platzhalter, wird es unveraendert
    /// zurueckgegeben (statisches Legacy-Verhalten).
    public static string ResolveVendorClassIdTemplate(string template, GroupMapping gm,
                                                      string? clampMe, string? clampNext)
    {
        if (!template.Contains('{')) return template;
        var machineToken   = SanitizeToken(clampMe,   gm.ConnectionAliases);
        var workpieceToken = SanitizeToken(clampNext, gm.ConnectionAliases);
        return template
            .Replace("{ClampMe}",   machineToken   ?? "")
            .Replace("{ClampNext}", workpieceToken ?? "");

        static string? SanitizeToken(string? raw, System.Collections.Generic.Dictionary<string, string>? aliases)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var s = raw.Trim();
            if (aliases is not null && aliases.TryGetValue(s, out var aliased)
                && !string.IsNullOrEmpty(aliased))
                s = aliased;
            return s.Replace("-", "");
        }
    }
}
