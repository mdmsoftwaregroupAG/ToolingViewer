using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MdmTooling.Viewer.Services;

namespace MdmTooling.Viewer.ViewModels;

/// View-Model fuer den <c>BodyColorEditorWindow</c>. Bindet R/G/B als
/// ObservableProperty an drei Slider + ein Hex-Input + eine Coating-
/// Presets-Liste. Bei jedem Werte-Wechsel feuert <see cref="LivePreview"/>
/// — der Caller (AssemblyDetailVm/ComponentDetailVm) malt damit den Body
/// im Viewport sofort um. Der Dialog selbst persistiert nichts; Caller
/// entscheidet beim OK ob die Aenderung uebernommen oder beim Cancel
/// die Original-Farbe restored wird.
public partial class BodyColorEditorVm : ObservableObject
{
    /// Body-Name aus dem MdmPrt-Format ("Cutter", "Shank", ...). Leer wenn
    /// nicht gesetzt — dann zeigt das Window nur die Klassifikation.
    public string BodyName { get; }
    public string BodyKindDisplay { get; }

    /// Original-Farbe aus dem MdmPrt-File. Erlaubt das "Original"-Reset.
    public Color OriginalColor { get; }

    /// Wird bei jedem R/G/B-Update gefeuert — der Caller updated damit den
    /// 3D-Body in Echtzeit. Setze auf null um Preview zu deaktivieren.
    public Action<Color>? LivePreview { get; set; }

    [ObservableProperty] private byte r;
    [ObservableProperty] private byte g;
    [ObservableProperty] private byte b;

    public IReadOnlyList<CoatingPresets.Preset> Presets => CoatingPresets.All;

    public BodyColorEditorVm(string bodyName, string bodyKindDisplay, Color startColor, Color originalColor)
    {
        BodyName = bodyName;
        BodyKindDisplay = bodyKindDisplay;
        OriginalColor = originalColor;
        r = startColor.R;
        g = startColor.G;
        b = startColor.B;
    }

    public Color SelectedColor => Color.FromRgb(R, G, B);

    public string HexText
    {
        get => $"#{R:X2}{G:X2}{B:X2}";
        set
        {
            if (TryParseHex(value, out var c)) ApplyColor(c);
        }
    }

    public Brush PreviewBrush => new SolidColorBrush(SelectedColor);

    partial void OnRChanged(byte value) => OnRgbChanged();
    partial void OnGChanged(byte value) => OnRgbChanged();
    partial void OnBChanged(byte value) => OnRgbChanged();

    private void OnRgbChanged()
    {
        OnPropertyChanged(nameof(SelectedColor));
        OnPropertyChanged(nameof(HexText));
        OnPropertyChanged(nameof(PreviewBrush));
        LivePreview?.Invoke(SelectedColor);
    }

    [RelayCommand]
    private void ApplyPreset(CoatingPresets.Preset? preset)
    {
        if (preset is null) return;
        ApplyColor(preset.Color);
    }

    [RelayCommand]
    private void ResetToOriginal() => ApplyColor(OriginalColor);

    private void ApplyColor(Color c)
    {
        // Set-Reihenfolge: erst alle drei Felder ohne Preview-Storm, dann
        // einmal das Preview feuern. CommunityToolkit's ObservableProperty
        // feuert pro Set einzeln — wir akzeptieren drei Preview-Calls,
        // weil der Visual3D-Brush das billig schluckt.
        R = c.R;
        G = c.G;
        B = c.B;
    }

    private static bool TryParseHex(string? s, out Color c)
    {
        c = Colors.Black;
        if (string.IsNullOrWhiteSpace(s)) return false;
        var t = s.Trim().TrimStart('#');
        if (t.Length != 6) return false;
        if (!byte.TryParse(t.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rr)) return false;
        if (!byte.TryParse(t.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var gg)) return false;
        if (!byte.TryParse(t.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var bb)) return false;
        c = Color.FromRgb(rr, gg, bb);
        return true;
    }
}
