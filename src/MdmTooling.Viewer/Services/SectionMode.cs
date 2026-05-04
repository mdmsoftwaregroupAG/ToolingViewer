namespace MdmTooling.Viewer.Services;

/// Aktive Schnitt-Ebene fuer den 3D-Viewport. <c>None</c> = kein Schnitt;
/// X/Y/Z = Schnittebene senkrecht zur jeweiligen Achse, Position via Slider
/// 0..1 entlang der Bounding-Box-Spanne dieser Achse.
public enum SectionMode
{
    None,
    X,
    Y,
    Z,
}
