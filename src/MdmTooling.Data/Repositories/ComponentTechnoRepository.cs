using Microsoft.EntityFrameworkCore;
using MdmTooling.Data.Entities;

namespace MdmTooling.Data.Repositories;

/// Datenquelle fuer den Technologiedaten-Tab der Komponenten-Bibliothek.
/// Liest Schnittwerte aus <see cref="MdmDbContext.TechnoValues"/>, gruppiert
/// pro <c>PartMaterial</c>, und persistiert per "DELETE all + INSERT all"
/// (atomar in einer Transaktion). Der DELETE+INSERT-Ansatz vermeidet die
/// Composite-PK-Probleme von TechnoValues — der DB-PK enthaelt die Schnitt-
/// werte selbst (RadialDepth, AxialDepth, SpeedVc, SpeedRpm, FeedFz), sodass
/// ein normales EF-Update bei Aenderung dieser Felder fehlschlaegt.
///
/// Match-Achse: <c>Tool_ID = ToolComp.Manufact_ID.TrimEnd()</c> — Manufact_ID
/// ist nchar(32) gepadded, Tool_ID ist nvarchar(40) bereits getrimmt.
public sealed class ComponentTechnoRepository
{
    private readonly MdmDbContext _db;

    public ComponentTechnoRepository(MdmDbContext db) => _db = db;

    /// Eine Schnittwert-Variante fuer eine Komponente. <c>AutoId</c> = 0 fuer
    /// neue Records — wird beim Save vom Repository gesetzt.
    public sealed record TechnoRecord(
        int     AutoId,
        int     PartMaterial,
        int     ToolType,
        int     MachineGroup,
        string? Describe,
        float   RadialDepth,
        float   AxialDepth,
        float   SpeedVc,
        float   SpeedRpm,
        float   FeedFz,
        float?  Vf,           // Val1
        float?  Power,        // Val3
        float?  FluteCount,   // Val4
        float?  Fz,           // Val5
        float?  FPlunge,      // Val6
        float?  FRetract,     // Val7
        int?    Status,
        string? User1,
        string? User2);

    /// Werkstoff-Eintrag fuer Lookup-/Anzeige-Zwecke.
    public sealed record MaterialEntry(int MatNormID, string DisplayName, string? Quality, double? TechCode);

    /// Voller Werkstoff-Datensatz fuer den Material-Picker-Dialog.
    /// <see cref="Quality"/> ist der Hierarchie-Pfad (z.B. "1.2.1") und wird
    /// fuer das Tree-Filtern genutzt.
    public sealed record MaterialDetail(
        int     MatNormID,
        string? Quality,
        double? TechCode,
        string? StNr,
        string? DIN,
        string? EN,
        string  DisplayName,
        short?  RmMin,
        short?  RmMax,
        string? Trademark);

    /// Werkstoff-Tree-Daten fuer den Picker. Die Hierarchie wird im VM aus
    /// den Descriptor-Codes (Punkt-getrennt) aufgebaut.
    public sealed record MaterialHierarchyData(
        IReadOnlyList<(string Descriptor, string? Display)> Groups,
        IReadOnlyList<(string Descriptor, string? Display)> SubGroups,
        IReadOnlyList<(string Descriptor, string? Display)> Qualities,
        IReadOnlyList<MaterialDetail> Materials);

    /// Liefert alle Technologiedaten-Zeilen fuer eine Komponente, gefiltert
    /// auf produktive Datensaetze (ToolType != 9999 = Template-Marker).
    public async Task<List<TechnoRecord>> LoadAsync(string manufactId, CancellationToken ct = default)
    {
        var trimmed = manufactId.Trim();
        if (string.IsNullOrEmpty(trimmed)) return new List<TechnoRecord>();

        var rows = await _db.TechnoValues.AsNoTracking()
            .Where(t => t.Tool_ID == trimmed && t.ToolType != 9999)
            .OrderBy(t => t.PartMaterial)
            .ThenBy(t => t.MachineGroup)
            .ThenBy(t => t.Auto_ID)
            .ToListAsync(ct);

        return rows.Select(r => new TechnoRecord(
            r.Auto_ID,
            r.PartMaterial,
            r.ToolType,
            r.MachineGroup,
            r.Describe?.Trim(),
            r.RadialDepth,
            r.AxialDepth,
            r.SpeedVc,
            r.SpeedRpm,
            r.FeedFz,
            r.Val1,
            r.Val3,
            r.Val4,
            r.Val5,
            r.Val6,
            r.Val7,
            r.Status,
            r.User1?.Trim(),
            r.User2?.Trim())).ToList();
    }

