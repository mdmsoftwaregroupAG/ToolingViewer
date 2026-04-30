using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MdmTooling.Core.Formats;

public sealed record StepInsertPlacement(
    string SourcePath,
    double Tx, double Ty, double Tz,
    double RotXDeg, double RotYDeg, double RotZDeg);

/// Bakes external STEP geometries (Wendeplatten) into a host STEP (Cutter) at given
/// world-relative placements by:
///   1. parsing both files as text-keyed entity dicts
///   2. renumbering the insert's #NNN ids so they don't collide with the host
///   3. pre-baking the rotation/translation into all CARTESIAN_POINT and DIRECTION
///      literals of the renumbered insert
///   4. concatenating the transformed insert DATA-section into the host before its
///      DATA-section ENDSEC;
///
/// Multiple ADVANCED_BREP_SHAPE_REPRESENTATIONs in one file are valid AP-214 — every
/// downstream STEP loader (Mastercam, Inventor, FreeCAD, Datakit) treats them as
/// separate bodies in a single product. Order Z→Y→X matches the BuildTransform
/// convention in AssemblyDetailVm so the bake matches what's seen in the viewer.
public static class StepMerger
{
    private static readonly Regex EntityRefRegex = new(@"#(\d+)", RegexOptions.Compiled);
    private static readonly Regex CartesianPointRegex = new(
        @"CARTESIAN_POINT\s*\(\s*'([^']*)'\s*,\s*\(\s*([^)]+?)\s*\)\s*\)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex DirectionRegex = new(
        @"DIRECTION\s*\(\s*'([^']*)'\s*,\s*\(\s*([^)]+?)\s*\)\s*\)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static void Merge(string hostStpPath, IReadOnlyList<StepInsertPlacement> placements, string outputPath)
    {
        var hostText = File.ReadAllText(hostStpPath);
        if (placements.Count == 0)
        {
            File.WriteAllText(outputPath, hostText);
            return;
        }

        int currentMaxId = FindMaxEntityId(hostText);

        // Locate the host's data-section terminator: the ENDSEC; that precedes
        // END-ISO-10303-21;.
        int endIso = hostText.IndexOf("END-ISO-10303-21", StringComparison.OrdinalIgnoreCase);
        if (endIso < 0) throw new InvalidDataException("Host STEP missing END-ISO-10303-21 marker.");
        int dataEndsec = hostText.LastIndexOf("ENDSEC", endIso, StringComparison.OrdinalIgnoreCase);
        if (dataEndsec < 0) throw new InvalidDataException("Host STEP missing data-section ENDSEC.");

        var merged = new StringBuilder(hostText.Length + placements.Sum(p => 100_000));
        merged.Append(hostText, 0, dataEndsec);

        for (int i = 0; i < placements.Count; i++)
        {
            var p = placements[i];
            var insertText = File.ReadAllText(p.SourcePath);
            var insertData = ExtractDataSection(insertText);

            // Renumber: every #N (entity id and reference alike) gets shifted by
            // currentMaxId. Reserve a 100-step gap so trace markers stay obvious in
            // diffs.
            int offset = currentMaxId + 100;
            var renumbered = EntityRefRegex.Replace(insertData,
                m => "#" + (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) + offset));

            int rebasedMax = FindMaxEntityId(renumbered);
            currentMaxId = Math.Max(currentMaxId, rebasedMax);

            // Pre-bake transform. The order Z→Y→X mirrors AssemblyDetailVm.BuildTransform
            // (Children[0]=RotZ applied first, then Y, then X, then translate),
            // so a mesh point P maps to T + R_x · R_y · R_z · P.
            var (m11, m12, m13, m21, m22, m23, m31, m32, m33) = ComposeRotationZYX(p.RotXDeg, p.RotYDeg, p.RotZDeg);

            var transformed = TransformGeometry(renumbered,
                m11, m12, m13, m21, m22, m23, m31, m32, m33,
                p.Tx, p.Ty, p.Tz);

            merged.Append("\n/* --- inserted ");
            merged.Append(Path.GetFileName(p.SourcePath));
            merged.Append(" copy ").Append(i + 1).Append(" of ").Append(placements.Count);
            merged.Append(" : T=(").Append(F(p.Tx)).Append(',').Append(F(p.Ty)).Append(',').Append(F(p.Tz));
            merged.Append(") R=(").Append(F(p.RotXDeg)).Append(',').Append(F(p.RotYDeg)).Append(',').Append(F(p.RotZDeg));
            merged.Append(") --- */\n");
            merged.Append(transformed);
            merged.Append('\n');
        }

        merged.Append(hostText, dataEndsec, hostText.Length - dataEndsec);
        File.WriteAllText(outputPath, merged.ToString());
    }

