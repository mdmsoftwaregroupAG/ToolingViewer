namespace MdmTooling.Viewer.Services;

/// Gemeinsame Styles + HTML-Head fuer alle Datenblatt-Exporter
/// (Assembly, Component, CAM-Werkzeug). Eine zentrale Stelle — kein
/// Style-Drift zwischen verschiedenen Datenblatt-Typen.
internal static class DatasheetStyles
{
    /// CSS-Block fuer den &lt;head&gt;. Pro-Look (Card-basiert, Hero-Gradient,
    /// kompakte Datentabellen) — wird von <see cref="HtmlHead"/> in das
    /// &lt;style&gt;-Element eingebettet.
    public const string Css = """
:root {
  --bg: #FAFBFC;
  --card-bg: #FFFFFF;
  --border: #E1E5EA;
  --text: #1A1F25;
  --text-muted: #5A6675;
  --text-faint: #8A95A3;
  --accent: #0073B7;
  --accent-soft: #E6F0F9;
  --row-alt: #F8FAFC;
  --shadow: 0 1px 3px rgba(0,0,0,.04), 0 4px 12px rgba(0,0,0,.04);
  font-feature-settings: "tnum" 1;
}
* { box-sizing: border-box; }
html, body { margin: 0; padding: 0; }
body {
  font-family: "Segoe UI", -apple-system, BlinkMacSystemFont, "Inter", sans-serif;
  background: var(--bg);
  color: var(--text);
  line-height: 1.5;
  font-size: 14px;
  padding: 32px 32px 96px;
  max-width: 1200px;
  margin: 0 auto;
}
.hero {
  background: linear-gradient(135deg, var(--accent) 0%, #004F80 100%);
  color: #fff;
  padding: 32px 36px;
  border-radius: 8px;
  margin-bottom: 24px;
  box-shadow: var(--shadow);
}
.eyebrow { font-size: 11px; letter-spacing: .12em; text-transform: uppercase; opacity: .8; }
.hero h1 { font-size: 28px; margin: 6px 0 4px; font-weight: 600; letter-spacing: -.01em; }
.hero .tno { display: inline-block; margin-top: 6px; padding: 4px 10px; background: rgba(255,255,255,.18); border-radius: 4px; font-family: "Consolas", monospace; font-size: 13px; letter-spacing: .04em; }
.subtitle { margin: 0; opacity: .92; font-size: 16px; }
.meta { margin: 8px 0 0; font-size: 11px; opacity: .7; }
.visuals {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(380px, 1fr));
  gap: 16px;
  margin-bottom: 24px;
}
.visuals figure {
  margin: 0;
  background: var(--card-bg);
  border: 1px solid var(--border);
  border-radius: 6px;
  overflow: hidden;
  box-shadow: var(--shadow);
}
.visuals img { width: 100%; display: block; aspect-ratio: 16/9; object-fit: contain; background: #fff; }
.visuals figcaption { padding: 8px 12px; font-size: 11px; color: var(--text-muted); text-transform: uppercase; letter-spacing: .08em; }
.card {
  background: var(--card-bg);
  border: 1px solid var(--border);
  border-radius: 6px;
  padding: 18px 24px 22px;
  margin-bottom: 16px;
  box-shadow: var(--shadow);
}
.card h2 {
  font-size: 11px;
  font-weight: 600;
  letter-spacing: .12em;
  text-transform: uppercase;
  color: var(--text-muted);
  margin: 0 0 14px;
  padding-bottom: 8px;
  border-bottom: 1px solid var(--border);
}
.plain { font-family: "Consolas", "SF Mono", monospace; font-size: 12.5px; color: var(--text); white-space: pre-wrap; margin: 0; }
.data-table { width: 100%; border-collapse: collapse; }
.data-table th, .data-table td {
  padding: 8px 10px;
  text-align: left;
  border-bottom: 1px solid var(--border);
  font-size: 13px;
}
.data-table th {
  font-weight: 600;
  color: var(--text-muted);
  background: var(--row-alt);
  font-size: 11px;
  letter-spacing: .04em;
  text-transform: uppercase;
}
.data-table tbody tr:hover { background: var(--accent-soft); }
.data-table .mono { font-family: "Consolas", monospace; font-size: 12.5px; }
.data-table .num { text-align: right; font-variant-numeric: tabular-nums; }
.data-table .badge { text-align: center; font-weight: 600; }
.data-table .badge.ok { color: #1F7A3D; }
.data-table .badge.miss { color: #B0B7BF; }
.data-table.compact th, .data-table.compact td { padding: 6px 8px; font-size: 12px; }

.kv-grid {
  display: grid;
  grid-template-columns: minmax(180px, 200px) 1fr;
  gap: 6px 16px;
  margin: 0;
  font-size: 13px;
}
.kv-grid dt { color: var(--text-muted); }
.kv-grid dd { margin: 0; font-family: "Consolas", monospace; font-variant-numeric: tabular-nums; word-break: break-all; }

.comp-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(420px, 1fr));
  gap: 16px;
}
.comp-card {
  border: 1px solid var(--border);
  border-radius: 6px;
  background: var(--row-alt);
  padding: 14px 16px;
}
.comp-card header { margin-bottom: 10px; padding-bottom: 8px; border-bottom: 1px solid var(--border); }
.comp-card .comp-img { margin: 0 0 10px; padding: 6px; background: #fff; border: 1px solid var(--border); border-radius: 4px; }
.comp-card .comp-img img { display: block; width: 100%; height: auto; max-height: 280px; object-fit: contain; image-rendering: -webkit-optimize-contrast; }
.comp-card .comp-pos { font-size: 10px; font-weight: 600; color: var(--accent); letter-spacing: .12em; text-transform: uppercase; }
.comp-card .comp-id { font-family: "Consolas", monospace; font-size: 13.5px; font-weight: 600; margin-top: 2px; word-break: break-all; }
.comp-card .comp-desc { color: var(--text-muted); font-size: 12px; margin-top: 4px; }
.comp-card h3 { font-size: 10px; font-weight: 600; letter-spacing: .12em; text-transform: uppercase; color: var(--text-muted); margin: 12px 0 6px; }
.comp-data {
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
  gap: 4px 12px;
  margin: 0;
  font-size: 12px;
}
.comp-data dt { color: var(--text-muted); }
.comp-data dd { margin: 0; font-family: "Consolas", monospace; font-variant-numeric: tabular-nums; word-break: break-all; }
.comp-data.props dt { font-size: 11px; }
.comp-data.props dd { text-align: right; }
footer { text-align: center; color: var(--text-faint); font-size: 11px; margin-top: 32px; }

@media print {
  body { background: #fff; padding: 0; }
  .card, .visuals figure { box-shadow: none; break-inside: avoid; }
  .hero { background: var(--accent); }
}
""";

    /// Vollstaendiger HTML-Head + öffnendes &lt;body&gt;-Tag.
    public static string HtmlHead(string title) =>
        $"""
<!DOCTYPE html>
<html lang="de">
<head>
<meta charset="utf-8"/>
<meta name="viewport" content="width=device-width,initial-scale=1"/>
<title>{System.Net.WebUtility.HtmlEncode(title)} · MDM Tooling</title>
<style>
{Css}
</style>
</head>
<body>
""";
}
