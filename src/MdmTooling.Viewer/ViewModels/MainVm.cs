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
    public CursorPositionVm Cursor { get; } = new();
    public ComponentDetailVm Component { get; }
    public MappingEditorVm Mapping { get; }
    public MappingEditorVm AsmMapping { get; }
    public ComponentLibraryVm ComponentLibrary { get; }
    /// Eigene <see cref="ComponentDetailVm"/>-Instanz fuer den Bibliotheks-
    /// Workspace. Notwendig weil WPF-Visual3D-Items nur EINEN Parent
    /// haben duerfen — der Tool-Workspace-Component-VM (<see cref="Component"/>)
    /// haengt im ToolWorkspaceView, dieser hier im ComponentLibraryView.
    public ComponentDetailVm LibraryComponent { get; }

    /// True wenn die Viewer-App mit `--mdm-id` Startparameter aufgerufen wurde.
    /// Steuert die Sichtbarkeit des CAM-Liste-Ribbon-Tabs.
    [ObservableProperty] private bool camListVisible;

    /// Aktiver Workspace — String-Token, gebunden an die Visibility der
    /// Workspace-Grids im MainWindow:
    ///   "cam"               → CAM-Liste
    ///   "browser"           → Baugruppen-Browser
    ///   "components"        → Komponenten-Bibliothek
    ///   "component-mapping" → Component-Mapping-Editor (über Backstage)
    ///   "assembly-mapping"  → Assembly-Mapping-Editor (über Backstage)
    [ObservableProperty] private string currentWorkspace = "browser";

    /// Backstage offen/zu — von den Activate*-Commands gesetzt damit das
    /// Backstage beim Workspace-Wechsel zugeht.
    [ObservableProperty] private bool isBackstageOpen;

    /// True wenn der gemeinsame <c>ToolWorkspaceView</c> (Browser + CAM-Liste,
    /// teilen sich EIN Viewport-Paar) gerendert werden soll.
    /// NICHT identisch zu "alle Haupt-Tabs sichtbar" — die
    /// Komponenten-Bibliothek hat eine eigene View mit eigenem Viewport,
    /// daher gehoert "components" nicht hierher.
    public bool IsToolWorkspace => CurrentWorkspace is "cam" or "browser";

    /// True solange wir in einem Mapping-Editor stecken — dann sollen die
    /// Haupt-Tabs (Bibliothek / CAM / Komponenten) ausgeblendet sein, weil
    /// der kontextuelle Mapping-Tab regiert.
    public bool IsMappingWorkspace => IsComponentMappingActive || IsAssemblyMappingActive;

    /// CAM-Liste-Tab nur sichtbar wenn (a) --mdm-id gesetzt UND (b) wir nicht in einem Mapping-Workspace sind.
    public bool ShowCamListRibbonTab => CamListVisible && !IsMappingWorkspace;

    /// Browser-Tab sichtbar wann immer kein Mapping-Editor offen ist.
    public bool ShowBrowserRibbonTab => !IsMappingWorkspace;

    /// Komponenten-Bibliothek-Tab — gleiche Sicht-Klammer wie Browser/CAM.
    public bool ShowComponentLibraryRibbonTab => !IsMappingWorkspace;

    /// Per-Workspace Aktiv-Flags — XAML bindet hier statt einen Converter pro
    /// Visibility zu schalten. Hält die Bindings einfach und ist im Snoop
    /// trivial zu inspizieren.
    public bool IsCamActive              => CurrentWorkspace == "cam";
    public bool IsBrowserActive          => CurrentWorkspace == "browser";
    public bool IsComponentLibraryActive => CurrentWorkspace == "components";
    public bool IsComponentMappingActive => CurrentWorkspace == "component-mapping";
    public bool IsAssemblyMappingActive  => CurrentWorkspace == "assembly-mapping";

    partial void OnCurrentWorkspaceChanged(string value)
    {
        OnPropertyChanged(nameof(IsToolWorkspace));
        OnPropertyChanged(nameof(IsMappingWorkspace));
        OnPropertyChanged(nameof(ShowCamListRibbonTab));
        OnPropertyChanged(nameof(ShowBrowserRibbonTab));
        OnPropertyChanged(nameof(ShowComponentLibraryRibbonTab));
        OnPropertyChanged(nameof(IsCamActive));
        OnPropertyChanged(nameof(IsBrowserActive));
        OnPropertyChanged(nameof(IsComponentLibraryActive));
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

    /// Komponenten-Bibliothek aktivieren. Die DB-Daten werden beim
    /// App-Start in <see cref="AutoLoadAsync"/> vorgeladen, also ist
    /// die Liste hier in der Regel schon bestueckt. Fallback-Lade-Aufruf
    /// fuer den Fall dass der Erst-Load gescheitert ist (DB temporaer
    /// nicht erreichbar) — User kann ueber den Tab dann erneut versuchen.
    [RelayCommand] private void ActivateComponentLibrary()
    {
        CurrentWorkspace = "components";
        IsBackstageOpen = false;
        if (ComponentLibrary.All.Count == 0)
            _ = ComponentLibrary.LoadAsync();
    }

    /// Vom "In Komponenten-Bibliothek anzeigen"-Kontextmenue der Bauteile-
    /// Tabelle aufgerufen. Wartet falls noetig den initialen Library-Load
    /// ab, resettet Suchfeld + Kategorie-Filter (sonst koennte die
    /// gewuenschte Zeile gefiltert sein), selektiert die Row mit der
    /// passenden ManufactId und wechselt in den Components-Workspace.
    public async Task ShowComponentInLibraryAsync(string compId)
    {
        if (string.IsNullOrWhiteSpace(compId)) return;
        if (ComponentLibrary.All.Count == 0)
            await ComponentLibrary.LoadAsync();

        ComponentLibrary.SelectedFamily = null;
        ComponentLibrary.SelectedSubGroup = null;
        ComponentLibrary.SearchText = "";

        // Synthetic-Copy-Suffix "~N" stripen — die DB hat nur den Basis-
        // Eintrag, die Wendeplatten-Kopien sind synthetic.
        var key = compId.Trim();
        var sep = key.IndexOf('~');
        if (sep > 0) key = key.Substring(0, sep);
        var row = ComponentLibrary.All.FirstOrDefault(r =>
            string.Equals(r.ManufactId, key, StringComparison.OrdinalIgnoreCase));
        if (row != null)
            ComponentLibrary.SelectedRow = row;

        CurrentWorkspace = "components";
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
        // Body-Farb-Overrides aus body_colors.json laden (lazy beim
        // ersten Lookup); muss VOR den Detail-VMs initialisiert sein,
        // weil deren Auto-Load bereits BuildBodiesVisual ruft.
        BodyColorOverrides.Initialize(Paths.BodyColorOverrides);
        var resolver = new PartFileResolver(Paths);

        MdmDbContext DbFactory()
        {
            var opt = new DbContextOptionsBuilder<MdmDbContext>()
                .UseSqlServer(Paths.ConnectionString, o => o.UseCompatibilityLevel(120))
                .Options;
            return new MdmDbContext(opt);
        }
        AssemblyRepository RepoFactory() => new(DbFactory());

        List = new AssemblyListVm(RepoFactory, resolver, Paths);
        CamList = new CamListVm(RepoFactory, resolver, Paths);
        Detail = new AssemblyDetailVm(RepoFactory, DbFactory, resolver, Paths);
        Component = new ComponentDetailVm(resolver);
        Mapping = new MappingEditorVm(Paths, DbFactory, MappingScope.Component);
        AsmMapping = new MappingEditorVm(Paths, DbFactory, MappingScope.Assembly);
        ComponentLibrary = new ComponentLibraryVm(DbFactory, Paths);
        LibraryComponent = new ComponentDetailVm(resolver);

        // "Gehe zu Baugruppe" aus dem Baugruppen-Tab der Komponenten-
        // Bibliothek: wechselt auf Browser-Workspace und selektiert die
        // Assembly via Manufact_ID. Falls die Liste noch nicht geladen ist,
        // triggert ListVm.LoadAsync() vorher.
        ComponentLibrary.Tabs.Assemblies.NavigateToAssembly = asmId =>
            _ = NavigateToAssemblyAsync(asmId);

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

        // Selektion in der Komponenten-Bibliothek → Library-Viewport aktualisieren.
        // Der LibraryComponent-VM ist eine eigene Instanz — getrennt vom
        // Tool-Workspace-Component-VM damit beide Viewports parallel
        // existieren koennen ohne Visual3D-Reparenting-Probleme.
        ComponentLibrary.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ComponentLibraryVm.SelectedRow))
                LoadLibraryComponentForSelection();
        };

        _ = AutoLoadAsync();
    }

    private void LoadComponentForSelection()
    {
        var row = Detail.SelectedChild;
        var mapping = TryLoadMapping();
        Component.Load(row, row?.ToolComp, mapping);
    }

    /// Adapter-Loader: aus einer ComponentLibrary-Zeile (reine ToolComp-Daten,
    /// kein Assembly-Kontext) wird eine <see cref="ChildRowVm"/> on-the-fly
    /// gebaut, sodass <see cref="ComponentDetailVm.Load"/> ohne Aenderung
    /// wiederverwendet werden kann. ChildRowVm hat init-Properties — die
    /// Felder die Component-Detail-VM nicht braucht (HasStep/HasMesh/HasDxf,
    /// PosIndex, Copy etc.) bleiben default.
    private void LoadLibraryComponentForSelection()
    {
        var row = ComponentLibrary.SelectedRow;
        if (row is null) { LibraryComponent.Load(null, null, null); return; }

        var mapping = TryLoadMapping();
        var child = new ChildRowVm
        {
            CompId = row.ManufactId,
            GroupNo = row.Source.GroupId,
            SubGroup = row.Source.SubGroup,
            Description = row.Description,
            ToolComp = row.Source,
        };
        LibraryComponent.Load(child, row.Source, mapping);
    }

    private PropertyMappingFile? TryLoadMapping()
    {
        try { return PropertyMappingLoader.Load(Paths.PropertyMapping); }
        catch { return null; }
    }

    /// Wechselt auf Browser-Workspace und setzt SelectedRow auf die
    /// gesuchte Asm. Detail.LoadAsync wird vom List.PropertyChanged-Handler
    /// (s. Constructor) erledigt — KEIN expliziter Aufruf hier, sonst wuerde
    /// das Mesh zweifach in SceneItems landen.
    /// CurrentWorkspace MUSS vor SelectedRow gesetzt werden, sonst skippt
    /// der Handler wegen IsBrowserActive=false.
    /// Falls SelectedRow bereits = hit war, feuert kein PropertyChanged →
    /// dann reicht der bereits geladene Detail-State (kein Reload noetig).
    private async Task NavigateToAssemblyAsync(string asmManufactId)
    {
        if (string.IsNullOrWhiteSpace(asmManufactId)) return;
        var trimmed = asmManufactId.Trim();

        CurrentWorkspace = "browser";

        if (List.All.Count == 0)
            await List.LoadAsync();

        var hit = List.All.FirstOrDefault(r =>
            string.Equals(r.ManufactId?.Trim(), trimmed, StringComparison.OrdinalIgnoreCase));
        if (hit is null) return;

        List.SelectedRow = hit;
    }

    private async Task AutoLoadAsync()
    {
        await List.LoadAsync();
        // STEP/DXF-Coverage automatisch im Hintergrund evaluieren — UI bleibt
        // responsiv, CoverageText-/DxfCoverageText-Updates fliessen ueber
        // AssemblyRowVm.PropertyChanged live ins DataGrid.
        _ = List.EvaluateAllCoverageAsync();
        // Komponenten-Bibliothek parallel im Hintergrund laden, damit der
        // Tab beim ersten Wechsel sofort bestueckt ist.
        _ = ComponentLibrary.LoadAsync();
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

    /// HTML-Datenblatt fuer das aktuell in der CAM-Liste selektierte Werkzeug.
    /// Triggert <see cref="AssemblyDetailVm.ExportHtmlAsync"/> mit der T-Nr
    /// aus <see cref="CamListVm.SelectedRow"/>, sodass der Hero die T-Nummer
    /// als Pill anzeigt.
    [RelayCommand]
    private Task ExportCamHtmlAsync()
    {
        var row = CamList.SelectedRow;
        if (row is null) return Task.CompletedTask;
        var tno = row.CamTNo?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Detail.ExportHtmlAsync(tno);
    }
}
