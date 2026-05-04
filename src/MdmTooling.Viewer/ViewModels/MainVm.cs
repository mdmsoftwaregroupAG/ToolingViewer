using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MdmTooling.Data;
using MdmTooling.Data.Repositories;
using MdmTooling.Gtc.Mapping;
using MdmTooling.Viewer.Services;
using Microsoft.EntityFrameworkCore;

namespace MdmTooling.Viewer.ViewModels;

public partial class MainVm : ObservableObject
{
    public AppPaths Paths { get; }
    public AssemblyListVm List { get; }
    public CamListVm CamList { get; }
    public AssemblyDetailVm Detail { get; }
    public ComponentDetailVm Component { get; }
    public MappingEditorVm Mapping { get; }
    public MappingEditorVm AsmMapping { get; }

    /// True wenn die Viewer-App mit `--mdm-id` Startparameter aufgerufen wurde.
    /// Steuert die Sichtbarkeit des CAM-Liste-Ribbon-Tabs.
    [ObservableProperty] private bool camListVisible;

    /// Aktiver Workspace — String-Token, gebunden an die Visibility der vier
    /// Workspace-Grids im MainWindow:
    ///   "cam"             → CAM-Liste
    ///   "browser"         → Browser
    ///   "component-mapping" → Component-Mapping-Editor (über Backstage)
    ///   "assembly-mapping"  → Assembly-Mapping-Editor (über Backstage)
    [ObservableProperty] private string currentWorkspace = "browser";

    /// Backstage offen/zu — von den Activate*-Commands gesetzt damit das
    /// Backstage beim Workspace-Wechsel zugeht.
    [ObservableProperty] private bool isBackstageOpen;

    /// Tool-Workspaces (CAM-Liste, Browser) sind aktiv → Browser-/CAM-Tab im Ribbon zeigen.
    /// Bei aktivem Mapping-Workspace ausblenden, weil dann der kontextuelle Mapping-Tab regiert.
    public bool IsToolWorkspace => CurrentWorkspace is "cam" or "browser";

    /// CAM-Liste-Tab nur sichtbar wenn (a) --mdm-id gesetzt UND (b) wir nicht in einem Mapping-Workspace sind.
    public bool ShowCamListRibbonTab => CamListVisible && IsToolWorkspace;

    /// Browser-Tab sichtbar während Tool-Workspace; im Mapping-Modus versteckt.
    public bool ShowBrowserRibbonTab => IsToolWorkspace;

    /// Per-Workspace Aktiv-Flags — XAML bindet hier statt einen Converter pro
    /// Visibility zu schalten. Hält die Bindings einfach und ist im Snoop
    /// trivial zu inspizieren.
    public bool IsCamActive              => CurrentWorkspace == "cam";
    public bool IsBrowserActive          => CurrentWorkspace == "browser";
    public bool IsComponentMappingActive => CurrentWorkspace == "component-mapping";
    public bool IsAssemblyMappingActive  => CurrentWorkspace == "assembly-mapping";

    partial void OnCurrentWorkspaceChanged(string value)
    {
        OnPropertyChanged(nameof(IsToolWorkspace));
        OnPropertyChanged(nameof(ShowCamListRibbonTab));
        OnPropertyChanged(nameof(ShowBrowserRibbonTab));
        OnPropertyChanged(nameof(IsCamActive));
        OnPropertyChanged(nameof(IsBrowserActive));
        OnPropertyChanged(nameof(IsComponentMappingActive));
        OnPropertyChanged(nameof(IsAssemblyMappingActive));

        // Detail-Panel an die jetzt sichtbare Liste angleichen — sonst zeigt
        // der Viewport nach Tab-Wechsel noch das alte Tool aus der vorherigen
        // Liste.
        _ = SwitchDetailToActiveListAsync();
    }

    private Task SwitchDetailToActiveListAsync() => CurrentWorkspace switch
    {
        "cam"     when CamList.SelectedRow != null => Detail.LoadAsync(CamList.SelectedRow),
        "browser" when List.SelectedRow    != null => Detail.LoadAsync(List.SelectedRow),
        _ => Task.CompletedTask,
    };

