using Microsoft.EntityFrameworkCore;
using MdmTooling.Data;
using MdmTooling.Data.Repositories;

namespace MdmTooling.Cli.Commands;

public static class DbCommands
{
    public static async Task<int> ListAsync(string connectionString, int? top)
    {
        await using var db = NewContext(connectionString);
        var repo = new AssemblyRepository(db);
        var rows = await repo.ListAsync(top);

        Console.WriteLine($"{"GroupId",-8}{"SubGroup",-9}{"Manufact_ID",-32}Description");
        Console.WriteLine(new string('-', 80));
        foreach (var r in rows)
            Console.WriteLine($"{r.GroupId,-8}{r.SubGroup,-9}{r.Manufact_ID,-32}{r.Description}");
        Console.WriteLine($"-- {rows.Count} rows");
        return 0;
    }

    public static async Task<int> ShowAsync(string connectionString, string manufactId)
    {
        await using var db = NewContext(connectionString);
        var repo = new AssemblyRepository(db);
        var asm = await repo.LoadAsync(manufactId);
        if (asm is null)
        {
            Console.Error.WriteLine($"Assembly not found: {manufactId}");
            return 1;
        }

        var a = asm.Assembly;
        Console.WriteLine($"=== {a.Manufact_ID.Trim()} ({a.Description?.Trim()}) ===");
        Console.WriteLine($"Group       : {a.GroupId}/{a.SubGroup}  AutoId={a.Auto_ID}");
        Console.WriteLine($"Design      : {a.Design?.Trim()}");
        Console.WriteLine($"Weight      : {a.Weight}");
        Console.WriteLine("Vals (1-25) :");
        for (int i = 1; i <= 25; i++)
        {
            var v = a.GetVal(i);
            if (v.HasValue) Console.WriteLine($"   Val{i,-2} = {v}");
        }
        Console.WriteLine($"Children    : {asm.Children.Count}");
        foreach (var c in asm.Children)
        {
            var desc = c.Component?.Description?.Trim() ?? "(no master record)";
            Console.WriteLine($"  Pos {c.PosIndex,3}  {c.CompId,-32}  {desc}");
        }
        return 0;
    }

    private static MdmDbContext NewContext(string cs)
    {
        var opt = new DbContextOptionsBuilder<MdmDbContext>().UseSqlServer(cs).Options;
        return new MdmDbContext(opt);
    }
}
