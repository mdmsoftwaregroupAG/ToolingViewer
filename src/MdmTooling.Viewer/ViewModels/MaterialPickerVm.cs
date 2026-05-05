using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MdmTooling.Data;
using MdmTooling.Data.Repositories;

namespace MdmTooling.Viewer.ViewModels;

/// VM fuer den Material-Picker-Dialog (MDM-Werkstoff-Bibliothek).
/// Tree links (Group1 → Group2 → Quality), Tabelle rechts mit den Werkstoffen
/// die zum aktuell selektierten Tree-Knoten passen + Suchfeld.
///
/// Hierarchie wird aus den Descriptor-Codes der MaterialGroup-Tabellen
/// abgeleitet (Punkt-getrennt: "1.2.1" = Stahl→Baustahl→Quality1). Es gibt
/// keine FKs zwischen Group1/2/3, daher String-Match-basierte Aggregation.
public partial class MaterialPickerVm : ObservableObject
{
    private readonly Func<MdmDbContext> _dbFactory;
    private List<ComponentTechnoRepository.MaterialDetail> _allMaterials = new();

    public ObservableCollection<MaterialNodeVm> RootNodes { get; } = new();
    public ObservableCollection<ComponentTechnoRepository.MaterialDetail> FilteredMaterials { get; } = new();

    [ObservableProperty] private MaterialNodeVm? selectedNode;
    [ObservableProperty] private ComponentTechnoRepository.MaterialDetail? selectedMaterial;
    [ObservableProperty] private string searchText = "";
    [ObservableProperty] private bool isLoading;

    public MaterialPickerVm(Func<MdmDbContext> dbFactory) => _dbFactory = dbFactory;

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            await using var db = _dbFactory();
            var repo = new ComponentTechnoRepository(db);
            var data = await repo.LoadHierarchyAsync();

            _allMaterials = data.Materials.ToList();
            BuildTree(data);
            ApplyFilter();
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// Tree aus den Descriptor-Codes aufbauen — Knoten gruppiert per
    /// Prefix-Match: SubGroup gehoert zu Group wenn SubGroup.StartsWith(Group + "."),
    /// Quality zu SubGroup analog. ISO-513-Symbole+Farben werden vom Top-
    /// Group an SubGroups und Qualities vererbt fuer visuelle Konsistenz.
    private void BuildTree(ComponentTechnoRepository.MaterialHierarchyData data)
    {
        RootNodes.Clear();
        var sortedGroups   = data.Groups.OrderBy(g => g.Descriptor, NumericPathComparer.Instance).ToList();
        var sortedSubGroups = data.SubGroups.OrderBy(g => g.Descriptor, NumericPathComparer.Instance).ToList();
        var sortedQualities = data.Qualities.OrderBy(g => g.Descriptor, NumericPathComparer.Instance).ToList();

        foreach (var (gDesc, gDisp) in sortedGroups)
        {
            var sym = MaterialIsoSymbols.For(gDesc);
            var groupNode = new MaterialNodeVm(gDesc, gDisp ?? gDesc, NodeKind.Group)
            {
                SymbolText = sym.Letter,
                SymbolColor = sym.Color,
            };
            foreach (var (sDesc, sDisp) in sortedSubGroups
                         .Where(s => s.Descriptor.StartsWith(gDesc + ".", StringComparison.Ordinal)))
            {
                var subNode = new MaterialNodeVm(sDesc, sDisp ?? sDesc, NodeKind.SubGroup)
                {
                    // SubGroup zeigt einen kleinen Marker in der Top-Group-Farbe
                    // (kein Letter — dezenter als das volle Badge).
                    SymbolColor = sym.Color,
                };
                foreach (var (qDesc, qDisp) in sortedQualities
                             .Where(q => q.Descriptor.StartsWith(sDesc + ".", StringComparison.Ordinal)))
                {
                    subNode.Children.Add(new MaterialNodeVm(qDesc, qDisp ?? qDesc, NodeKind.Quality)
                    {
                        SymbolColor = sym.Color,
                    });
                }
                if (subNode.Children.Count > 0) groupNode.Children.Add(subNode);
            }
            RootNodes.Add(groupNode);
        }
    }

