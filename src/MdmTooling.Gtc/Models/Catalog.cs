using System.Text.Json.Serialization;

namespace MdmTooling.Gtc.Models;

public class Catalog
{
    [JsonPropertyName("schema_version")] public string SchemaVersion { get; set; } = "1.0.0";
    [JsonPropertyName("vendor")]         public Vendor Vendor { get; set; } = new();
    [JsonPropertyName("package")]        public Package Package { get; set; } = new();
    [JsonPropertyName("products")]       public List<Product> Products { get; set; } = new();
    [JsonPropertyName("subsets")]        public List<Subset> Subsets { get; set; } = new();
}

public class Vendor
{
    [JsonPropertyName("name")]            public string Name { get; set; } = "mdm software group AG";
    [JsonPropertyName("acronym")]         public string Acronym { get; set; } = "SV";
    [JsonPropertyName("website")]         public string Website { get; set; } = "www.mdmtooling.com";
    [JsonPropertyName("system_version")]  public string SystemVersion { get; set; } = "2.0";
    [JsonPropertyName("brands")]          public List<object> Brands { get; set; } = new();
}

public class Package
{
    [JsonPropertyName("id")]                    public string Id { get; set; } = "";
    [JsonPropertyName("gtc_generic_versions")]  public List<string> GtcGenericVersions { get; set; } = new() { "1.7" };
    [JsonPropertyName("plib_version")]          public string PlibVersion { get; set; } = "0112/1///13399__002";
    [JsonPropertyName("creation_date")]         public string CreationDate { get; set; } = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
    [JsonPropertyName("descriptions")]          public List<Description> Descriptions { get; set; } = new();
}

public class Description
{
    [JsonPropertyName("language")]       public string Language { get; set; } = "eng";
    [JsonPropertyName("short")]          public string Short { get; set; } = "";
    [JsonPropertyName("disclaimer_url")] public string? DisclaimerUrl { get; set; }
}

public class Product
{
    [JsonPropertyName("product_id")]           public string ProductId { get; set; } = "";
    [JsonPropertyName("order_code")]           public string? OrderCode { get; set; }
    [JsonPropertyName("designation")]          public string? Designation { get; set; }
    /// GO2cam/Mastercam „specific number" — die Maschinen-/CAM-Werkzeugnummer
    /// (MDM Tool_NcLists.T_NO für die gewählte MDM-OP). Der native Converter
    /// emittiert daraus ein ALIAS_IDENTIFICATION mit Label „GO2SpecificNumber".
    /// null/leer → kein Alias (z.B. Export ohne OP-Kontext).
    [JsonPropertyName("specific_number")]      public string? SpecificNumber { get; set; }
    /// Hersteller-Name pro Produkt (entspricht Sandvik p21 ORGANIZATION mit
    /// Rolle „id owner"). Wird aus ToolVendor.VendorName via Manuf_Code aufgeloest.
    [JsonPropertyName("manufacturer")]         public string? Manufacturer { get; set; }
    [JsonPropertyName("gtc_generic_class_id")] public string? GtcGenericClassId { get; set; }
    [JsonPropertyName("gtc_vendor_class_id")]  public string? GtcVendorClassId { get; set; }
    [JsonPropertyName("generic_version")]      public string GenericVersion { get; set; } = "1.7";
    [JsonPropertyName("tool_type")]            public string ToolType { get; set; } = "tool_item";
    [JsonPropertyName("unit_system")]          public string UnitSystem { get; set; } = "metric";

    [JsonPropertyName("properties")]
    public Dictionary<string, object> Properties { get; set; } = new();

    [JsonPropertyName("connection_interfaces")]
    public List<ConnectionInterface>? ConnectionInterfaces { get; set; }

    [JsonPropertyName("assembly_children")]
    public List<AssemblyChild>? AssemblyChildren { get; set; }

    [JsonPropertyName("documents")]
    public Documents? Documents { get; set; }

    [JsonPropertyName("axis_placements")]
    public AxisPlacements? AxisPlacements { get; set; }

    [JsonPropertyName("effectivity")]
    public Effectivity? Effectivity { get; set; }
}

/// ISO 13399 axis reference frames embedded in (or rewritten into) the
/// product STEP file. PCS = product origin, MCS = machine-side connection,
/// CSW = cutting/working tip (tool products only).
/// All vectors are in the product's local CSY, with Z along the tool axis
/// (machine side = +Z, cutting tip = -Z) per GTC norm.
public class AxisPlacements
{
    [JsonPropertyName("PCS")] public AxisOrigin? Pcs { get; set; }
    [JsonPropertyName("MCS")] public AxisOrigin? Mcs { get; set; }
    [JsonPropertyName("CSW")] public AxisOrigin? Csw { get; set; }
}

public class AxisOrigin
{
    [JsonPropertyName("origin")] public double[] Origin { get; set; } = new double[3];
    [JsonPropertyName("axis_z")] public double[]? AxisZ { get; set; }
    [JsonPropertyName("axis_x")] public double[]? AxisX { get; set; }
}

public class ConnectionInterface
{
    [JsonPropertyName("side")]            public string Side { get; set; } = "machine";
    [JsonPropertyName("connection_code")] public string ConnectionCode { get; set; } = "";
    [JsonPropertyName("properties")]      public Dictionary<string, object> Properties { get; set; } = new();
}

public class AssemblyChild
{
    [JsonPropertyName("product_id")]            public string ProductId { get; set; } = "";
    [JsonPropertyName("reference_designator")]  public string ReferenceDesignator { get; set; } = "1";
}

public class Documents
{
    [JsonPropertyName("detailed_3d_model")] public string? Detailed3dModel { get; set; }
    [JsonPropertyName("basic_3d_model")]    public string? Basic3dModel { get; set; }
    [JsonPropertyName("picture")]           public string? Picture { get; set; }
    [JsonPropertyName("drawing_2d")]        public string? Drawing2d { get; set; }
}

public class Effectivity
{
    [JsonPropertyName("start_date")] public string StartDate { get; set; } = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
}

public class Subset
{
    [JsonPropertyName("id")]          public string Id { get; set; } = "";
    [JsonPropertyName("name")]        public Dictionary<string, string> Name { get; set; } = new();
    [JsonPropertyName("product_ids")] public List<string> ProductIds { get; set; } = new();
}
