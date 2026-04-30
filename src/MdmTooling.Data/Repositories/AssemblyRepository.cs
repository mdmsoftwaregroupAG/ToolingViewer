using Microsoft.EntityFrameworkCore;
using MdmTooling.Data.Entities;

namespace MdmTooling.Data.Repositories;

public sealed record AssemblyWithChildren(
    ToolAssembly Assembly,
    IReadOnlyList<AssemblyChildRow> Children,
    IReadOnlyList<ToolMountInsert> MountInserts);

public sealed record AssemblyChildRow(
    int PosIndex,
    string CompId,
    int? GroupNo,
    int? SubGroup,
    int? Count,
    ToolComp? Component);

public class AssemblyRepository
{
    private readonly MdmDbContext _db;

    public AssemblyRepository(MdmDbContext db) => _db = db;

    public Task<List<ToolAssembly>> ListAsync(int? top = null, CancellationToken ct = default)
    {
        var q = _db.ToolAssemblies.AsNoTracking().OrderBy(x => x.GroupId).ThenBy(x => x.Manufact_ID);
        return (top is { } t ? q.Take(t) : q).ToListAsync(ct);
    }

    /// CAM-Werkzeugliste für eine MDM-Operation: liefert die Assemblies aus
    /// `Tool_NcLists.MDM_OP_NO == opNo` JOIN ToolAssemblies, sortiert nach
    /// `T_NO` (= CAM-Position). Pro Tool werden die Tool_NcLists-Felder
    /// (T_NO, Description, IndexNo) plus die volle ToolAssembly-Zeile zurückgegeben.
    public sealed record CamListEntry(
        int? T_NO,
        int IndexNo,
        int? OrderNo,
        string ToolAsmId,
        string? CamDescription,
        ToolAssembly? Assembly);

    public async Task<List<CamListEntry>> LoadByOpNoAsync(int opNo, CancellationToken ct = default)
    {
        var entries = await _db.ToolNcLists.AsNoTracking()
            .Where(x => x.MDM_OP_NO == opNo)
            .OrderBy(x => x.T_NO ?? int.MaxValue)
            .ThenBy(x => x.IndexNo)
            .ToListAsync(ct);
        if (entries.Count == 0) return new List<CamListEntry>();

        var asmIds = entries.Select(e => e.ToolAsm_ID.Trim()).Distinct().ToList();
        var asms = await _db.ToolAssemblies.AsNoTracking()
            .Where(a => asmIds.Contains(a.Manufact_ID))
            .ToListAsync(ct);
        var asmMap = asms.ToDictionary(a => a.Manufact_ID.Trim(), a => a, StringComparer.OrdinalIgnoreCase);

        return entries.Select(e => new CamListEntry(
            e.T_NO,
            e.IndexNo,
            e.OrderNo,
            e.ToolAsm_ID.Trim(),
            e.Description?.Trim(),
            asmMap.TryGetValue(e.ToolAsm_ID.Trim(), out var a) ? a : null
        )).ToList();
    }

    public async Task<AssemblyWithChildren?> LoadAsync(string manufactId, CancellationToken ct = default)
    {
        var asm = await _db.ToolAssemblies.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Manufact_ID == manufactId, ct);
        if (asm is null) return null;

        // Children are linked through ToolAsmComps via Auto_ID
        var rawChildren = await _db.ToolAsmComps.AsNoTracking()
            .Where(c => c.AsmNoId == asm.Auto_ID)
            .OrderBy(c => c.PosIndex)
            .ToListAsync(ct);

        var ids = rawChildren.Select(c => c.CompId.Trim()).ToHashSet();
        var comps = await _db.ToolComps.AsNoTracking()
            .Where(c => ids.Contains(c.Manufact_ID))
            .ToListAsync(ct);
        var compMap = comps.ToDictionary(c => c.Manufact_ID.Trim(), c => c);

        var children = rawChildren.Select(c => new AssemblyChildRow(
            c.PosIndex,
            c.CompId.Trim(),
            c.GroupNo,
            c.SubGroup,
            c.Count,
            compMap.TryGetValue(c.CompId.Trim(), out var comp) ? comp : null
        )).ToList();

        // Collect every Mount-Insert row whose host (Manufact_ID) is the assembly itself
        // OR any of its children. Wendeplatten (GroupId=1000) get positioned via these.
        var hostIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            asm.Manufact_ID.Trim(),
        };
        foreach (var c in children) hostIds.Add(c.CompId.Trim());
        // Also add the bare id without "ASM " prefix
        var bare = asm.Manufact_ID.Trim();
        if (bare.StartsWith("ASM ", StringComparison.OrdinalIgnoreCase))
            hostIds.Add(bare.Substring(4).Split(';')[0].Trim());

        var mountInserts = await _db.ToolMountInserts.AsNoTracking()
            .Where(m => hostIds.Contains(m.Manufact_ID.Trim()))
            .ToListAsync(ct);

        return new AssemblyWithChildren(asm, children, mountInserts);
    }
}
