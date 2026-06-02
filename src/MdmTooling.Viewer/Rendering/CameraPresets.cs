using System.Windows.Media.Media3D;

namespace MdmTooling.Viewer.Rendering;

/// Camera-Setups fuer Standard-CAD-Ansichten — eine zentrale Stelle,
/// wiederverwendet von Off-screen-Renderern (HTML-Datenblatt,
/// Komponenten-Bibliothek-Thumbnails, ggf. PDF-Export).
///
/// <see cref="HelixBindings.ApplyCameraView"/> setzt die Live-Viewport-
/// Kamera auf eine fixe Position + LookDirection und ruft dann
/// HelixToolkit's <c>ZoomExtents</c> auf — das funktioniert nur an einer
/// gehosteten View. Hier rechnen wir die Distanz deterministisch ueber
/// die Bounding-Sphere des Visual-Baums (analog zu HelixToolkit's
/// <c>CameraHelper.ZoomExtents</c>), sodass das Camera-Setup auch
/// off-screen — ohne Window-Parent — verlaesslich framed.
public static class CameraPresets
{
    /// Liefert (LookDirection, UpDirection) fuer eine Standard-Ansicht.
    /// Vektoren werden anschliessend von <see cref="CreateCamera"/>
    /// normiert verwendet.
    public static (Vector3D Look, Vector3D Up) GetView(RenderViewType view) => view switch
    {
        RenderViewType.Iso    => (new Vector3D(-1, -1, -0.7), new Vector3D(0, 0, 1)),
        RenderViewType.Top    => (new Vector3D( 0,  0, -1),   new Vector3D(0, 1, 0)),
        RenderViewType.Bottom => (new Vector3D( 0,  0,  1),   new Vector3D(0, 1, 0)),
        RenderViewType.Front  => (new Vector3D( 0,  1,  0),   new Vector3D(0, 0, 1)),
        RenderViewType.Back   => (new Vector3D( 0, -1,  0),   new Vector3D(0, 0, 1)),
        RenderViewType.Left   => (new Vector3D( 1,  0,  0),   new Vector3D(0, 0, 1)),
        RenderViewType.Right  => (new Vector3D(-1,  0,  0),   new Vector3D(0, 0, 1)),
        _                     => (new Vector3D( 0,  0, -1),   new Vector3D(0, 1, 0)),
    };

    /// Baut eine PerspectiveCamera die <paramref name="bounds"/> mit dem
    /// uebergebenen <paramref name="margin"/>-Polster komplett im Bild
    /// haelt. <paramref name="aspect"/> = Width / Height des Render-
    /// Targets. Distanz = Bounding-Sphere-Radius / tan(halfFov), mit
    /// Aspect-Korrektur fuer die vertikale Achse.
    public static PerspectiveCamera CreateCamera(
        Rect3D bounds,
        RenderViewType view,
        double aspect,
        double fovDeg = 35.0,
        double margin = 2.2)
    {
        var (look, up) = GetView(view);
        look.Normalize();

        double sx = Math.Max(bounds.SizeX, 1.0);
        double sy = Math.Max(bounds.SizeY, 1.0);
        double sz = Math.Max(bounds.SizeZ, 1.0);
        var center = new Point3D(
            bounds.X + sx * 0.5,
            bounds.Y + sy * 0.5,
            bounds.Z + sz * 0.5);

        // Distance = max-Dimension * margin — empirisch erprobt aus dem
        // ersten funktionierenden Stand. Bei langen Bauteilen (Bohrer
        // 200mm) liefert das genug Abstand fuer die Iso-Diagonale, bei
        // kurzen (Wendeplatten) entsteht etwas mehr Polster — beides
        // visuell akzeptabel und immun gegen Edge-Outline-Offsets oder
        // Pixel-Bounds (BillboardText/ScreenSpaceLines).
        double size = Math.Max(sx, Math.Max(sy, sz));
        double distance = size * margin;

        var pos = new Point3D(
            center.X - look.X * distance,
            center.Y - look.Y * distance,
            center.Z - look.Z * distance);

        return new PerspectiveCamera
        {
            Position           = pos,
            LookDirection      = look,
            UpDirection        = up,
            FieldOfView        = fovDeg,
            NearPlaneDistance  = Math.Max(0.01, size * 0.01),
            FarPlaneDistance   = size * 20,
        };
    }
}
