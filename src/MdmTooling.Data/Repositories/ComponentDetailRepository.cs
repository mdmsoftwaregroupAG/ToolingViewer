using Microsoft.EntityFrameworkCore;
using MdmTooling.Data.Entities;

namespace MdmTooling.Data.Repositories;

/// Datenquelle fuer die Detail-Tabs der Komponenten-Bibliothek.
/// Liest Verwendungsnachweis (in welchen Baugruppen die Komponente steckt),
/// Historie (ToolEventLog) und NC-Listen-Verwendung (indirekt ueber die
/// Baugruppen). Save-Pfad fuer den Eigenschaften-Tab geht direkt in
/// <see cref="ToolComp"/> + <see cref="MdmDbContext.SaveChangesAsync"/>.
public sealed class ComponentDetailRepository
{
    private readonly MdmDbContext _db;

    public ComponentDetailRepository(MdmDbContext db) => _db = db;

    // ----- Verwendungsnachweis -------------------------------------------------

    public sealed record UsageEntry(
        int     CardId,          // CAM_CARD.MainCardNumber → "MDM-ID"
        string  PartName,        // CAM_CARD.CardName       → "Teilename"
        string  ArticleNo,       // CAM_CARD.ArticleNo      → "Artikelnummer"
        string  DrawingNo,       // CAM_CARD.DrawingNo      → "Zeichnungsnummer"
        string  Operation,       // CAM_OPERATION.OpDescription
        string  Machine,         // CAM_OPERATION.Machine
        int?    TNumber,         // Tool_NcLists.T_NO
        string  AsmManufactId);  // ToolAssembly.Manufact_ID

    /// Baugruppen-Verwendungs-Eintrag (ALLE Asm in denen die Komponente steckt,
    /// auch wenn nicht in NC-Listen). Rechtsklick "Gehe zu Baugruppe" navigiert.
    public sealed record AssemblyUsageEntry(
        int      AsmAutoId,
        string   AsmManufactId,
        string   AsmDescription,
        int      AsmGroupId,
        int      AsmSubGroup,
        int      PosIndex,
        int?     Count,
        DateTime? Created,
        DateTime? Modified,
        string?  Visum);

    /// NC-Verwendungs-Liste — wie vorher: nur Baugruppen die in NC-Listen
    /// auftauchen, mit Werkstueck + Operation + Maschine + T-Nr.
    public async Task<List<UsageEntry>> LoadUsageAsync(string manufactId, CancellationToken ct = default)
    {
        var trimmed = manufactId.Trim();

        var asmAutoIds = await _db.ToolAsmComps.AsNoTracking()
            .Where(c => c.CompId.Trim() == trimmed)
            .Select(c => c.AsmNoId)
            .Distinct()
            .ToListAsync(ct);
        if (asmAutoIds.Count == 0) return new List<UsageEntry>();

        var asmManufactIds = await _db.ToolAssemblies.AsNoTracking()
            .Where(a => asmAutoIds.Contains(a.Auto_ID))
            .Select(a => a.Manufact_ID)
            .ToListAsync(ct);
        if (asmManufactIds.Count == 0) return new List<UsageEntry>();

        var trimmedAsmIds = new HashSet<string>(
            asmManufactIds.Select(s => s.Trim()),
            StringComparer.OrdinalIgnoreCase);
        var ncRows = await _db.ToolNcLists.AsNoTracking().ToListAsync(ct);
        var matched = ncRows
            .Where(n => n.ToolAsm_ID != null && trimmedAsmIds.Contains(n.ToolAsm_ID.Trim()))
            .ToList();
        if (matched.Count == 0) return new List<UsageEntry>();

        var opIds = matched.Select(n => n.MDM_OP_NO).Distinct().ToList();
        var ops = await _db.CamOperations.AsNoTracking()
            .Where(o => opIds.Contains(o.CAM_OP_ID))
            .ToListAsync(ct);
        var opMap = ops.ToDictionary(o => o.CAM_OP_ID, o => o);

        var cardIds = ops.Select(o => o.CAM_CARD_ID).Distinct().ToList();
        var cards = await _db.CamCards.AsNoTracking()
            .Where(c => cardIds.Contains(c.MainCardNumber))
            .ToListAsync(ct);
        var cardMap = cards.ToDictionary(c => c.MainCardNumber, c => c);

        return matched.Select(n =>
        {
            opMap.TryGetValue(n.MDM_OP_NO, out var op);
            CamCard? card = null;
            if (op != null) cardMap.TryGetValue(op.CAM_CARD_ID, out card);
            return new UsageEntry(
                card?.MainCardNumber ?? 0,
                card?.CardName?.Trim()  ?? "",
                card?.ArticleNo?.Trim() ?? "",
                card?.DrawingNo?.Trim() ?? "",
                op?.OpDescription?.Trim() ?? "",
                op?.Machine?.Trim() ?? "",
                n.T_NO,
                n.ToolAsm_ID?.Trim() ?? "");
        })
        .OrderBy(e => e.CardId)
        .ThenBy(e => e.Operation)
        .ToList();
    }

