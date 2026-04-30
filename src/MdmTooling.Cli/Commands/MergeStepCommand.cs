using System.Globalization;
using MdmTooling.Core.Formats;

namespace MdmTooling.Cli.Commands;

/// Manueller Test des StepMergers außerhalb des GTC-Exports.
/// Aufruf:
///   merge-step <host.stp> <output.stp> <insert.stp> tx ty tz rx ry rz [insert.stp tx ty tz rx ry rz ...]
/// Wiederhole pro Insert-Kopie 7 Argumente (Pfad + 6 Floats).
public static class MergeStepCommand
{
    public static int Run(IReadOnlyList<string> rawArgs)
    {
        if (rawArgs.Count < 9 || (rawArgs.Count - 2) % 7 != 0)
        {
            Console.Error.WriteLine("Usage: merge-step <host.stp> <output.stp> <insert.stp> tx ty tz rx ry rz [...]");
            return 2;
        }

        string host = rawArgs[0];
        string output = rawArgs[1];
        var placements = new List<StepInsertPlacement>();
        for (int i = 2; i < rawArgs.Count; i += 7)
        {
            placements.Add(new StepInsertPlacement(
                rawArgs[i],
                ParseDouble(rawArgs[i + 1]),
                ParseDouble(rawArgs[i + 2]),
                ParseDouble(rawArgs[i + 3]),
                ParseDouble(rawArgs[i + 4]),
                ParseDouble(rawArgs[i + 5]),
                ParseDouble(rawArgs[i + 6])));
        }

        Console.WriteLine($"Host:   {host}");
        Console.WriteLine($"Output: {output}");
        foreach (var p in placements)
        {
            Console.WriteLine($"  + {Path.GetFileName(p.SourcePath)} T=({p.Tx:F2},{p.Ty:F2},{p.Tz:F2})  R=({p.RotXDeg:F2},{p.RotYDeg:F2},{p.RotZDeg:F2})");
        }

        StepMerger.Merge(host, placements, output);
        var info = new FileInfo(output);
        Console.WriteLine($"Wrote {info.Length / 1024} KB.");
        return 0;
    }

    private static double ParseDouble(string s) =>
        double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
}
