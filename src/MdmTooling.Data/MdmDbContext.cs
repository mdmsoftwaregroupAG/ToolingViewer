using Microsoft.EntityFrameworkCore;
using MdmTooling.Data.Entities;

namespace MdmTooling.Data;

public class MdmDbContext : DbContext
{
    public DbSet<ToolAssembly> ToolAssemblies => Set<ToolAssembly>();
    public DbSet<ToolComp> ToolComps => Set<ToolComp>();
    public DbSet<ToolAsmComp> ToolAsmComps => Set<ToolAsmComp>();
    public DbSet<ToolGroup> ToolGroups => Set<ToolGroup>();
    public DbSet<ToolMountInsert> ToolMountInserts => Set<ToolMountInsert>();
    public DbSet<ToolNcList> ToolNcLists => Set<ToolNcList>();
    public DbSet<ToolVendor> ToolVendors => Set<ToolVendor>();
    /// MDM-Lookup-Tabelle, u.a. für Werkzeug-Detail-Typen ueber Flags=MGroup.
    /// Siehe <see cref="ToolPropText"/>.
    public DbSet<ToolPropText> ToolPropTexts => Set<ToolPropText>();
    /// MDM-Audit-Log: pro Komponenten-Aenderung ein Event-Eintrag.
    public DbSet<ToolEventLog> ToolEventLogs => Set<ToolEventLog>();
    /// Master-Tabelle der Spann-/Verbindungs-Codes (ClampMe/ClampNext-Lookup).
    public DbSet<ToolSysClamp> ToolSysClamps => Set<ToolSysClamp>();
    /// Werkstoff-/Schneidstoff-Lookup (ToolComps.CutMaterial → IdentNo).
    public DbSet<ToolMaterial> ToolMaterials => Set<ToolMaterial>();
    /// Kuehlmittel-Lookup (ToolComps.Coolant → CoolId).
    public DbSet<ToolCoolant>  ToolCoolants  => Set<ToolCoolant>();
    /// CAM-Werkstueck-Karten (Teilename / Zeichnung / Artikel-Nr).
    public DbSet<CamCard>      CamCards      => Set<CamCard>();
    /// CAM-Operationen (Aufspannungen / Bearbeitungsschritte).
    public DbSet<CamOperation> CamOperations => Set<CamOperation>();
    /// Schnittwerte je Komponente — N Zeilen pro Komponente × Werkstoff × Variante.
    public DbSet<ToolTechnoValue> TechnoValues => Set<ToolTechnoValue>();
    /// Schnittwerte je Baugruppe — N Zeilen pro Baugruppe × Werkstoff × Variante.
    public DbSet<ToolCutValue> ToolCutValues => Set<ToolCutValue>();
    /// Werkstoff-Norm-Lookup (TechnoValues.PartMaterial → MatNormID).
    public DbSet<MdmMaterial>     MdmMaterials => Set<MdmMaterial>();
    /// Werkstoff-Hierarchie (Top-Level: Stahl, Aluminium, ...).
    public DbSet<MaterialGroup1>  MaterialGroups1 => Set<MaterialGroup1>();
    /// Werkstoff-Hierarchie (2. Ebene: Baustahl, Federstahl, ...).
    public DbSet<MaterialGroup2>  MaterialGroups2 => Set<MaterialGroup2>();
    /// Werkstoff-Hierarchie (Quality, MdmMaterial.BelongsToQuality → QualityDescriptor).
    public DbSet<MaterialGroup3>  MaterialGroups3 => Set<MaterialGroup3>();

    public MdmDbContext(DbContextOptions<MdmDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<ToolAssembly>().HasKey(x => new { x.GroupId, x.SubGroup, x.Status, x.Manuf_Code, x.Manufact_ID });
        b.Entity<ToolComp>()    .HasKey(x => new { x.GroupId, x.SubGroup, x.Status, x.Manuf_Code, x.Manufact_ID });
        b.Entity<ToolAsmComp>() .HasKey(x => new { x.AsmNoId, x.PosIndex, x.CompId });
        b.Entity<ToolGroup>()   .HasNoKey().ToTable("ToolGroups");
        b.Entity<ToolMountInsert>().HasKey(x => new { x.Manufact_ID, x.InsertNo });
        b.Entity<ToolNcList>()  .HasKey(x => new { x.MDM_OP_NO, x.ToolAsm_ID, x.IndexNo });
        b.Entity<ToolPropText>().HasNoKey().ToTable("ToolPropText");
        b.Entity<ToolEventLog>().HasKey(x => x.EventId);
        b.Entity<ToolSysClamp>().HasKey(x => x.ClampId);
        // TechnoValues hat einen 10-Spalten-Composite-PK in der DB; fuer EF
        // nutzen wir die Identity-Spalte Auto_ID als Single-Key (eindeutig
        // und stabil). PK-relevante Feld-Aenderungen werden vom Repository
        // ueber DELETE+INSERT abgewickelt.
        b.Entity<ToolTechnoValue>().HasKey(x => x.Auto_ID);
        // ToolCutValues: keine Identity-Spalte; natuerlicher Composite-PK
        // (enthaelt NICHT die Val-Schnittwerte, daher Update-sicher).
        b.Entity<ToolCutValue>().HasKey(x => new { x.Manuf_Code, x.MachineGroup, x.ToolAsm_ID, x.PartMaterial, x.Priority });
    }
}
