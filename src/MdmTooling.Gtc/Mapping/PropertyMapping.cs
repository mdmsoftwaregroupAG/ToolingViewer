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

    /// "tool_item" | "adaptive_item" | "assembly"
    [JsonPropertyName("tool_type")] public string ToolType { get; set; } = "tool_item";

    /// Map from "Val1".."Val25" to ISO-13399 property symbol (e.g. "DC", "OAL", "KAPR").
    [JsonPropertyName("value_to_property")]
    public Dictionary<string, string> ValueToProperty { get; set; } = new();

    /// Constant properties per group, e.g. {"BMC":"S","HAND":"R","DPC":"1"}.
    /// Values may be string, int, or float — emitted verbatim into the product JSON.
    [JsonPropertyName("static_properties")]
    public Dictionary<string, object>? StaticProperties { get; set; }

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

    public static GroupMapping? Find(this PropertyMappingFile f, int? mGroup, int? sGroup)
    {
        if (mGroup is null) return null;
        // 1. Exakter Match: "MGroup:SGroup"
        var exactKey = $"{mGroup}:{sGroup ?? 0}";
        if (f.Groups.TryGetValue(exactKey, out var exact)) return exact;
        // 2. Wildcard-Fallback: "MGroup:*" matcht jeden Sub-Group derselben Hauptgruppe.
        //    Damit kann man "alle 130er gleich behandeln" ohne 130:0, 130:1, 130:2,...
        //    einzeln zu pflegen.
        var wildcardKey = $"{mGroup}:*";
        if (f.Groups.TryGetValue(wildcardKey, out var wc)) return wc;
        return null;
    }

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