    partial void OnSelectedNodeChanged(MaterialNodeVm? value) => ApplyFilter();
    partial void OnSearchTextChanged(string value) => ApplyFilter();

    /// Wenn der User in der Tabelle ein Material klickt, soll der Tree zum
    /// passenden Quality-Knoten navigieren — Parent-Knoten expanden, Quality-
    /// Knoten markieren. Wirkt vor allem im Such-Modus, wo der Tree sonst
    /// nicht zeigt aus welcher Gruppe ein Treffer kommt.
    partial void OnSelectedMaterialChanged(ComponentTechnoRepository.MaterialDetail? value)
    {
        if (string.IsNullOrEmpty(value?.Quality)) return;
        SelectInTree(value.Quality);
    }

    private void SelectInTree(string descriptor)
    {
        foreach (var group in RootNodes)
        {
            if (descriptor != group.Descriptor
                && !descriptor.StartsWith(group.Descriptor + ".", StringComparison.Ordinal))
                continue;

            group.IsExpanded = true;
            if (descriptor == group.Descriptor) { group.IsSelected = true; return; }

            foreach (var sub in group.Children)
            {
                if (descriptor != sub.Descriptor
                    && !descriptor.StartsWith(sub.Descriptor + ".", StringComparison.Ordinal))
                    continue;

                sub.IsExpanded = true;
                if (descriptor == sub.Descriptor) { sub.IsSelected = true; return; }

                var quality = sub.Children.FirstOrDefault(q => q.Descriptor == descriptor);
                if (quality != null) { quality.IsSelected = true; return; }
            }
        }
    }

    private void ApplyFilter()
    {
        FilteredMaterials.Clear();
        IEnumerable<ComponentTechnoRepository.MaterialDetail> q = _allMaterials;

        var hasSearch = !string.IsNullOrWhiteSpace(SearchText);

        // Tree-Filter wird NUR angewandt wenn der User nicht aktiv sucht —
        // bei Sucheingabe soll global ueber alle Gruppen gesucht werden,
        // damit Treffer in Nachbar-Gruppen sichtbar bleiben.
        if (!hasSearch && SelectedNode is { } node && !string.IsNullOrEmpty(node.Descriptor))
        {
            var prefix = node.Descriptor;
            q = node.Kind == NodeKind.Quality
                ? q.Where(m => string.Equals(m.Quality, prefix, StringComparison.Ordinal))
                : q.Where(m => m.Quality != null
                               && (m.Quality == prefix
                                   || m.Quality.StartsWith(prefix + ".", StringComparison.Ordinal)));
        }

        // Such-Filter ueber StNr / DIN / EN / Trademark — case-insensitive Substring.
        if (hasSearch)
        {
            var s = SearchText.Trim();
            q = q.Where(m =>
                Contains(m.StNr, s) || Contains(m.DIN, s) || Contains(m.EN, s)
                || Contains(m.Trademark, s) || Contains(m.DisplayName, s));
        }

        foreach (var m in q.OrderBy(m => m.Quality, StringComparer.OrdinalIgnoreCase)
                           .ThenBy(m => m.StNr, StringComparer.OrdinalIgnoreCase))
            FilteredMaterials.Add(m);
    }

    private static bool Contains(string? text, string needle) =>
        text != null && text.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
}

public enum NodeKind { Group, SubGroup, Quality }

public partial class MaterialNodeVm : ObservableObject
{
    public string Descriptor { get; }
    public string Display { get; }
    public NodeKind Kind { get; }
    public ObservableCollection<MaterialNodeVm> Children { get; } = new();

