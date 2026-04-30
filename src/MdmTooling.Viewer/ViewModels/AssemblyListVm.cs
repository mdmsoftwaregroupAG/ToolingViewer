using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MdmTooling.Data.Repositories;
using MdmTooling.Viewer.Services;

namespace MdmTooling.Viewer.ViewModels;

public partial class AssemblyListVm : ObservableObject
{
    private readonly Func<AssemblyRepository> _repoFactory;
    private readonly PartFileResolver _resolver;

    public ObservableCollection<AssemblyRowVm> All { get; } = new();
    public ICollectionView View { get; }

    [ObservableProperty] private AssemblyRowVm? selectedRow;
    [ObservableProperty] private string searchText = "";
    [ObservableProperty] private string statusText = "";

    public AssemblyListVm(Func<AssemblyRepository> repoFactory, PartFileResolver resolver)
    {
        _repoFactory = repoFactory;
        _resolver = resolver;
        View = CollectionViewSource.GetDefaultView(All);
        View.Filter = o => o is AssemblyRowVm r && r.MatchesFilter(SearchText);
    }

    partial void OnSearchTextChanged(string value) => View.Refresh();

    [RelayCommand]
    public async Task LoadAsync()
    {
        StatusText = "Loading...";
        try
        {
            var repo = _repoFactory();
            var rows = await repo.ListAsync();
            All.Clear();
            foreach (var r in rows) All.Add(new AssemblyRowVm(r));
            StatusText = $"{All.Count} assemblies loaded.";

            // Auto-Select erste Zeile — Detail-Panel und Viewport laden direkt
            // ohne User-Klick. PropertyChanged-Hook in MainVm triggert
            // Detail.LoadAsync(SelectedRow).
            if (All.Count > 0)
                SelectedRow = All[0];
        }
        catch (Exception ex)
        {
            StatusText = "DB error: " + ex.Message;
        }
    }

    /// Computes STEP-coverage for every loaded assembly in one batch.
    /// Runs sequentially against the DB to avoid context contention.
    [RelayCommand]
    public async Task EvaluateAllCoverageAsync()
    {
        StatusText = "Evaluating STEP coverage...";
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
                row.CoverageEvaluated = true;
            }
            catch
            {
                row.CoverageEvaluated = true;
            }
            done++;
            if (done % 5 == 0)
                StatusText = $"Evaluated {done}/{All.Count} ...";
        }
        int stepFull = All.Count(r => r.ChildrenWithStep == r.ChildrenCount && r.ChildrenCount > 0);
        int dxfFull  = All.Count(r => r.ChildrenWithDxf == r.ChildrenCount && r.ChildrenCount > 0);
        StatusText = $"STEP: {stepFull}/{All.Count} komplett   |   DXF: {dxfFull}/{All.Count} komplett";
    }
}
