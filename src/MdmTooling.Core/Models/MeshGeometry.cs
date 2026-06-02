namespace MdmTooling.Core.Models;

/// Geometrische Ableitungen aus einem gelesenen <see cref="MdmPrtDocument"/>.
/// Geteilt zwischen Viewer (Komponenten-Detailansicht) und GTC-Build, damit
/// beide exakt denselben Schaft-Ø ableiten — keine Duplizierung der Logik.
public static class MeshGeometry
{
    /// Schaft-Ø = 2 × max radialer Abstand der Mesh-Punkte im ersten 10 %-
    /// (max. 5 mm) Längsabschnitt entlang +X. Liefert 0, wenn keine Mesh-
    /// Daten dekodiert sind oder die Bounding-Box leer ist.
    public static double DeriveShankDiameter(MdmPrtDocument doc)
    {
        var bb = doc.BoundingBox;
        double xLen = bb.MaxX - bb.MinX;
        if (xLen <= 0) return 0;
        double sliceEnd = bb.MinX + Math.Min(xLen * 0.1, 5.0);

        double maxRSqr = 0;
        void Sample(MeshData? m)
        {
            if (m is null) return;
            var pos = m.Positions;
            for (int i = 0; i + 2 < pos.Length; i += 3)
            {
                double x = pos[i];
                if (x > sliceEnd) continue;
                double y = pos[i + 1];
                double z = pos[i + 2];
                double r2 = y * y + z * z;
                if (r2 > maxRSqr) maxRSqr = r2;
            }
        }

        if (doc.Bodies != null && doc.Bodies.Count > 0)
            foreach (var body in doc.Bodies) Sample(body.Mesh);
        else
            Sample(doc.Mesh);

        return Math.Sqrt(maxRSqr) * 2.0;
    }
}