    /// ISO-513-Buchstabe (P/M/K/N/S/H) — nur fuer Top-Group-Knoten gesetzt.
    public string? SymbolText { get; init; }
    /// Farbe fuer Symbol-Badge bzw. Marker-Streifen. Wird von SubGroup/Quality
    /// vom Parent-Group-Knoten geerbt.
    public string? SymbolColor { get; init; }
    public bool HasSymbol => !string.IsNullOrEmpty(SymbolText);
    public bool HasMarker => !string.IsNullOrEmpty(SymbolColor) && !HasSymbol;

    /// Two-Way-Binding zum TreeViewItem (siehe ItemContainerStyle im XAML).
    /// Wird vom VM gesetzt um nach Tabellen-Selektion den passenden Tree-Knoten
    /// zu markieren.
    [ObservableProperty] private bool isSelected;
    [ObservableProperty] private bool isExpanded;

    public MaterialNodeVm(string descriptor, string display, NodeKind kind)
    {
        Descriptor = descriptor;
        Display = display;
        Kind = kind;
    }
}

/// ISO-513-Werkstoffklassen + MDM-Erweiterungen (Graphit, Kunststoff,
/// Sonderwerkstoffe). Mapping anhand des MaterialGroup1-Descriptors:
///   1 Stahl                     → P  (blau)
///   2 Rost-/Hitzebest. Stahl    → M  (gelb)
///   3 Nickel-Kobalt-Chrom       → S  (braun-orange)
///   4 Eisenguss-Stahlguss       → K  (rot)
///   5 Aluminium                 → N  (gruen)
///   6 Nichteisenmetalle         → N  (gruen)
///   7 Titan                     → S  (braun-orange)
///   8 Graphit                   → C  (anthrazit, MDM-Eigenheit)
///   9 Kunststoffe               → O  (orange, MDM-Eigenheit)
///  10 Sonderwerkstoffe          → H  (grau)
public static class MaterialIsoSymbols
{
    public static (string Letter, string Color) For(string groupDescriptor) =>
        groupDescriptor switch
        {
            "1"  => ("P",  "#1F5DA8"),  // ISO Stahl — Blau
            "2"  => ("M",  "#F0B400"),  // ISO Edelstahl — Gelb
            "3"  => ("S",  "#C8562D"),  // ISO Heat-resistant — Braun
            "4"  => ("K",  "#CC0033"),  // ISO Gusseisen — Rot
            "5"  => ("N",  "#3CA82B"),  // ISO NE-Metall — Gruen
            "6"  => ("N",  "#3CA82B"),
            "7"  => ("S",  "#C8562D"),
            "8"  => ("C",  "#3A3A3A"),  // Graphit — Anthrazit
            "9"  => ("O",  "#E67E22"),  // Kunststoff — Orange
            "10" => ("H",  "#888888"),  // Sonder — Grau
            _    => ("",   "#999999"),
        };

    /// Resolve fuer einen vollen Quality-Pfad ("1.2.1" → Group "1" → "P"/Blau).
    /// Liefert leeren Letter + Default-Grau wenn Quality null/leer ist.
    public static (string Letter, string Color) ForQuality(string? quality)
    {
        if (string.IsNullOrEmpty(quality)) return ("", "#999999");
        var top = quality.Split('.')[0];
        return For(top);
    }
}

/// Sortiert "1", "2", "10" als 1, 2, 10 statt 1, 10, 2. Vergleicht Pfade
/// segment-weise numerisch (mit String-Fallback).
internal sealed class NumericPathComparer : IComparer<string>
{
    public static readonly NumericPathComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (x is null && y is null) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        var ax = x.Split('.');
        var ay = y.Split('.');
        for (int i = 0; i < Math.Min(ax.Length, ay.Length); i++)
        {
            var nx = int.TryParse(ax[i], out var ix);
            var ny = int.TryParse(ay[i], out var iy);
            int cmp = nx && ny
                ? ix.CompareTo(iy)
                : string.Compare(ax[i], ay[i], StringComparison.Ordinal);
            if (cmp != 0) return cmp;
        }
        return ax.Length.CompareTo(ay.Length);
    }
}
