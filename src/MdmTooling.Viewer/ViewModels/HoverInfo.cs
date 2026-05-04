namespace MdmTooling.Viewer.ViewModels;

/// Daten-Container fuer die Hover-Karte am Assembly-Viewport. Wird vom
/// HoverHighlightBehavior via UpdateHoverByVisualCommand gefuellt und im
/// XAML als Popup gerendert. Beim Wechsel zwischen Komponenten erst auf
/// null gesetzt und dann neu gebaut, damit das Popup re-positioniert
/// wird (WPF re-positioniert nur bei IsOpen-Flank-Wechsel).
public sealed class HoverInfo
{
    /// "{CompId} — {Description}". Erste, fett gerenderte Zeile.
    public string Title { get; init; } = "";

    /// "Gruppe N/M" oder "Gruppe N/M (kein Mapping)". Sub-Zeile in grau.
    public string Subtitle { get; init; } = "";

    /// Aufgeloeste Mapping-Eintraege (PLIB-Code → Wert), in Val-Slot-
    /// Reihenfolge. Leere Val-Slots werden ausgeblendet.
    public IReadOnlyList<MappedProperty> Properties { get; init; } = Array.Empty<MappedProperty>();
}

public sealed record MappedProperty(string Code, string Value);
