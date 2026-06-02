using MdmTooling.Data;
using MdmTooling.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace MdmTooling.Viewer.Services;

/// Lazy-Loader fuer die kleinen MDM-Lookup-Tabellen die im Eigenschaften-Tab
/// als Combos angeboten werden: Hersteller (ToolVendor), Werkstoff
/// (ToolMaterial), Kuehlmittel (ToolCoolant). Plus die Direction-Enum
/// (hardcoded da die DB keine Lookup-Tabelle dafuer hat).
///
/// Cache pro App-Lifetime — die Stamm-Lookups aendern sich praktisch nie
/// zur Laufzeit. <see cref="EnsureLoadedAsync"/> ist idempotent.
public sealed class LookupOptionsService
{
    private readonly Func<MdmDbContext> _dbFactory;
    private List<LookupItem<int>>? _vendors;
    private List<LookupItem<int>>? _materials;
    private List<LookupItem<int>>? _coolants;

    public LookupOptionsService(Func<MdmDbContext> dbFactory) => _dbFactory = dbFactory;

    public IReadOnlyList<LookupItem<int>> Vendors   => _vendors   ?? (IReadOnlyList<LookupItem<int>>)Array.Empty<LookupItem<int>>();
    public IReadOnlyList<LookupItem<int>> Materials => _materials ?? (IReadOnlyList<LookupItem<int>>)Array.Empty<LookupItem<int>>();
    public IReadOnlyList<LookupItem<int>> Coolants  => _coolants  ?? (IReadOnlyList<LookupItem<int>>)Array.Empty<LookupItem<int>>();

    /// Direction-Enum aus dem Original-MDM-Programm (DB hat keinen Lookup).
    /// Beobachtet: 0 = Rechts (CW), 1 = Links (CCW). NULL = nicht gepflegt.
    public IReadOnlyList<LookupItem<int>> Directions { get; } = new List<LookupItem<int>>
    {
        new(0, "Rechts (CW)"),
        new(1, "Links (CCW)"),
    };

    public async Task EnsureLoadedAsync(CancellationToken ct = default)
    {
        if (_vendors is not null) return;

        try
        {
            await using var db = _dbFactory();
            var vendors = await db.ToolVendors.AsNoTracking()
                .OrderBy(v => v.VendorName)
                .ToListAsync(ct);
            _vendors = vendors
                .Select(v => new LookupItem<int>(v.VendorID, (v.VendorName ?? "").Trim()))
                .Where(v => !string.IsNullOrEmpty(v.Display))
                .ToList();

            var materials = await db.ToolMaterials.AsNoTracking()
                .OrderBy(m => m.Material)
                .ToListAsync(ct);
            _materials = materials
                .Select(m => new LookupItem<int>(m.IdentNo, (m.Material ?? "").Trim()))
                .Where(m => !string.IsNullOrEmpty(m.Display))
                .ToList();

            var coolants = await db.ToolCoolants.AsNoTracking()
                .OrderBy(c => c.CoolId)
                .ToListAsync(ct);
            _coolants = coolants
                .Select(c => new LookupItem<int>(c.CoolId, (c.CoolText ?? "").Trim()))
                .Where(c => !string.IsNullOrEmpty(c.Display))
                .ToList();
        }
        catch
        {
            _vendors   = new();
            _materials = new();
            _coolants  = new();
        }
    }
}

/// Generic Combo-Item: ID + Anzeigetext.
public sealed record LookupItem<TKey>(TKey Id, string Display)
{
    public override string ToString() => Display;
}