    partial void OnCamListVisibleChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowCamListRibbonTab));
    }

    [RelayCommand] private void ActivateBrowser()
    {
        CurrentWorkspace = "browser";
        IsBackstageOpen = false;
    }

    [RelayCommand] private void ActivateCamList()
    {
        if (!CamListVisible) return;
        CurrentWorkspace = "cam";
        IsBackstageOpen = false;
    }

    [RelayCommand] private void ActivateComponentMapping()
    {
        CurrentWorkspace = "component-mapping";
        IsBackstageOpen = false;
    }

    [RelayCommand] private void ActivateAssemblyMapping()
    {
        CurrentWorkspace = "assembly-mapping";
        IsBackstageOpen = false;
    }

    /// Mapping-Kontext-Tab → Zurück zum jeweils passenden Tool-Workspace.
    /// Wenn CAM-Modus aktiv (mdm-id gesetzt) gehen wir in die CAM-Liste,
    /// sonst in den Browser. So bleibt der Kontext nach Mapping-Editor sauber.
    [RelayCommand] private void ReturnToBrowser()
    {
        CurrentWorkspace = CamListVisible ? "cam" : "browser";
    }

    [RelayCommand] private void Exit()
    {
        System.Windows.Application.Current?.Shutdown();
    }

    /// F9-Hotkey: Nullpunkt-Kreuz in beiden Viewports synchron ein/aus.
    /// Beide VMs haben separate <c>ShowOrigin</c>-Properties, der Hotkey
    /// hingegen wirkt global — angenehmer als pro Viewport separat.
    [RelayCommand] private void ToggleOrigin()
    {
        bool next = !Detail.ShowOrigin;
        Detail.ShowOrigin = next;
        Component.ShowOrigin = next;
    }

    public MainVm()
    {
        Paths = AppPaths.Load();
        var resolver = new PartFileResolver(Paths);

        MdmDbContext DbFactory()
        {
            var opt = new DbContextOptionsBuilder<MdmDbContext>()
                .UseSqlServer(Paths.ConnectionString)
                .Options;
            return new MdmDbContext(opt);
        }
        AssemblyRepository RepoFactory() => new(DbFactory());

        List = new AssemblyListVm(RepoFactory, resolver, Paths);
        CamList = new CamListVm(RepoFactory, resolver, Paths);
        Detail = new AssemblyDetailVm(RepoFactory, resolver, Paths);
        Component = new ComponentDetailVm(resolver);
        Mapping = new MappingEditorVm(Paths, DbFactory, MappingScope.Component);
        AsmMapping = new MappingEditorVm(Paths, DbFactory, MappingScope.Assembly);

        // Detail-Panel ist GETEILT zwischen Bibliothek + CAM-Liste — pro
        // Zeitpunkt darf nur die jetzt sichtbare Liste das Detail befuellen.
        // Sonst startet z.B. beim --mdm-id-Start AssemblyListVm.LoadAsync UND
        // CamListVm.RefreshAsync parallel, beide rufen Detail.LoadAsync mit
        // unterschiedlichen Rows, und beide Werkzeug-Visuals landen
        // ueberlagert in SceneItems.
        List.PropertyChanged += async (_, e) =>
        {
            if (e.PropertyName == nameof(AssemblyListVm.SelectedRow) && IsBrowserActive)
                await Detail.LoadAsync(List.SelectedRow);
        };

        CamList.PropertyChanged += async (_, e) =>
        {
            if (e.PropertyName == nameof(CamListVm.SelectedRow) && IsCamActive)
                await Detail.LoadAsync(CamList.SelectedRow);
        };

        // Selektion in der Children-Tabelle → Component-Viewer aktualisieren.
        Detail.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AssemblyDetailVm.SelectedChild))
                LoadComponentForSelection();
        };

        _ = AutoLoadAsync();
    }

    private void LoadComponentForSelection()
    {
        var row = Detail.SelectedChild;
        var mapping = TryLoadMapping();
        Component.Load(row, row?.ToolComp, mapping);
    }

    private PropertyMappingFile? TryLoadMapping()
    {
        try { return PropertyMappingLoader.Load(Paths.PropertyMapping); }
        catch { return null; }
    }

    private async Task AutoLoadAsync()
    {
        await List.LoadAsync();
        // STEP/DXF-Coverage automatisch im Hintergrund evaluieren — UI bleibt
        // responsiv, CoverageText-/DxfCoverageText-Updates fliessen ueber
        // AssemblyRowVm.PropertyChanged live ins DataGrid.
        _ = List.EvaluateAllCoverageAsync();
        await Mapping.LoadAsync();
        await AsmMapping.LoadAsync();
    }

    /// Aktiviert den CAM-Liste-Workspace synchron (setzt nur Flags / OpNo).
    /// Wird VOR Window.Show() aufgerufen, damit OnLoaded den richtigen Workspace
    /// aktiviert und der Helix-Viewport korrekt initialisiert wird.
    public void EnableCamListMode(int mdmId)
    {
        CamListVisible = true;
        CurrentWorkspace = "cam";
        CamList.OpNo = mdmId;
    }

    /// Lädt die CAM-Liste aus der DB. Async — nach Window.Show() aufrufen.
    /// STEP/DXF-Coverage wird im Anschluss als Fire-and-Forget gestartet, damit
    /// die UI sofort nutzbar bleibt waehrend die Coverage-Spalten nachfliessen.
    public async Task RefreshCamListAsync()
    {
        await CamList.RefreshAsync();
        _ = CamList.EvaluateAllCoverageAsync();
    }

    /// Bequem-Methode für die Single-Instance-IPC: aktiviert + lädt in einem Aufruf.
    public async Task ApplyMdmIdAsync(int mdmId)
    {
        EnableCamListMode(mdmId);
        await RefreshCamListAsync();
    }
}
