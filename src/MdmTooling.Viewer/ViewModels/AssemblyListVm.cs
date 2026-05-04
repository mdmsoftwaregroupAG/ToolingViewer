using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MdmTooling.Data.Repositories;
using MdmTooling.Gtc.Mapping;
using MdmTooling.Viewer.Services;

namespace MdmTooling.Viewer.ViewModels;

public partial class AssemblyListVm : ObservableObject
{
    private readonly Func<AssemblyRepository> _repoFactory;
    private readonly PartFileResolver _resolver;
    private readonly AppPaths _paths;

    public ObservableCollection<AssemblyRowVm> All { get; } = new();
    public ICollectionView View { get; }

    [ObservableProperty] private AssemblyRowVm? selectedRow;
    [ObservableProperty] private string searchText = "";
    [ObservableProperty] private string statusText = "";

    public AssemblyListVm(Func<AssemblyRepository> repoFactory, PartFileResolver resolver, AppPaths paths)
    {
        _repoFactory = repoFactory;
        _resolver = resolver;
        _paths = paths;
        View = CollectionViewSource.GetDefaultView(All);
        View.Filter = o => o is AssemblyRowVm r && r.MatchesFilter(SearchText);
    }

    partial void OnSearchTextChanged(string value) => View.Refresh();

    [RelayCommand]
    public async Task LoadAsync()
    {
        StatusText = "Lade ...";
        try
        {
            var repo = _repoFactory();
            var rows = await repo.ListAsync();
            All.Clear();
            foreach (var r in rows) All.Add(new AssemblyRowVm(r));
            StatusText = $"{All.Count} Baugruppen geladen.";

            // Auto-Select erste Zeile — Detail-Panel und Viewport laden direkt
            // ohne User-Klick. PropertyChanged-Hook in MainVm triggert
            // Detail.LoadAsync(SelectedRow).
            if (All.Count > 0)
                SelectedRow = All[0];
        }
        catch (Exception ex)
        {
            StatusText = "DB-Fehler: " + ex.Message;
        }
    }

    /// Computes STEP-coverage for every loaded assembly in one batch.
    /// Runs sequentially against the DB to avoid context contention.
    [RelayCommand]
    public async Task EvaluateAllCoverageAsync()
    {
        StatusText = "Werte STEP-Abdeckung aus ...";
        // Mapping einmal pro Lauf laden — beim Coverage-Check fuer jede Row
        // werden alle Children gegen das Mapping geprueft.
        PropertyMappingFile mapping;
        try { mapping = PropertyMappingLoader.Load(_paths.PropertyMapping); }
        catch { mapping = new PropertyMappingFile(); }

        int done = 0;
        foreach (var row in All)
        {
            try
            {
                var repo = _repoFactory();
                var loaded = await repo.LoadAsync(row.ManufactId);
                if (loaded is null) { row.CoverageEvaluated = true; continue; }
                row.ChildrenCount = loaded.Children.Count;
                row.ChildrenWithStep = loaded.Children.Count(c => _resolver.FindStepFile(c.CompId) != null);
                row.ChildrenWithDxf = loaded.Children.Count(c => _resolver.FindDxf(c.CompId) != null);
                row.MappingComplete = AreAllChildrenMapped(loaded.Children, mapping);
                row.CoverageEvaluated = true;
            }
            catch
            {
                row.CoverageEvaluated = true;
            }
            done++;
            if (done % 5 == 0)
                StatusText = $"{done}/{All.Count} ausgewertet ...";
        }
        int stepFull = All.Count(r => r.ChildrenWithStep == r.ChildrenCount && r.ChildrenCount > 0);
        int dxfFull  = All.Count(r => r.ChildrenWithDxf == r.ChildrenCount && r.ChildrenCount > 0);
        int mapFull  = All.Count(r => r.MappingComplete == true);
        StatusText = $"STEP: {stepFull}/{All.Count} komplett   |   DXF: {dxfFull}/{All.Count} komplett   |   Map: {mapFull}/{All.Count} komplett";
    }

    /// True, wenn jedes Child des Assemblies ein Mapping in property_mapping.json
    /// hat (Exact-Match `Group:Sub` oder Wildcard `Group:*`). Wendeplatten-1000:0
    /// und include_in_catalog=false-Eintraege zaehlen als gemappt — sie haben
    /// einen Eintrag, sind nur vom Catalog ausgeschlossen.
    private static bool AreAllChildrenMapped(
        IReadOnlyList<MdmTooling.Data.Repositories.AssemblyChildRow> children,
        PropertyMappingFile mapping)
    {
        foreach (var c in children)
        {
            var gm = mapping.Find(c.GroupNo, c.SubGroup);
            if (gm is null && c.Component is not null)
                gm = mapping.Find(c.Component.GroupId, c.Component.SubGroup);
            if (gm is null) return false;
        }
        return true;
    }
}
