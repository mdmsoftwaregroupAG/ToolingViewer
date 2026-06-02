using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MdmTooling.Core.Util;
using MdmTooling.Data.Entities;
using MdmTooling.Gtc.Mapping;
using MdmTooling.Viewer.Rendering;

namespace MdmTooling.Viewer.Services;

/// Exportiert ein Pro-Look HTML-Datenblatt fuer eine EINZELNE Komponente
/// nach <c>%USERPROFILE%\OneDrive\Documents\MY MDM\TOOLING\COMPONENTS\&lt;safe-id&gt;\datasheet.html</c>.
///
/// Inhalt: Hero (CompId + Description), Iso-Render des Mesh (weisser
/// Hintergrund), Stammdaten + ISO-13399-Properties + optional Lookups
/// (Hersteller / Material / Kuehlung / Drehrichtung).
///
/// Architektur identisch zum <see cref="AssemblyHtmlExporter"/> — gleiche
/// Bausteine (<see cref="IThumbnailRenderer"/>, <see cref="PartFileResolver"/>,
/// <see cref="ComponentPropertyResolver"/>, <see cref="DatasheetStyles"/>).
public sealed class ComponentHtmlExporter
{
    public string ExportRoot { get; }

    public ComponentHtmlExporter()
    {
        ExportRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "OneDrive", "Documents", "MY MDM", "TOOLING", "COMPONENTS");
    }

    /// Erzeugt das Datenblatt. Liefert den absoluten HTML-Pfad zurueck.
    /// Render der 3D-Ansicht erfolgt synchron im UI-Thread vor dem ersten
    /// await — WPF-Visuals sind thread-affin.
    public async Task<string> ExportAsync(
        ToolComp comp,
        PropertyMappingFile? mapping,
        PartFileResolver resolver,
        BitmapSource? viewportSnapshot = null,
        IThumbnailRenderer? fallbackRenderer = null,
        IThumbnailRenderer? dxfRenderer = null,
        VendorLookup? vendor = null,
        MaterialLookup? material = null,
        CoolantLookup? coolant = null,
        CancellationToken ct = default)
    {
        var compId = (comp.Manufact_ID ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(compId))
            throw new InvalidOperationException("Komponente hat keine Manufact-ID.");

        var safe = FileNameSanitizer.Sanitize(compId);
        var dir  = Path.Combine(ExportRoot, safe);
        var imagesDir = Path.Combine(dir, "images");
        Directory.CreateDirectory(imagesDir);

        // 3D-Bild — Strategie analog Asm-Datenblatt:
        //   1) Live-Viewport-Snapshot bevorzugt (enthaelt Bemassung,
        //      Edge-Outlines im 96-DPI-Native-Look → keine fetten Edges)
        //   2) Fallback: Off-screen-Renderer aus PRT-Mesh (Iso, weiss,
        //      ohne Bemassung — wenn die Komponente nicht im Live-
        //      Viewport gerendert ist).
        // MUSS vor dem await stehen weil WPF-Visuals UI-Thread-affin sind.
        string? snap3D = null;
        var viewPath = Path.Combine(imagesDir, "view-3d.png");
        if (viewportSnapshot is not null && viewportSnapshot.SaveAsPng(viewPath))
        {
            snap3D = "images/view-3d.png";
        }
        else if (fallbackRenderer is not null)
        {
            var prt = resolver.FindMdmPrt(compId);
            if (prt is not null)
            {
                var opts = new ThumbnailRenderOptions(
                    Width: 1200, Height: 900,
                    Background: Colors.White,
                    View: RenderViewType.Top,
                    CompId: compId);
                var bmp = fallbackRenderer.Render(prt, opts);
                if (bmp is not null && bmp.SaveAsPng(viewPath))
                    snap3D = "images/view-3d.png";
            }
        }

        // DXF-Bild — Top-Down-Render der 2D-Zeichnung neben dem 3D-Bild.
        string? snapDxf = null;
        if (dxfRenderer is not null)
        {
            var dxf = resolver.FindDxf(compId);
            if (dxf is not null)
            {
                var opts = new ThumbnailRenderOptions(
                    Width: 1200, Height: 900,
                    Background: Colors.White,
                    View: RenderViewType.Top,
                    CompId: compId);
                var bmp = dxfRenderer.Render(dxf, opts);
                if (bmp is not null)
                {
                    var dxfPath = Path.Combine(imagesDir, "view-dxf.png");
                    if (bmp.SaveAsPng(dxfPath)) snapDxf = "images/view-dxf.png";
                }
            }
        }

        var html = BuildHtml(comp, mapping, snap3D, snapDxf, vendor, material, coolant);
        var htmlPath = Path.Combine(dir, "datasheet.html");
        await File.WriteAllTextAsync(htmlPath, html, new UTF8Encoding(false), ct);
        return htmlPath;
    }

    // ─── HTML-Template ──────────────────────────────────────────────────────

    private static string BuildHtml(
        ToolComp comp,
        PropertyMappingFile? mapping,
        string? snap3D,
        string? snapDxf,
        VendorLookup? vendor,
        MaterialLookup? material,
        CoolantLookup? coolant)
    {
        var compId = (comp.Manufact_ID ?? "").Trim();
        var description = (comp.Design ?? "").Trim();
        var generated = DateTime.Now.ToString("dd.MM.yyyy HH:mm");

        var sb = new StringBuilder();
        sb.Append(DatasheetStyles.HtmlHead(compId));

        // Hero
        sb.Append("<header class=\"hero\"><div class=\"hero-text\">");
        sb.Append("<div class=\"eyebrow\">MDM Tooling Komponente</div>");
        sb.Append($"<h1>{Esc(compId)}</h1>");
        if (!string.IsNullOrWhiteSpace(description))
            sb.Append($"<p class=\"subtitle\">{Esc(description)}</p>");
        sb.Append($"<p class=\"meta\">Generiert am {generated}</p>");
        sb.Append("</div></header>");

        // 3D + DXF — die .visuals-Section ist auto-fit Grid (siehe
        // DatasheetStyles.Css), beide Bilder landen automatisch
        // nebeneinander wenn Platz da ist.
        if (snap3D is not null || snapDxf is not null)
        {
            sb.Append("<section class=\"visuals\">");
            if (snap3D is not null)
                sb.Append($"<figure><img src=\"{snap3D}\" alt=\"3D-Ansicht\"/><figcaption>3D-Ansicht</figcaption></figure>");
            if (snapDxf is not null)
                sb.Append($"<figure><img src=\"{snapDxf}\" alt=\"DXF-Zeichnung\"/><figcaption>DXF-Zeichnung</figcaption></figure>");
            sb.Append("</section>");
        }

        // Stammdaten — gleiche Felder wie Stammdaten-Tab in der Bibliothek.
        sb.Append("<section class=\"card\"><h2>Stammdaten</h2><dl class=\"kv-grid\">");
        AppendKv(sb, "Manufact-ID",         compId);
        AppendKv(sb, "Design",              description);
        AppendKv(sb, "KeyWord",             comp.KeyWord?.Trim());
        AppendKv(sb, "Gewicht",             comp.Weight is { } w ? $"{w.ToString("0.###", CultureInfo.InvariantCulture)} kg" : null);
        AppendKv(sb, "Gruppe",              $"{comp.GroupId}/{comp.SubGroup}");
        AppendKv(sb, "Status",              comp.Status.ToString());
        AppendKv(sb, "ClampMe",             comp.ClampMe?.Trim());
        AppendKv(sb, "ClampNext",           comp.ClampNext?.Trim());
        AppendKv(sb, "Hersteller",          ResolveVendor(vendor, comp.Manuf_Code));
        AppendKv(sb, "Material",            ResolveMaterial(material, comp.CutMaterial));
        AppendKv(sb, "Kühlung",             ResolveCoolant(coolant, comp.Coolant));
        AppendKv(sb, "Drehrichtung",        ResolveDirection(comp.Direction));
        AppendKv(sb, "ERP-Nr",              comp.User1?.Trim());
        AppendKv(sb, "Artikel-Nr Hersteller", comp.User4?.Trim());
        sb.Append("</dl></section>");

        // ISO-13399 Properties
        var gm = mapping?.Find(comp.GroupId, comp.SubGroup);
        if (gm is not null)
        {
            var codes = ComponentPropertyResolver.EnumerateMappedCodes(gm)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (codes.Count > 0)
            {
                sb.Append("<section class=\"card\"><h2>ISO-13399 Properties</h2>");
                sb.Append("<table class=\"data-table compact\">");
                sb.Append("<thead><tr><th>Property</th><th>Code</th><th class=\"num\">Wert</th></tr></thead><tbody>");
                foreach (var code in codes)
                {
                    var val = ComponentPropertyResolver.GetPropertyValue(comp, gm, code);
                    if (!val.HasValue) continue;
                    var label = PropertyLabels.GetGerman(code);
                    sb.Append("<tr>");
                    sb.Append($"<td>{Esc(label)}</td>");
                    sb.Append($"<td class=\"mono\">{Esc(code)}</td>");
                    sb.Append($"<td class=\"num\">{val.Value.ToString("0.###", CultureInfo.InvariantCulture)}</td>");
                    sb.Append("</tr>");
                }
                sb.Append("</tbody></table>");
                if (!string.IsNullOrWhiteSpace(gm.GtcGenericClassId))
                    sb.Append($"<p class=\"meta\" style=\"margin-top:12px;color:var(--text-muted);\">GTC Generic Class: <code>{Esc(gm.GtcGenericClassId)}</code> · Tool-Type: <code>{Esc(gm.ToolType ?? "")}</code></p>");
                sb.Append("</section>");
            }
        }

        sb.Append("<footer><p>MDM Tooling Viewer · ");
        sb.Append(generated);
        sb.Append("</p></footer>");
        sb.Append("</body></html>");
        return sb.ToString();
    }

    // ─── Helpers ────────────────────────────────────────────────────────────

    private static string Esc(string? s) => System.Net.WebUtility.HtmlEncode(s ?? "");

    private static void AppendKv(StringBuilder sb, string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        sb.Append($"<dt>{Esc(label)}</dt><dd>{Esc(value)}</dd>");
    }

    private static string? ResolveVendor(VendorLookup? lookup, int manufCode)
    {
        if (lookup is null) return null;
        return lookup.GetName(manufCode);
    }

    private static string? ResolveMaterial(MaterialLookup? lookup, int? id)
    {
        if (lookup is null || id is null || id == 0) return null;
        return lookup.GetName(id.Value);
    }

    private static string? ResolveCoolant(CoolantLookup? lookup, short? id)
    {
        if (lookup is null || id is null || id == 0) return null;
        return lookup.GetName(id.Value);
    }

    private static string? ResolveDirection(short? direction) => direction switch
    {
        null or 0 => "Rechts (CW)",
        1         => "Links (CCW)",
        _         => $"({direction})",
    };
}

/// Minimal-Lookups die der Exporter optional nimmt — die App hat eigene
/// Service-Klassen (LookupOptionsService.Vendor/Material/Coolant), aber
/// der Exporter soll davon entkoppelt sein. Konsumenten konvertieren
/// oder uebergeben null wenn die Lookups nicht zur Verfuegung stehen.
public sealed record VendorLookup(IReadOnlyDictionary<int, string> ByCode)
{
    public string? GetName(int code) =>
        ByCode.TryGetValue(code, out var n) ? n : null;
}

public sealed record MaterialLookup(IReadOnlyDictionary<int, string> ById)
{
    public string? GetName(int id) =>
        ById.TryGetValue(id, out var n) ? n : null;
}

public sealed record CoolantLookup(IReadOnlyDictionary<short, string> ById)
{
    public string? GetName(short id) =>
        ById.TryGetValue(id, out var n) ? n : null;
}
