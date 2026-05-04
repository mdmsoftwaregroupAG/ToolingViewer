using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace MdmTooling.Viewer.Services;

/// CAD-Style Beleuchtung + Materialien fuer das WPF-3D-Backend von HelixToolkit.
///
/// Helix's Default <c>SunLight</c> ist nur eine DirectionalLight + schwacher
/// Ambient — wirkt deshalb flach. Hier ein 6-Punkt-Octahedron-Rig, sodass
/// das Modell aus jeder Sichtrichtung gut sichtbar bleibt — auch nach
/// Rotationen oder bei Anwahl der Bottom/Back/Right-Ansichten ueber das
/// Kontextmenue. Top-Licht waermer + heller fuer dezente Tiefen-Information.
/// Plus Metal-Material mit hoher Specular-Power fuer Halter/Wendeplatten —
/// werden damit zu poliertem Stahl statt mattem Plastik.
public static class LightingHelper
{
    /// 6-Punkt-Octahedron-Lighting + dezenter Ambient. Pro Hauptachse
    /// (±X, ±Y, ±Z) ein <see cref="DirectionalLight"/>; bei jeder Modell-/
    /// Kamera-Orientierung ist mindestens ein Licht der Sicht-Normalen
    /// vollstaendig zugewandt — damit gibt es keine pechschwarzen Rueck-
    /// seiten mehr.
    ///
    /// Die sechs Direktional-Helligkeiten sind bewusst eng aufeinander
    /// abgestimmt (Summen-RGB 305..330), damit eine reine Top-Face nicht
    /// dramatisch heller leuchtet als eine Bottom- oder Side-Face — Faces
    /// liegen alle bei ~470..505 inkl. Ambient. Das +Z-Top-Licht behaelt
    /// einen leichten Warm-Tint, das -Z-Bottom einen leichten Kuehl-Tint,
    /// damit "oben/unten" trotz egalisierter Helligkeit optisch
    /// unterscheidbar bleibt und der Look nicht in flaches Studio-Licht
    /// kippt. Vektoren sind in Welt-Koordinaten — Z ist "oben", Y ist
    /// "Werkzeug-Achse" (vom Halter zum Schneidteil).
    public static ModelVisual3D CreateCadLightRig()
    {
        var group = new Model3DGroup();

        // +Z (top): leicht warmweiss als Key-Licht. Frueher dominant
        // (RGB 155/145/130) — jetzt nur noch ~10% ueber Side-Niveau,
        // sodass eine Top-Face nicht ausbrennt.
        group.Children.Add(new DirectionalLight(
            Color.FromRgb(115, 110, 105), new Vector3D(0, 0, -1)));

        // -Z (bottom): leicht kuehler Fill, jetzt deutlich heller (frueher
        // 65/70/80). So bleiben Unterseiten beim Rotieren / "Unten"-View
        // klar lesbar, ohne den Top-Bottom-Kontrast komplett platt-
        // zumachen.
        group.Children.Add(new DirectionalLight(
            Color.FromRgb(95, 100, 110), new Vector3D(0, 0, 1)));

        // ±X / ±Y: neutralweisse Seiten-Lichter. Summieren sich an
        // Diagonal-Flaechen (kein flacher Look), beleuchten aber achsen-
        // aligned Side-Faces ohne Schwarzfall.
        var sideColor = Color.FromRgb(105, 105, 110);
        group.Children.Add(new DirectionalLight(sideColor, new Vector3D(-1, 0, 0)));
        group.Children.Add(new DirectionalLight(sideColor, new Vector3D( 1, 0, 0)));
        group.Children.Add(new DirectionalLight(sideColor, new Vector3D(0, -1, 0)));
        group.Children.Add(new DirectionalLight(sideColor, new Vector3D(0,  1, 0)));

        // Ambient als gleichmaessiger Floor — minimal hochgezogen
        // (frueher 40/40/45). Hilft Diagonal- und Ueberhang-Bereiche
        // zwischen den Direktional-Polen, ohne Specular-Highlights flach
        // zu waschen.
        group.Children.Add(new AmbientLight(Color.FromRgb(55, 55, 60)));

        return new ModelVisual3D { Content = group };
    }

    /// Material fuer Metall-Look (Halter/Wendeplatten/Schaftfraeser): hoher
    /// Specular-Power gibt das harte Highlight, leichter Emissive haelt das
    /// Material auch in Schatten lesbar. Wirkt wie poliertes Aluminium / Stahl.
    public static Material CreateMetalMaterial(Brush diffuse)
    {
        var group = new MaterialGroup();
        group.Children.Add(new DiffuseMaterial(diffuse));
        // Specular dezent — heller Highlight-Punkt, aber nicht flaechig.
        group.Children.Add(new SpecularMaterial(
            new SolidColorBrush(Color.FromRgb(180, 180, 180)),
            specularPower: 100));
        // Emissive raus — wuerde die Beleuchtung nochmal aufhellen, gibt Plastik-Look.
        group.Freeze();
        return group;
    }

    public static Material CreateMetalMaterial(Color color) =>
        CreateMetalMaterial(new SolidColorBrush(color));
}
