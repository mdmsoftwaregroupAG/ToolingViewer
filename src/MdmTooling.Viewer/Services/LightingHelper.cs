using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace MdmTooling.Viewer.Services;

/// CAD-Style Beleuchtung + Materialien fuer das WPF-3D-Backend von HelixToolkit.
///
/// Helix's Default <c>SunLight</c> ist nur eine DirectionalLight + schwacher
/// Ambient — wirkt deshalb flach. Hier ein 3-Punkt-Rig (Key + Fill + Rim)
/// plus dezenter Ambient, das den typischen Inventor/SolidWorks-Look erzeugt.
/// Plus Metal-Material mit hoher Specular-Power fuer Halter/Wendeplatten —
/// werden damit zu poliertem Stahl statt mattem Plastik.
public static class LightingHelper
{
    /// 3-Punkt-Lighting-Rig + Ambient. Key vorne-oben (warmweiss), Fill von der
    /// gegenueberliegenden Seite gedaempft (kuehlweiss), Rim von hinten unten
    /// fuer Kantenglanz, plus weicher Ambient damit Schatten nicht pechschwarz
    /// werden. Vektoren sind in Welt-Koordinaten — Z ist "oben", Y ist
    /// "Werkzeug-Achse" (vom Halter zum Schneidteil).
    public static ModelVisual3D CreateCadLightRig()
    {
        var group = new Model3DGroup();

        // Key light: warmweiss, von vorne-oben-links — definiert Hauptkontur.
        // Da WPF-Lichter additiv summieren, bleibt Key bewusst unter 100 % damit
        // die Summe Key+Fill+Rim+Ambient nicht auf >100 % blueht.
        group.Children.Add(new DirectionalLight(
            Color.FromRgb(170, 165, 155),
            new Vector3D(-0.4, -0.6, -0.7)));

        // Fill light: kuehlweiss, von der anderen Seite, gedaempft — hellt die
        // Schattenseite auf, ohne den Key zu uebertoenen.
        group.Children.Add(new DirectionalLight(
            Color.FromRgb(80, 85, 95),
            new Vector3D(0.7, 0.3, -0.4)));

        // Rim light: leicht kuehler Akzent von hinten-unten — zeichnet die
        // Silhouette nach, laesst Wendeplatten/Schneiden vom Hintergrund abheben.
        group.Children.Add(new DirectionalLight(
            Color.FromRgb(95, 100, 115),
            new Vector3D(0.2, 0.8, 0.5)));

        // Ambient: ~22 % Grau — verhindert komplett schwarze Schatten ohne
        // den Specular-Effekt zu plaetten.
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
