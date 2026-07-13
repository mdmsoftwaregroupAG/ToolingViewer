using Microsoft.EntityFrameworkCore;
using MdmTooling.Data.Entities;

namespace MdmTooling.Data.Repositories;

public sealed record AssemblyWithChildren(
    ToolAssembly Assembly,
    IReadOnlyList<AssemblyChildRow> Children,
    IReadOnlyList<ToolMountInsert> MountInserts,
    IReadOnlyDictionary<int, string> Vendors);

public sealed record AssemblyChildRow(
    int PosIndex,
    string CompId,
    int? GroupNo,
    int? SubGroup,
    int? Count,
    ToolComp? Component);

/// Eine Kind-Komponente einer Baugruppe, reduziert auf die fuer die
/// Familien-Klassifikation noetigen Felder. <see cref="AsmAutoId"/> ist der
/// Gruppierungs-Schluessel (= <see cref="ToolAssembly.Auto_ID"/>).
public sealed record AsmChildGroup(
    int AsmAutoId,
    int PosIndex,
    int ChildGroupId,
    int ChildSubGroup);

public class AssemblyRepository
{
    private readonly MdmDbContext _db;

    public AssemblyRepository(MdmDbContext db) => _db = db;

    public Task<List<ToolAssembly>> ListAsync(int? top = null, CancellationToken ct = default)
    {
        var q = _db.ToolAssemblies.AsNoTracking().OrderBy(x => x.GroupId).ThenBy(x => x.Manufact_ID);
        return (top is { } t ? q.Take(t) : q).ToListAsync(ct);
    }

    /// Alle ToolGroups-Zeilen — fuer <c>ToolTaxonomy.Build</c>, damit der
    /// Bibliothek-Tab dieselbe Familien-Klassifikation aufbauen kann wie
    /// die Komponenten-Bibliothek (die das ueber den DbContext direkt macht).
    public Task<List<ToolGroup>> ListToolGroupsAsync(CancellationToken ct = default) =>
        _db.ToolGroups.AsNoTracking().ToListAsync(ct);

    /// Flache Liste der Kind-Komponenten ALLER Baugruppen in EINEM Join
    /// (ToolAssembly → ToolAsmComps → ToolComps). Pro Kind die fuer die
    /// Familien-Klassifikation relevante <c>ToolComp</c>-(GroupId, SubGroup)
    /// plus die Assembly-<c>Auto_ID</c> zum Gruppieren und die <c>PosIndex</c>
    /// fuer die Schneidkomponenten-Auswahl. Kein N+1-Roundtrip.
    public Task<List<AsmChildGroup>> LoadAllChildGroupsAsync(CancellationToken ct = default)
    {
        var q =
            from asm in _db.ToolAssemblies.AsNoTracking()
            join ac in _db.ToolAsmComps.AsNoTracking() on asm.Auto_ID equals ac.AsmNoId
            join comp in _db.ToolComps.AsNoTracking() on ac.CompId equals comp.Manufact_ID
            select new AsmChildGroup(asm.Auto_ID, ac.PosIndex, comp.GroupId, comp.SubGroup);
        return q.ToListAsync(ct);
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

    /// Löst die CAM-/Maschinen-Werkzeugnummer (<c>Tool_NcLists.T_NO</c>) einer
    /// Baugruppe in einer MDM-Operation auf — die GO2cam-„specific number".
    /// Match-Achse: <c>Tool_NcLists.ToolAsm_ID</c> (getrimmt) == <paramref name="manufactId"/>
    /// (getrimmt) bei <c>MDM_OP_NO == opNo</c>. Liefert die erste T_NO in
    /// CAM-Reihenfolge (T_NO, dann IndexNo); <c>ToolNo == null</c>, wenn die
    /// Baugruppe in der OP nicht vorkommt oder keine T_NO gepflegt ist.
    /// <c>MatchCount</c> = Anzahl Zeilen der Baugruppe in der OP (&gt;1 ⇒ mehrdeutig,
    /// der Aufrufer kann warnen). Das Trimmen läuft in-memory, weil ToolAsm_ID
    /// (nvarchar) und Manufact_ID (nchar-gepadded) sonst nicht sicher matchen.
    public async Task<(int? ToolNo, int MatchCount)> ResolveToolNoAsync(
        string manufactId, int opNo, CancellationToken ct = default)
    {
        var target = manufactId.Trim();
        var rows = await _db.ToolNcLists.AsNoTracking()
            .Where(x => x.MDM_OP_NO == opNo)
            .ToListAsync(ct);

        var matches = rows
            .Where(x => string.Equals(x.ToolAsm_ID.Trim(), target, StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.T_NO ?? int.MaxValue)
            .ThenBy(x => x.IndexNo)
            .ToList();

        var toolNo = matches.Select(m => m.T_NO).FirstOrDefault(t => t.HasValue);
        return (toolNo, matches.Count);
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

        // Collect every Mount-Insert row whose host (Manufact_ID) matches anything
        // in the assembly's identifier space. Wendeplatten (GroupId=1000) get
        // positioned via these. <see cref="ToolMountInsert.Manufact_ID"/> kann
        // entweder den ToolComps-Manufact_ID-Wert ("00038390") ODER den Design-
        // Code ("PDJNL2525M11") halten — beobachtet bei Drehmeissel-Haltern wo
        // das Edit-Form den Design-Code als Identifier benutzt. Wir nehmen
        // beide in den Suchsatz auf.
        var hostIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            asm.Manufact_ID.Trim(),
        };
        foreach (var c in children) hostIds.Add(c.CompId.Trim());
        foreach (var comp in comps)
        {
            if (!string.IsNullOrWhiteSpace(comp.Design))
                hostIds.Add(comp.Design.Trim());
        }
        // Also add the bare id without "ASM " prefix
        var bare = asm.Manufact_ID.Trim();
        if (bare.StartsWith("ASM ", StringComparison.OrdinalIgnoreCase))
            hostIds.Add(bare.Substring(4).Split(';')[0].Trim());

        var mountInserts = await _db.ToolMountInserts.AsNoTracking()
            .Where(m => hostIds.Contains(m.Manufact_ID.Trim()))
            .ToListAsync(ct);

        // Vendor-Map: jeder Manuf_Code aus Assembly + Children → ToolVendor.VendorName
        // (nchar(36) → trimmen). Nur die in diesem Assembly tatsaechlich genutzten
        // VendorIDs werden geladen — keine Full-Table-Scan.
        var manufCodes = new HashSet<int> { asm.Manuf_Code };
        foreach (var c in comps) manufCodes.Add(c.Manuf_Code);
        var vendorRows = await _db.ToolVendors.AsNoTracking()
            .Where(v => manufCodes.Contains(v.VendorID))
            .ToListAsync(ct);
        var vendors = vendorRows.ToDictionary(
            v => v.VendorID,
            v => v.VendorName.Trim());

        return new AssemblyWithChildren(asm, children, mountInserts, vendors);
    }
}