    /// Werkstoff-Liste fuer das Material-Dropdown (sortiert nach Anzeige-Name).
    public async Task<List<MaterialEntry>> LoadMaterialsAsync(CancellationToken ct = default)
    {
        var rows = await _db.MdmMaterials.AsNoTracking().ToListAsync(ct);
        return rows
            .Select(m => new MaterialEntry(m.MatNormID, m.DisplayName,
                                           m.BelongsToQuality?.Trim(), m.MaterialClass))
            .OrderBy(m => m.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// Vollstaendige Material-Hierarchie + alle Materialien fuer den Picker-
    /// Dialog. Wird einmalig pro Dialog-Aufruf geladen — die ~5k Eintraege
    /// passen problemlos in den Speicher und Filter laufen lokal.
    public async Task<MaterialHierarchyData> LoadHierarchyAsync(CancellationToken ct = default)
    {
        var g1 = await _db.MaterialGroups1.AsNoTracking().ToListAsync(ct);
        var g2 = await _db.MaterialGroups2.AsNoTracking().ToListAsync(ct);
        var g3 = await _db.MaterialGroups3.AsNoTracking().ToListAsync(ct);
        var mats = await _db.MdmMaterials.AsNoTracking().ToListAsync(ct);

        return new MaterialHierarchyData(
            g1.Select(x => (x.GroupDescriptor.Trim(),    (string?)x.GroupDE?.Trim())).ToList(),
            g2.Select(x => (x.SubGroupDescriptor.Trim(), (string?)x.SubGroupDE?.Trim())).ToList(),
            g3.Select(x => (x.QualityDescriptor.Trim(),  (string?)x.QualityDE?.Trim())).ToList(),
            mats.Select(m => new MaterialDetail(
                m.MatNormID,
                m.BelongsToQuality?.Trim(),
                m.MaterialClass,
                m.StNr?.Trim(),
                m.DIN?.Trim(),
                m.EN?.Trim(),
                m.DisplayName,
                m.RmMin,
                m.RmMax,
                m.Trademark1?.Trim())).ToList());
    }

    /// Schreibt die komplette Tech-Daten-Liste einer Komponente zurueck:
    /// DELETE alle vorhandenen Zeilen mit <c>Tool_ID = manufactId.TrimEnd()</c>
    /// (und ToolType != 9999), dann INSERT der uebergebenen <paramref name="records"/>.
    /// Atomar in einer Transaktion. Auto_ID-Werte aus <paramref name="records"/>
    /// werden ignoriert — die DB vergibt neue Identity-Werte beim INSERT.
    public async Task SaveAsync(string manufactId, IEnumerable<TechnoRecord> records, CancellationToken ct = default)
    {
        var trimmed = manufactId.Trim();
        if (string.IsNullOrEmpty(trimmed))
            throw new ArgumentException("ManufactId darf nicht leer sein.", nameof(manufactId));

        var list = records.ToList();

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var existing = await _db.TechnoValues
            .Where(t => t.Tool_ID == trimmed && t.ToolType != 9999)
            .ToListAsync(ct);
        if (existing.Count > 0)
            _db.TechnoValues.RemoveRange(existing);

        foreach (var r in list)
        {
            _db.TechnoValues.Add(new ToolTechnoValue
            {
                Auto_ID      = 0,                  // identity
                Manuf_Code   = 1,                  // konstant in MDM_DB_DEMO
                Tool_ID      = trimmed,
                ToolType     = r.ToolType,
                MachineGroup = r.MachineGroup,
                PartMaterial = r.PartMaterial,
                RadialDepth  = r.RadialDepth,
                AxialDepth   = r.AxialDepth,
                SpeedVc      = r.SpeedVc,
                SpeedRpm     = r.SpeedRpm,
                FeedFz       = r.FeedFz,
                Val1         = r.Vf,
                Val2         = null,
                Val3         = r.Power,
                Val4         = r.FluteCount,
                Val5         = r.Fz,
                Val6         = r.FPlunge,
                Val7         = r.FRetract,
                Val8         = null,
                Val9         = null,
                Val10        = null,
                Describe     = string.IsNullOrWhiteSpace(r.Describe) ? null : r.Describe.Trim(),
                Status       = r.Status,
                User1        = r.User1,
                User2        = r.User2,
            });
        }

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
