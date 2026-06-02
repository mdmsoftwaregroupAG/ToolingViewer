using MdmTooling.Data;
using MdmTooling.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace MdmTooling.Viewer.Services;

/// Laedt einmalig pro App-Lebenszeit alle <see cref="ToolSysClamp"/>-
/// Eintraege als sortierte Combo-Items. Wird vom Properties-Tab in der
/// Komponenten-Bibliothek genutzt — ClampMe/ClampNext sind dort
/// editierbare ComboBoxes mit dieser Datenquelle.
///
/// Lazy-Init beim ersten Zugriff: <see cref="EnsureLoadedAsync"/>. Cache-
/// Refresh ueber <see cref="Reload"/> wenn der User in einem MDM-Stammdaten-
/// Editor ToolSysClamp aendert (aktuell nicht im Viewer-Workflow vorgesehen).
public sealed class ClampOptionsService
{
    private readonly Func<MdmDbContext> _dbFactory;
    private List<ClampOption>? _all;
    private List<ClampOption>? _machineSide;   // IsMachine = 1
    private List<ClampOption>? _workpieceSide; // IsMachine = 0 oder NULL

    public ClampOptionsService(Func<MdmDbContext> dbFactory) => _dbFactory = dbFactory;

    /// Alle Clamps, sortiert nach ClampId. Items mit '*' (Wildcard fuer
    /// Wendeplatten-Inserts) bleiben drin — der User waehlt sie als Pattern.
    public IReadOnlyList<ClampOption> All =>
        _all ?? (IReadOnlyList<ClampOption>)Array.Empty<ClampOption>();

    /// Maschinenseite (IsMachine=1). Fuer ClampMe-Combo-Vorschlag.
    public IReadOnlyList<ClampOption> MachineSide =>
        _machineSide ?? (IReadOnlyList<ClampOption>)Array.Empty<ClampOption>();

    /// Werkstueckseite (IsMachine=0/NULL). Fuer ClampNext-Combo-Vorschlag.
    public IReadOnlyList<ClampOption> WorkpieceSide =>
        _workpieceSide ?? (IReadOnlyList<ClampOption>)Array.Empty<ClampOption>();

    public async Task EnsureLoadedAsync(CancellationToken ct = default)
    {
        if (_all is not null) return;

        try
        {
            await using var db = _dbFactory();
            var rows = await db.ToolSysClamps.AsNoTracking()
                .OrderBy(c => c.ClampId)
                .ToListAsync(ct);

            _all = rows.Select(c => new ClampOption(
                (c.ClampId ?? "").Trim(),
                (c.Describe ?? "").Trim(),
                c.IsMachine == 1)).ToList();

            _machineSide   = _all.Where(o => o.IsMachine).ToList();
            _workpieceSide = _all.Where(o => !o.IsMachine).ToList();
        }
        catch
        {
            // Tabelle fehlt / keine Verbindung — leeres Set, Combo bleibt
            // funktional als reine Free-Text-Eingabe.
            _all = new List<ClampOption>();
            _machineSide = _all;
            _workpieceSide = _all;
        }
    }

    public void Reload()
    {
        _all = null;
        _machineSide = null;
        _workpieceSide = null;
    }
}

/// Ein Combo-Item fuer den Clamp-Picker. Anzeigetext ist primaer der
/// ClampId-Code; <see cref="Describe"/> kommt als ToolTip.
public sealed record ClampOption(string ClampId, string Describe, bool IsMachine)
{
    public override string ToString() => ClampId;
    public bool IsWildcard => ClampId.Contains('*');
}
