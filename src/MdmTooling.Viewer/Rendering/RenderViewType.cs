namespace MdmTooling.Viewer.Rendering;

/// Standard-CAD-Ansichten — analog zu den Eintraegen im Viewport-
/// Kontextmenue (siehe <c>HelixBindings.ApplyCameraView</c>).
/// <see cref="Iso"/> ist die Vorzugs-3D-Ansicht (von vorne-rechts-oben),
/// <see cref="Top"/> zeigt das Bauteil entlang der Werkzeug-Achse von oben
/// — passend wenn die Bemassungsebene XY ist.
public enum RenderViewType
{
    Iso,
    Top,
    Bottom,
    Front,
    Back,
    Left,
    Right,
}