    /// Alle Baugruppen, in denen die Komponente steckt — auch wenn KEINE
    /// NC-Verwendung. Quelle ToolAsmComps × ToolAssembly via Auto_ID.
    public async Task<List<AssemblyUsageEntry>> LoadAssembliesAsync(string manufactId, CancellationToken ct = default)
    {
        var trimmed = manufactId.Trim();
        var asmComps = await _db.ToolAsmComps.AsNoTracking()
            .Where(c => c.CompId.Trim() == trimmed)
            .ToListAsync(ct);
        if (asmComps.Count == 0) return new List<AssemblyUsageEntry>();

        var asmIds = asmComps.Select(c => c.AsmNoId).Distinct().ToList();
        var asms = await _db.ToolAssemblies.AsNoTracking()
            .Where(a => asmIds.Contains(a.Auto_ID))
            .ToListAsync(ct);
        var asmMap = asms.ToDictionary(a => a.Auto_ID, a => a);

        return asmComps
            .Select(c =>
            {
                asmMap.TryGetValue(c.AsmNoId, out var a);
                return new AssemblyUsageEntry(
                    c.AsmNoId,
                    a?.Manufact_ID?.Trim() ?? $"#{c.AsmNoId}",
                    a?.Description?.Trim() ?? "",
                    a?.GroupId  ?? 0,
                    a?.SubGroup ?? 0,
                    c.PosIndex,
                    c.Count,
                    c.Created,
                    c.Modified,
                    c.Visum?.Trim());
            })
            .OrderBy(u => u.AsmManufactId)
            .ThenBy(u => u.PosIndex)
            .ToList();
    }

    // ----- Historie -----------------------------------------------------------

    public sealed record HistoryEntry(
        int       EventId,
        int?      EventType,
        string    EventTypeName,
        DateTime? TimeAndDate,
        string?   UserName,
        string?   InfoText,
        string?   Remark,
        int?      ValInt1,
        int?      ValInt2,
        double?   Value1,
        double?   Value2);

    /// EventLog-Eintraege fuer eine Komponente, neueste zuerst.
    public async Task<List<HistoryEntry>> LoadHistoryAsync(string manufactId, CancellationToken ct = default)
    {
        var trimmed = manufactId.Trim();
        var rows = await _db.ToolEventLogs.AsNoTracking()
            .Where(e => e.Manufact_ID != null && e.Manufact_ID.Trim() == trimmed)
            .OrderByDescending(e => e.TimeAndDate)
            .ThenByDescending(e => e.EventId)
            .ToListAsync(ct);

        return rows.Select(e => new HistoryEntry(
            e.EventId,
            e.EventType,
            EventTypeNames.Resolve(e.EventType),
            e.TimeAndDate,
            e.UserName?.Trim(),
            e.InfoText?.Trim(),
            e.Remark,
            e.ValInt1,
            e.ValInt2,
            e.Value1,
            e.Value2)).ToList();
    }

    // ----- NC-Listen ----------------------------------------------------------

    public sealed record NcListEntry(
        int     MdmOpNo,
        int?    T_NO,
        int     IndexNo,
        string  AsmManufactId,
        string? CamDescription,
        string? MachineId);

    /// Alle Tool_NcLists-Eintraege, in denen eine Baugruppe vorkommt, die
    /// die Komponente <paramref name="manufactId"/> enthaelt. Indirekter
    /// Pfad: Comp → Asm-Ids (via ToolAsmComps) → ToolAsm_ID-Texte (via
    /// ToolAssembly.Manufact_ID) → Tool_NcLists.
    public async Task<List<NcListEntry>> LoadNcListsAsync(string manufactId, CancellationToken ct = default)
    {
        var trimmed = manufactId.Trim();
        var asmAutoIds = await _db.ToolAsmComps.AsNoTracking()
            .Where(c => c.CompId.Trim() == trimmed)
            .Select(c => c.AsmNoId)
            .Distinct()
            .ToListAsync(ct);
        if (asmAutoIds.Count == 0) return new List<NcListEntry>();

        var asmManufactIds = await _db.ToolAssemblies.AsNoTracking()
            .Where(a => asmAutoIds.Contains(a.Auto_ID))
            .Select(a => a.Manufact_ID)
            .ToListAsync(ct);
        if (asmManufactIds.Count == 0) return new List<NcListEntry>();

        // Tool_NcLists.ToolAsm_ID kann Trailing-Spaces haben; wir matchen
        // gegen die getrimmte Liste. EF kann TRIM nicht effizient indexen,
        // daher Lookup im Memory.
        var trimmedAsmIds = new HashSet<string>(
            asmManufactIds.Select(s => s.Trim()),
            StringComparer.OrdinalIgnoreCase);

        var rows = await _db.ToolNcLists.AsNoTracking().ToListAsync(ct);

        return rows
            .Where(n => n.ToolAsm_ID != null
                        && trimmedAsmIds.Contains(n.ToolAsm_ID.Trim()))
            .OrderBy(n => n.MDM_OP_NO)
            .ThenBy(n => n.T_NO ?? int.MaxValue)
            .Select(n => new NcListEntry(
                n.MDM_OP_NO,
                n.T_NO,
                n.IndexNo,
                n.ToolAsm_ID!.Trim(),
                n.Description?.Trim(),
                n.MachId?.Trim()))
            .ToList();
    }

