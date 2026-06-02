using System.Text.RegularExpressions;
using MdmTooling.Data;
using Microsoft.EntityFrameworkCore;

namespace MdmTooling.Viewer.Services;

/// Liefert die Wendeplatten-Komponenten (ToolComps mit GroupId=1000) deren
/// <c>ClampMe</c> auf ein Wildcard-Pattern aus <c>ToolComps.ClampNext</c>
/// passt — z.B. ClampNext <c>"AOFT 15 T3**"</c> matcht alle Wendeplatten
/// mit ClampMe <c>"AOFT 15 T3 ..."</c>.
///
/// Read-only Helper: in der Komponenten-Bibliothek wird ein Combo-Feld
/// "Wendeplatte (passend)" angezeigt das die Match-Liste zeigt — nichts
/// wird gespeichert, der User bekommt nur einen Hinweis welche Inserts
/// zur Werkzeug-Aufnahme passen.
///
/// Cache-Strategie: Beim ersten Zugriff werden ALLE Wendeplatten einmal
/// gelesen (~575 Zeilen in Demo-DB, vernachlaessigbar) und im Memory
/// gehalten. Pattern-Match ist dann lokal in O(N) je Aufruf — schnell
/// genug fuer interaktive UX.
public sealed class InsertMatchService
{
    private readonly Func<MdmDbContext> _dbFactory;
    private List<InsertEntry>? _all;

    public InsertMatchService(Func<MdmDbContext> dbFactory) => _dbFactory = dbFactory;

    public async Task EnsureLoadedAsync(CancellationToken ct = default)
    {
        if (_all is not null) return;
        try
        {
            await using var db = _dbFactory();
            var rows = await db.ToolComps.AsNoTracking()
                .Where(c => c.GroupId == 1000)
                .Select(c => new { c.Manufact_ID, c.ClampMe, c.Description, c.SubGroup })
                .ToListAsync(ct);

            _all = rows.Select(r => new InsertEntry(
                (r.Manufact_ID ?? "").Trim(),
                (r.ClampMe ?? "").Trim(),
                (r.Description ?? "").Trim(),
                r.SubGroup)).ToList();
        }
        catch
        {
            _all = new List<InsertEntry>();
        }
    }

    /// Liefert die Inserts deren ClampMe das uebergebene Pattern matcht.
    /// Pattern-Konvention: '*' = beliebig viele Zeichen (Glob-Style).
    /// Case-insensitive Match. Leerer/null-Pattern → leere Liste.
    public IReadOnlyList<InsertEntry> Match(string? pattern)
    {
        if (_all is null || string.IsNullOrWhiteSpace(pattern))
            return Array.Empty<InsertEntry>();

        var p = pattern.Trim();
        if (!p.Contains('*')) return Array.Empty<InsertEntry>();

        // Glob-Pattern → Regex. Escape literal-Teile, '*' wird zu '.*'.
        var rx = new Regex(
            "^" + Regex.Escape(p).Replace("\\*", ".*") + "$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        return _all.Where(e =>
        {
            // Wendeplatten-ClampMe steht oft mit oder ohne Trailing-Zeichen.
            // Wir matchen sowohl exakt als auch trimmed-by-Wildcard.
            return rx.IsMatch(e.ClampMe);
        }).OrderBy(e => e.ClampMe, StringComparer.OrdinalIgnoreCase)
          .ThenBy(e => e.ManufactId, StringComparer.OrdinalIgnoreCase)
          .ToList();
    }
}

/// Eintrag fuer das "passende Wendeplatte"-Combo.
public sealed record InsertEntry(string ManufactId, string ClampMe, string Description, int SubGroup)
{
    /// Combo-Anzeige: ManufactId + (optional) Description-Anriss.
    public override string ToString()
        => string.IsNullOrEmpty(Description) ? ManufactId : $"{ManufactId} — {Description}";
}
