using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MdmTooling.Data.Repositories;
using MdmTooling.Gtc.Mapping;
using MdmTooling.Viewer.Services;

namespace MdmTooling.Viewer.ViewModels;

/// CAM-Werkzeugliste — zeigt die Tools aus `Tool_NcLists` für eine bestimmte
/// MDM-Operation (`MDM_OP_NO`). Wird nur sichtbar wenn die Viewer-App mit dem
/// Startparameter `--mdm-id <n>` aufgerufen wurde. Reihenfolge: T_NO aufsteigend
/// (= Reihenfolge der Werkzeuge im NC-Programm).
public partial class CamListVm : ObservableObject
{
    private readonly Func<AssemblyRepository> _repoFactory;
    private readonly PartFileResolver _resolver;
    private readonly AppPaths _paths;

    public ObservableCollection<AssemblyRowVm> All { get; } = new();
    public ICollectionView View { get; }

    [ObservableProperty] private AssemblyRowVm? selectedRow;
    [ObservableProperty] private string searchText = "";
    [ObservableProperty] private string statusText = "";
    [ObservableProperty] private int? opNo;

    public string Header => OpNo is { } n ? $"CAM-Liste (MDM-OP {n})" : "CAM-Liste";

    public CamListVm(Func<AssemblyRepository> repoFactory, PartFileResolver resolver, AppPaths paths)
    {
        _repoFactory = repoFactory;
        _resolver = resolver;
        _paths = paths;
        View = CollectionViewSource.GetDefaultView(All);
        View.Filter = o => o is AssemblyRowVm r && r.MatchesFilter(SearchText);
    }

    partial void OnSearchTextChanged(string value) => View.Refresh();
    partial void OnOpNoChanged(int? value) => OnPropertyChanged(nameof(Header));

    /// Setzt die OP-No und lädt die zugehörigen Tools. Wird beim Start aus den
    /// Args aufgerufen UND wenn die App eine zweite Instanz mit anderen Args
    /// empfängt (Single-Instance-IPC).
    public async Task SetOpNoAsync(int opNo)
    {
        OpNo = opNo;
        await RefreshAsync();
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (OpNo is not { } n)
        {
            StatusText = "Keine MDM-OP angegeben.";
            All.Clear();
            return;
        }

        StatusText = $"Lade CAM-Liste für MDM-OP {n} ...";
        try
        {
            var repo = _repoFactory();
            var entries = await repo.LoadByOpNoAsync(n);
            All.Clear();
            int withAsm = 0;
            foreach (var e in entries)
            {
                if (e.Assembly is null) continue; // Eintrag ohne passende Assembly im DB → skip
                var row = new AssemblyRowVm(e.Assembly)
                {
                    CamTNo = e.T_NO,
                    CamIndexNo = e.IndexNo,
                    CamOrderNo = e.OrderNo,
                    CamDescription = e.CamDescription,
                };
                All.Add(row);
                withAsm++;
            }
            StatusText = $"MDM-OP {n}: {withAsm}/{entries.Count} Tools geladen.";

            // Auto-Select erstes Werkzeug — direkt Detail-Panel laden ohne User-Klick.
            if (All.Count > 0)
                SelectedRow = All[0];
        }
        catch (Exception ex)
        {
            StatusText = "DB-Fehler: " + ex.Message;
        }
    }

    /// Wie in AssemblyListVm — STEP/DXF-Coverage für jede Zeile evaluieren.
    [RelayCommand]
    public async Task EvaluateAllCoverageAsync()
    {
        if (All.Count == 0) return;
        StatusText = "Werte STEP-Abdeckung aus ...";
        // Mapping einmal pro Lauf laden — gleiche Logik wie AssemblyListVm.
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
            catch { row.CoverageEvaluated = true; }
            done++;
            if (done % 5 == 0)
                StatusText = $"{done}/{All.Count} ausgewertet ...";
        }
        StatusText = $"MDM-OP {OpNo}: {All.Count} Tools, STEP/DXF/Mapping-Check fertig.";
    }

    /// True wenn jedes Child ein Mapping in property_mapping.json hat. Identisch
    /// zu AssemblyListVm.AreAllChildrenMapped — bewusste Code-Duplikation, weil
    /// die zwei Listen-VMs ansonsten unabhaengig laufen.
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
