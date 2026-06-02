using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MdmTooling.Core.Util;
using MdmTooling.Gtc.Mapping;
using MdmTooling.Viewer.Rendering;
using MdmTooling.Viewer.ViewModels;

namespace MdmTooling.Viewer.Services;

/// Exportiert ein Pro-Look HTML-Datenblatt fuer eine Baugruppe nach
/// <c>%USERPROFILE%\OneDrive\Documents\MY MDM\TOOLING\&lt;asm-id&gt;\datasheet.html</c>.
/// Inhalt: 3D-Snapshot (vom Helix-Viewport), Thumbnail, Stammdaten,
/// Geometrie-Werte, Komponenten-Tabelle. Die Bilder landen im
/// <c>images/</c>-Subordner und werden relativ referenziert — der
/// Datenblatt-Folder ist 1:1 portierbar (z.B. fuer E-Mail oder Cloud-Sync).
public sealed class AssemblyHtmlExporter
{
    /// Root-Verzeichnis der HTML-Exporte. Default OneDrive\Documents,
    /// damit die Datenblaetter automatisch synchronisiert werden.
    public string ExportRoot { get; }

    public AssemblyHtmlExporter()
    {
        ExportRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "OneDrive", "Documents", "MY MDM", "TOOLING");
    }

    /// Erzeugt das Datenblatt fuer die aktuell in <paramref name="detail"/>
    /// geladene Asm. <paramref name="viewportSnapshot"/> ist optional —
    /// wenn nicht null, wird das Bild als 3D-Ansicht beigelegt. Liefert den
    /// absoluten HTML-Pfad zurueck.
    public async Task<string> ExportAsync(
        AssemblyDetailVm detail,
        BitmapSource? viewportSnapshot,
        PropertyMappingFile? mapping = null,
        PartFileResolver? resolver = null,
        IThumbnailRenderer? componentRenderer = null,
        string? toolNumber = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(detail.SelectedManufactId))
            throw new InvalidOperationException("Keine Baugruppe selektiert.");

        var asmId    = detail.SelectedManufactId!;
        var safeStem = FileNameSanitizer.Sanitize(asmId);
        var dir      = Path.Combine(ExportRoot, safeStem);
        var imagesDir= Path.Combine(dir, "images");
        Directory.CreateDirectory(imagesDir);

        // 3D-Snapshot persistieren wenn vom Caller angeliefert.
        string? snap3D = null;
        if (viewportSnapshot is not null)
        {
            try
            {
                var path = Path.Combine(imagesDir, "view-3d.png");
                viewportSnapshot.SaveAsPng(path);
                snap3D = "images/view-3d.png";
            }
            catch { /* best-effort */ }
        }

        // Komponenten-Bilder: pro eindeutiger CompId einmal rendern.
        // Bevorzugt: 3D-Render aus PRT via IThumbnailRenderer (Iso, weisser
        // Hintergrund). Fallback: vorhandene BMP_*.png aus PictureDir.
        // Render passiert vor dem await — WPF-Visuals sind UI-Thread-affin.
        var compImageMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (resolver is not null)
        {
            var compsDir = Path.Combine(imagesDir, "comps");
            Directory.CreateDirectory(compsDir);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var child in detail.Children)
            {
                var cid = child.CompId?.Trim();
                if (string.IsNullOrEmpty(cid) || !seen.Add(cid)) continue;

                var safe = FileNameSanitizer.Sanitize(cid);

                // 1) Bevorzugt: live-Render aus dem PRT-Mesh
                if (componentRenderer is not null)
                {
                    var prt = resolver.FindMdmPrt(cid);
                    if (prt is not null)
                    {
                        var opts = new ThumbnailRenderOptions(
                            Width: 1200, Height: 900,
                            Background: Colors.White,
                            View: RenderViewType.Iso,
                            CompId: cid);
                        var bmp = componentRenderer.Render(prt, opts);
                        if (bmp is not null)
                        {
                            var dest = Path.Combine(compsDir, safe + ".png");
                            if (bmp.SaveAsPng(dest))
                            {
                                compImageMap[cid] = $"images/comps/{Path.GetFileName(dest)}";
                                continue;
                            }
                        }
                    }
                }

                // 2) Fallback: vorhandene BMP_*.png aus PictureDir kopieren
                var src = resolver.FindComponentBitmap(cid);
                if (src is null) continue;
                try
                {
                    var ext  = Path.GetExtension(src);
                    var dest = Path.Combine(compsDir, safe + ext);
                    File.Copy(src, dest, overwrite: true);
                    compImageMap[cid] = $"images/comps/{Path.GetFileName(dest)}";
                }
                catch { /* best-effort */ }
            }
        }

        var html = BuildHtml(detail, snap3D, mapping, compImageMap, toolNumber);
        var htmlPath = Path.Combine(dir, "datasheet.html");
        await File.WriteAllTextAsync(htmlPath, html, new UTF8Encoding(false), ct);
        return htmlPath;
    }

    /// Reihenfolge + Anzeige-Labels fuer die Komponenten-Property-Tabelle.
    /// Die wichtigsten Geometrie-Werte zuerst — Codes die fuer eine Komponente
    /// nicht gepflegt sind, werden als leere Zelle dargestellt.
    private static readonly (string Code, string Label, string Unit)[] _summaryProps =
    {
        ("DC",   "Ø DC",     "mm"),
        ("DCX",  "Ø DCX",    "mm"),
        ("DCON", "Ø DCON",   "mm"),
        ("APMX", "APMX",     "mm"),
        ("LU",   "LU",       "mm"),
        ("LF",   "LF",       "mm"),
        ("OAL",  "OAL",      "mm"),
        ("ZEFP", "Z",        ""),
        ("RE",   "RE",       "mm"),
    };

    /// Alle weiteren ISO-Codes (alphabetisch) die NICHT in der Summary-Tabelle
    /// stehen, kommen in die Detail-Card pro Komponente.
    private static readonly HashSet<string> _summaryCodeSet =
        new(_summaryProps.Select(p => p.Code), StringComparer.OrdinalIgnoreCase);

    // ─── HTML-Template ──────────────────────────────────────────────────────

    private static string BuildHtml(AssemblyDetailVm d, string? snap3D,
        PropertyMappingFile? mapping, IReadOnlyDictionary<string, string>? compImages = null,
        string? toolNumber = null)
    {
        var asmId   = Esc(d.SelectedManufactId ?? "");
        var title   = Esc(d.Title);
        var info    = Esc(d.Info);
        var step    = Esc(d.StepCoverage);
        var generated = DateTime.Now.ToString("dd.MM.yyyy HH:mm");

        var sb = new StringBuilder();
        sb.Append(DatasheetStyles.HtmlHead(asmId));

        // Hero — bei CAM-Datenblatt ist der Title "T<n> - <Description>"
        // (Werkzeug-Identifikation aus dem CAM-Programm), die Asm-ID
        // wandert in den Subtitle. Ohne T-Nr (Bibliothek-Aufruf) bleibt
        // die Asm-ID als Title.
        // d.Title hat das Format "{asmId} — {description}" (siehe
        // AssemblyDetailVm.Load); wir extrahieren die Description-Halfte
        // damit der CAM-Title sauber ohne ID-Doppelung wird.
        var titleParts = d.Title.Split(" — ", 2);
        var description = titleParts.Length > 1 ? titleParts[1] : d.Title;
        var heroTitle = string.IsNullOrWhiteSpace(toolNumber)
            ? Esc(asmId)
            : $"T{Esc(toolNumber)} - {Esc(description)}";
        var heroSubtitle = string.IsNullOrWhiteSpace(toolNumber) ? title : Esc(asmId);

        sb.Append("<header class=\"hero\">");
        sb.Append("<div class=\"hero-text\">");
        sb.Append("<div class=\"eyebrow\">MDM Tooling Datenblatt</div>");
        sb.Append($"<h1>{heroTitle}</h1>");
        sb.Append($"<p class=\"subtitle\">{heroSubtitle}</p>");
        if (!string.IsNullOrWhiteSpace(toolNumber))
            sb.Append($"<div class=\"tno\">T-Nr {Esc(toolNumber)}</div>");
        sb.Append($"<p class=\"meta\">Generiert am {generated}</p>");
        sb.Append("</div>");
        sb.Append("</header>");

        // 3D-Snapshot der Baugruppe
        if (snap3D is not null)
        {
            sb.Append("<section class=\"visuals\">");
            sb.Append($"<figure><img src=\"{snap3D}\" alt=\"3D-Ansicht\"/><figcaption>3D-Ansicht</figcaption></figure>");
            sb.Append("</section>");
        }

        // Stammdaten — Hero-Infos zusaetzlich als strukturierte
        // Schluessel/Wert-Liste (Asm-ID, T-Nr, Beschreibung, Generated)
        // plus den freitext-Info-Block aus der VM (Mesh-Counts, etc.).
        sb.Append("<section class=\"card\"><h2>Stammdaten</h2><dl class=\"kv-grid\">");
        AppendKv(sb, "Baugruppe",    d.SelectedManufactId);
        if (!string.IsNullOrWhiteSpace(toolNumber))
            AppendKv(sb, "T-Nr",     toolNumber);
        AppendKv(sb, "Beschreibung", description);
        AppendKv(sb, "Generiert am", generated);
        sb.Append("</dl>");
        if (!string.IsNullOrWhiteSpace(info))
            sb.Append($"<pre class=\"plain\" style=\"margin-top:14px;\">{info}</pre>");
        sb.Append("</section>");

        // STEP-Coverage
        if (!string.IsNullOrWhiteSpace(step))
        {
            sb.Append($"<section class=\"card\"><h2>STEP-Verfügbarkeit</h2><p class=\"plain\">{step}</p></section>");
        }

        // Komponenten-Übersichtstabelle mit Standard-Properties
        if (d.Children.Count > 0)
        {
            sb.Append("<section class=\"card\"><h2>Komponenten — Übersicht</h2>");
            sb.Append("<table class=\"data-table compact\">");
            sb.Append("<thead><tr>");
            sb.Append("<th>Pos</th><th>Komponenten-ID</th><th>Beschreibung</th><th>Gruppe</th>");
            foreach (var p in _summaryProps)
                sb.Append($"<th class=\"num\">{Esc(p.Label)}</th>");
            sb.Append("<th>STEP</th><th>Mesh</th><th>DXF</th>");
            sb.Append("</tr></thead><tbody>");
            foreach (var c in d.Children.OrderBy(x => x.PosIndex))
            {
                var grp = $"{c.GroupNo}/{c.SubGroup}";
                var gm  = ResolveGm(mapping, c.GroupNo, c.SubGroup);
                sb.Append("<tr>");
                sb.Append($"<td class=\"num\">{c.PosIndex}</td>");
                sb.Append($"<td class=\"mono\">{Esc(c.CompId)}</td>");
                sb.Append($"<td>{Esc(c.Description ?? "")}</td>");
                sb.Append($"<td class=\"mono\">{Esc(grp)}</td>");
                foreach (var p in _summaryProps)
                {
                    var val = c.ToolComp is null
                        ? null
                        : ComponentPropertyResolver.GetPropertyValue(c.ToolComp, gm, p.Code);
                    sb.Append($"<td class=\"num\">{(val.HasValue ? val.Value.ToString("0.##", CultureInfo.InvariantCulture) : "—")}</td>");
                }
                sb.Append($"<td class=\"badge {(c.HasStep ? "ok" : "miss")}\">{(c.HasStep ? "✓" : "—")}</td>");
                sb.Append($"<td class=\"badge {(c.HasMesh ? "ok" : "miss")}\">{(c.HasMesh ? "✓" : "—")}</td>");
                sb.Append($"<td class=\"badge {(c.HasDxf  ? "ok" : "miss")}\">{(c.HasDxf  ? "✓" : "—")}</td>");
                sb.Append("</tr>");
            }
            sb.Append("</tbody></table></section>");

            // Detail-Cards pro Komponente: ALLE ISO-Properties + Stammdaten.
            sb.Append("<section class=\"card\"><h2>Komponenten — Detail</h2>");
            sb.Append("<div class=\"comp-grid\">");
            foreach (var c in d.Children.OrderBy(x => x.PosIndex))
            {
                var gm = ResolveGm(mapping, c.GroupNo, c.SubGroup);
                sb.Append("<article class=\"comp-card\">");
                sb.Append("<header>");
                sb.Append($"<div class=\"comp-pos\">Pos {c.PosIndex}</div>");
                sb.Append($"<div class=\"comp-id\">{Esc(c.CompId)}</div>");
                sb.Append($"<div class=\"comp-desc\">{Esc(c.Description ?? "")}</div>");
                sb.Append("</header>");

                // Komponenten-Bild (BMP_<id>.png aus PictureDir, falls vorhanden).
                if (compImages is not null && compImages.TryGetValue(c.CompId ?? "", out var img))
                {
                    sb.Append($"<figure class=\"comp-img\"><img src=\"{img}\" alt=\"{Esc(c.CompId)}\"/></figure>");
                }

                // Stammdaten
                if (c.ToolComp is { } comp)
                {
                    sb.Append("<dl class=\"comp-data\">");
                    AppendDt(sb, "Manufact-ID",  comp.Manufact_ID?.Trim());
                    AppendDt(sb, "Design",       comp.Design?.Trim());
                    AppendDt(sb, "KeyWord",      comp.KeyWord?.Trim());
                    AppendDt(sb, "Gewicht",      comp.Weight?.ToString("0.###", CultureInfo.InvariantCulture) is { } w ? $"{w} kg" : null);
                    AppendDt(sb, "ClampMe",      comp.ClampMe?.Trim());
                    AppendDt(sb, "ClampNext",    comp.ClampNext?.Trim());
                    AppendDt(sb, "Gruppe",       $"{comp.GroupId}/{comp.SubGroup}");
                    sb.Append("</dl>");
                }

                // ISO-Properties (alle aus dem Mapping) — 3-Spalten-Tabelle
                // analog Komponenten-Datenblatt: Property | Code | Wert.
                if (gm is not null && c.ToolComp is { } cc)
                {
                    var codes = ComponentPropertyResolver.EnumerateMappedCodes(gm)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    if (codes.Count > 0)
                    {
                        sb.Append("<h3>ISO-13399 Properties</h3>");
                        sb.Append("<table class=\"data-table compact\">");
                        sb.Append("<thead><tr><th>Property</th><th>Code</th><th class=\"num\">Wert</th></tr></thead><tbody>");
                        foreach (var code in codes)
                        {
                            var val = ComponentPropertyResolver.GetPropertyValue(cc, gm, code);
                            if (!val.HasValue) continue;
                            var label = PropertyLabels.GetGerman(code);
                            sb.Append("<tr>");
                            sb.Append($"<td>{Esc(label)}</td>");
                            sb.Append($"<td class=\"mono\">{Esc(code)}</td>");
                            sb.Append($"<td class=\"num\">{val.Value.ToString("0.###", CultureInfo.InvariantCulture)}</td>");
                            sb.Append("</tr>");
                        }
                        sb.Append("</tbody></table>");
                    }
                }
                sb.Append("</article>");
            }
            sb.Append("</div></section>");
        }

        sb.Append("<footer><p>MDM Tooling Viewer · ");
        sb.Append(generated);
        sb.Append("</p></footer>");
        sb.Append("</body></html>");
        return sb.ToString();
    }

    private static string Esc(string? s) =>
        System.Net.WebUtility.HtmlEncode(s ?? "");

    private static void AppendDt(StringBuilder sb, string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        sb.Append($"<dt>{Esc(label)}</dt><dd>{Esc(value)}</dd>");
    }

    /// Wie <see cref="AppendDt"/> — fuer die kv-grid-Section, gleicher
    /// Markup-Code aber semantisch unterschiedliche Quelle (Hero-Wieder-
    /// holung vs. Komponenten-Stammdaten).
    private static void AppendKv(StringBuilder sb, string label, string? value)
        => AppendDt(sb, label, value);

    private static GroupMapping? ResolveGm(PropertyMappingFile? mapping, int? groupId, int? subGroup)
    {
        if (mapping is null || groupId is null) return null;
        return mapping.Find(groupId, subGroup);
    }
}
