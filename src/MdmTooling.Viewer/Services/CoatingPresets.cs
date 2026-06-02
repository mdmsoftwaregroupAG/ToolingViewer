using System.Windows.Media;

namespace MdmTooling.Viewer.Services;

/// Beschichtungs-Farb-Presets fuer den Body-Farb-Editor. RGB-Werte
/// orientieren sich an den realen Beschichtungs-Erscheinungsbildern
/// (TiN gold, TiCN blau-grau, TiAlN schwarz-violett, ...). Werden im
/// Editor als Quick-Buttons unter dem freien RGB-Picker angezeigt.
public static class CoatingPresets
{
    public sealed record Preset(string Name, Color Color);

    public static readonly IReadOnlyList<Preset> All = new Preset[]
    {
        new("Unbeschichtet HSS",   Color.FromRgb(0xD0, 0xCD, 0xB8)),
        new("Hartmetall blank",    Color.FromRgb(0xB0, 0xB0, 0xB5)),
        new("TiN",                 Color.FromRgb(0xC9, 0xA2, 0x27)),
        new("TiCN",                Color.FromRgb(0x5C, 0x70, 0x80)),
        new("TiAlN",               Color.FromRgb(0x2E, 0x24, 0x38)),
        new("AlTiN",               Color.FromRgb(0x3A, 0x3A, 0x40)),
        new("AlCrN",               Color.FromRgb(0x8E, 0x8E, 0x94)),
        new("CrN",                 Color.FromRgb(0xB8, 0xB8, 0xC2)),
        new("DLC",                 Color.FromRgb(0x1A, 0x1A, 0x1C)),
    };
}
