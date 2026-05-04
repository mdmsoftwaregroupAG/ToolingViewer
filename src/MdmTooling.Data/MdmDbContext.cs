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

    public MdmDbContext(DbContextOptions<MdmDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<ToolAssembly>().HasKey(x => new { x.GroupId, x.SubGroup, x.Status, x.Manuf_Code, x.Manufact_ID });
        b.Entity<ToolComp>()    .HasKey(x => new { x.GroupId, x.SubGroup, x.Status, x.Manuf_Code, x.Manufact_ID });
        b.Entity<ToolAsmComp>() .HasKey(x => new { x.AsmNoId, x.PosIndex, x.CompId });
        b.Entity<ToolGroup>()   .HasNoKey().ToTable("ToolGroups");
        b.Entity<ToolMountInsert>().HasKey(x => new { x.Manufact_ID, x.InsertNo });
        b.Entity<ToolNcList>()  .HasKey(x => new { x.MDM_OP_NO, x.ToolAsm_ID, x.IndexNo });
    }
}