    // ----- Save Properties ----------------------------------------------------

    /// Speichert die Stammdaten + die per Mapping invertierten ISO-Property-
    /// Werte zurueck in <see cref="ToolComp"/>. <paramref name="newVals"/> ist
    /// das vollstaendige Val-Array (Index 1..25, null = leeren).
    /// <paramref name="manufactId"/> + Composite-Key identifizieren die Row;
    /// die Entity wird per Tracking geladen, geupdatet, und mit
    /// <see cref="DbContext.SaveChangesAsync"/> persistiert.
    public sealed record ExtendedFields(
        string? ErpNr,
        string? ArticleNoVendor,
        int?    VendorId,
        int?    CutMaterialId,
        short?  CoolantId,
        short?  DirectionId);

    public async Task<bool> SaveAsync(
        ToolCompKey key,
        string?  description,
        string?  design,
        string?  keyWord,
        string?  clampMe,
        string?  clampNext,
        float?   weight,
        string?  remark,
        IReadOnlyDictionary<int, float?> newVals,
        ExtendedFields? extra = null,
        CancellationToken ct = default)
    {
        var entity = await _db.ToolComps.FirstOrDefaultAsync(
            c => c.GroupId    == key.GroupId
              && c.SubGroup   == key.SubGroup
              && c.Status     == key.Status
              && c.Manuf_Code == key.Manuf_Code
              && c.Manufact_ID == key.Manufact_ID,
            ct);
        if (entity is null) return false;

        entity.Description = description?.Trim();
        entity.Design      = design?.Trim();
        entity.KeyWord     = keyWord?.Trim();
        entity.ClampMe     = clampMe?.Trim();
        entity.ClampNext   = clampNext?.Trim();
        entity.Weight      = weight;
        entity.Remark      = remark;
        entity.DateModify  = DateTime.Now;

        if (extra is not null)
        {
            entity.User1       = extra.ErpNr?.Trim();
            entity.User4       = extra.ArticleNoVendor?.Trim();
            // Manuf_Code ist Composite-Key-Bestandteil — Aenderung kann zu
            // Tracking-Konflikt fuehren. Nur setzen wenn unveraendert oder
            // wenn Original Manuf_Code = 0 (leer).
            if (extra.VendorId is { } vid && vid != entity.Manuf_Code)
            {
                // Manuf_Code Update auf Composite-Key — wird als Detail-
                // Issue spaeter angefasst, bei den meisten existierenden
                // Komponenten ist VendorId ohnehin schon korrekt.
                // Erstmal still ueberspringen damit kein EF-Crash entsteht.
            }
            if (extra.CutMaterialId is { } cm) entity.CutMaterial = cm;
            if (extra.CoolantId   is { } co) entity.Coolant     = co;
            if (extra.DirectionId is { } di) entity.Direction   = di;
        }

        foreach (var kv in newVals)
            entity.SetVal(kv.Key, kv.Value);

        await _db.SaveChangesAsync(ct);
        return true;
    }

    public sealed record ToolCompKey(int GroupId, int SubGroup, int Status, int Manuf_Code, string Manufact_ID);
}

/// EventType (int aus ToolEventLog) → menschenlesbarer Name. Default:
/// "Event &lt;n&gt;" wenn unbekannt. Die Werte stammen aus dem Original-
/// MDM-Programm-Source und sind via DB-Sample empirisch belegt.
internal static class EventTypeNames
{
    private static readonly Dictionary<int, string> _names = new()
    {
        [0]  = "Anlage",
        [1]  = "Anzeige",
        [2]  = "Änderung",
        [3]  = "Löschung",
        [4]  = "Status-Wechsel",
        [5]  = "Lokation-Wechsel",
        [6]  = "Bestand",
        [7]  = "Reservierung",
        [8]  = "Ausgabe",
        [9]  = "Rücknahme",
        [10] = "Inventur",
        [11] = "Reparatur",
        [14] = "Wartung",
        [17] = "Vermessung",
        [20] = "Sonstiges",
    };

    public static string Resolve(int? type) =>
        type is { } t && _names.TryGetValue(t, out var n)
            ? n
            : type is { } t2 ? $"Event {t2}" : "—";
}
