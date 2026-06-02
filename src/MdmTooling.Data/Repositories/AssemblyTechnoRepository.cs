using Microsoft.EntityFrameworkCore;
using MdmTooling.Data.Entities;

namespace MdmTooling.Data.Repositories;

/// Datenquelle fuer den Technologiedaten-Tab im BAUGRUPPEN-Detail
/// (Bibliothek + CAM-Liste). Liest Schnittwerte aus
/// <see cref="MdmDbContext.ToolCutValues"/>, gruppiert pro <c>PartMaterial</c>,
/// und persistiert per "DELETE all + INSERT all" (atomar in einer Transaktion).
///
/// Match-Achse: <c>ToolAsm_ID = ToolAssembly.Manufact_ID</c> (bereits getrimmt).
/// Val-Belegung siehe <see cref="ToolCutValue"/> (datengetrieben hergeleitet):
/// Val1=Vc, Val2=fn, Val3=Vf, Val4=F↑, Val5=F↓, Val6=n, Val7=ae, Val8=ap.
public sealed class AssemblyTechnoRepository
{
    private readonly MdmDbContext _db;

    public AssemblyTechnoRepository(MdmDbContext db) => _db = db;

    /// Eine Schnittwert-Variante einer Baugruppe. <c>Priority</c> = 0 fuer neue
    /// Records — wird beim Save vom Repository eindeutig vergeben.
    public sealed record AsmCutRecord(
        int     Manuf_Code,
        int     MachineGroup,
        int     PartMaterial,
        int     Priority,
        string? Remark,
        float?  Vc,          // Val1
        float?  Fn,          // Val2
        float?  Vf,          // Val3
        float?  FRetract,    // Val4 (F↑)
        float?  FPlunge,     // Val5 (F↓)
        float?  Rpm,         // Val6 (n)
        float?  RadialDepth, // Val7 (ae)
        float?  AxialDepth,  // Val8 (ap)
        int?    Status,
        string? User1,
        string? User2);

    /// Alle Schnittwert-Zeilen einer Baugruppe, sortiert nach Werkstoff + Priority.
    public async Task<List<AsmCutRecord>> LoadAsync(string toolAsmId, CancellationToken ct = default)
    {
        var trimmed = toolAsmId.Trim();
        if (string.IsNullOrEmpty(trimmed)) return new List<AsmCutRecord>();

        var rows = await _db.ToolCutValues.AsNoTracking()
            .Where(t => t.ToolAsm_ID == trimmed)
            .OrderBy(t => t.PartMaterial)
            .ThenBy(t => t.Priority)
            .ToListAsync(ct);

        return rows.Select(r => new AsmCutRecord(
            r.Manuf_Code,
            r.MachineGroup,
            r.PartMaterial,
            r.Priority,
            r.Remark?.Trim(),
            r.Val1, r.Val2, r.Val3, r.Val4, r.Val5, r.Val6, r.Val7, r.Val8,
            r.Status,
            r.User1?.Trim(),
            r.User2?.Trim())).ToList();
    }

    /// Schreibt die komplette Schnittwert-Liste einer Baugruppe zurueck:
    /// DELETE aller vorhandenen <c>ToolAsm_ID</c>-Zeilen, dann INSERT der
    /// uebergebenen <paramref name="records"/>. Atomar. Neue Varianten
    /// (Priority &lt;= 0) bekommen eine eindeutige Priority (max+1, fortlaufend).
    /// DELETE und INSERT laufen in getrennten SaveChanges, damit re-insertierte
    /// Zeilen nicht mit dem noch getrackten geloeschten Composite-Key kollidieren.
    public async Task SaveAsync(string toolAsmId, IEnumerable<AsmCutRecord> records, CancellationToken ct = default)
    {
        var trimmed = toolAsmId.Trim();
        if (string.IsNullOrEmpty(trimmed))
            throw new ArgumentException("ToolAsmId darf nicht leer sein.", nameof(toolAsmId));

        var list = records.ToList();

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var existing = await _db.ToolCutValues
            .Where(t => t.ToolAsm_ID == trimmed)
            .ToListAsync(ct);
        if (existing.Count > 0)
        {
            _db.ToolCutValues.RemoveRange(existing);
            await _db.SaveChangesAsync(ct);
        }

        var nextPriority = list.Where(r => r.Priority > 0)
                               .Select(r => r.Priority)
                               .DefaultIfEmpty(0).Max() + 1;

        foreach (var r in list)
        {
            var prio = r.Priority > 0 ? r.Priority : nextPriority++;
            _db.ToolCutValues.Add(new ToolCutValue
            {
                Manuf_Code   = r.Manuf_Code > 0 ? r.Manuf_Code : 1,
                MachineGroup = r.MachineGroup,
                ToolAsm_ID   = trimmed,
                PartMaterial = r.PartMaterial,
                Priority     = prio,
                Val1 = r.Vc,
                Val2 = r.Fn,
                Val3 = r.Vf,
                Val4 = r.FRetract,
                Val5 = r.FPlunge,
                Val6 = r.Rpm,
                Val7 = r.RadialDepth,
                Val8 = r.AxialDepth,
                Status = r.Status,
                User1  = r.User1,
                User2  = r.User2,
                Remark = string.IsNullOrWhiteSpace(r.Remark) ? null : r.Remark.Trim(),
            });
        }

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
