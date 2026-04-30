using System.Text.Json;
using System.Text.Json.Serialization;

namespace MdmTooling.Gtc.Mapping;

/// Reads plib_property_registry.json (the ISO-13399 / PLIB property dictionary).
/// Used by the Mapping-Editor GUI to populate dropdowns of valid property codes.
public class PlibRegistry
{
    [JsonPropertyName("version")]          public string? Version { get; set; }
    [JsonPropertyName("source")]           public string? Source { get; set; }
    [JsonPropertyName("plib_version")]     public string? PlibVersion { get; set; }
    [JsonPropertyName("total_properties")] public int TotalProperties { get; set; }

    [JsonPropertyName("properties")]
    public List<PlibProperty> Properties { get; set; } = new();

    public Dictionary<string, PlibProperty> ByCode()
        => Properties.ToDictionary(p => p.Code, StringComparer.OrdinalIgnoreCase);
}

public class PlibProperty
{
    [JsonPropertyName("code")]        public string Code { get; set; } = "";
    [JsonPropertyName("name")]        public string? Name { get; set; }
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("type")]        public string? Type { get; set; }
    [JsonPropertyName("unit")]        public string? Unit { get; set; }
    [JsonPropertyName("format")]      public string? Format { get; set; }
    [JsonPropertyName("enum_values")] public Dictionary<string, string>? EnumValues { get; set; }

    public override string ToString()
        => string.IsNullOrEmpty(Name) ? Code : $"{Code} — {Name}";
}

public static class PlibRegistryLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static PlibRegistry Load(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"PLIB registry not found: {path}");
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<PlibRegistry>(json, Options)
               ?? new PlibRegistry();
    }
}