    private static int FindMaxEntityId(string s)
    {
        int max = 0;
        foreach (Match m in EntityRefRegex.Matches(s))
        {
            if (int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
                && id > max) max = id;
        }
        return max;
    }

    private static string ExtractDataSection(string stp)
    {
        int dataStart = stp.IndexOf("DATA;", StringComparison.OrdinalIgnoreCase);
        if (dataStart < 0) throw new InvalidDataException("STEP file missing DATA; marker.");
        dataStart += "DATA;".Length;
        int endIso = stp.IndexOf("END-ISO-10303-21", StringComparison.OrdinalIgnoreCase);
        int endsec = stp.LastIndexOf("ENDSEC", endIso > 0 ? endIso : stp.Length, StringComparison.OrdinalIgnoreCase);
        if (endsec < dataStart) throw new InvalidDataException("STEP file data-section ENDSEC not found.");
        return stp.Substring(dataStart, endsec - dataStart);
    }

    private static (double, double, double, double, double, double, double, double, double)
        ComposeRotationZYX(double rxDeg, double ryDeg, double rzDeg)
    {
        // R = Rx · Ry · Rz, applied as P_world_dir = R · P_local_dir.
        double rx = rxDeg * Math.PI / 180.0;
        double ry = ryDeg * Math.PI / 180.0;
        double rz = rzDeg * Math.PI / 180.0;
        double cx = Math.Cos(rx), sx = Math.Sin(rx);
        double cy = Math.Cos(ry), sy = Math.Sin(ry);
        double cz = Math.Cos(rz), sz = Math.Sin(rz);

        // Rz = [[cz,-sz,0],[sz,cz,0],[0,0,1]]
        // Ry = [[cy,0,sy],[0,1,0],[-sy,0,cy]]
        // Rx = [[1,0,0],[0,cx,-sx],[0,sx,cx]]
        // R = Rx · Ry · Rz =
        //   [[ cy·cz,        -cy·sz,       sy   ],
        //    [ sx·sy·cz+cx·sz, -sx·sy·sz+cx·cz, -sx·cy ],
        //    [ -cx·sy·cz+sx·sz, cx·sy·sz+sx·cz, cx·cy ]]
        double m11 = cy * cz;
        double m12 = -cy * sz;
        double m13 = sy;
        double m21 = sx * sy * cz + cx * sz;
        double m22 = -sx * sy * sz + cx * cz;
        double m23 = -sx * cy;
        double m31 = -cx * sy * cz + sx * sz;
        double m32 = cx * sy * sz + sx * cz;
        double m33 = cx * cy;
        return (m11, m12, m13, m21, m22, m23, m31, m32, m33);
    }

    private static string TransformGeometry(string stp,
        double m11, double m12, double m13,
        double m21, double m22, double m23,
        double m31, double m32, double m33,
        double tx, double ty, double tz)
    {
        // CARTESIAN_POINT('label',(x,y,z)) → rotate AND translate.
        stp = CartesianPointRegex.Replace(stp, m =>
        {
            if (!TryParseTriple(m.Groups[2].Value, out var x, out var y, out var z))
                return m.Value;
            double nx = m11 * x + m12 * y + m13 * z + tx;
            double ny = m21 * x + m22 * y + m23 * z + ty;
            double nz = m31 * x + m32 * y + m33 * z + tz;
            return $"CARTESIAN_POINT('{m.Groups[1].Value}',({F(nx)},{F(ny)},{F(nz)}))";
        });

        // DIRECTION('label',(dx,dy,dz)) → rotate only.
        stp = DirectionRegex.Replace(stp, m =>
        {
            if (!TryParseTriple(m.Groups[2].Value, out var x, out var y, out var z))
                return m.Value;
            double nx = m11 * x + m12 * y + m13 * z;
            double ny = m21 * x + m22 * y + m23 * z;
            double nz = m31 * x + m32 * y + m33 * z;
            return $"DIRECTION('{m.Groups[1].Value}',({F(nx)},{F(ny)},{F(nz)}))";
        });

        return stp;
    }

    private static bool TryParseTriple(string raw, out double x, out double y, out double z)
    {
        x = y = z = 0;
        var parts = raw.Split(',');
        if (parts.Length != 3) return false;
        return double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out x)
            && double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out y)
            && double.TryParse(parts[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out z);
    }

    private static string F(double v) => v.ToString("0.################", CultureInfo.InvariantCulture);
}
