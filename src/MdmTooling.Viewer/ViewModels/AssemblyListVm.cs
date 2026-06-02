using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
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

    /// Aktiver Familien-/Untergruppen-Filter (Ribbon Bibliothek-Tab). Wird
    /// vom <see cref="FilterByGroupCommand"/> gesetzt; <c>null</c> = kein
    /// Familienfilter (alle Werkzeuge).
    [ObservableProperty] private ToolFamily? selectedFamily;
    [ObservableProperty] private string? selectedSubGroup;

    /// Pro Top-Familie eine Sub-Item-Liste fuer die Ribbon-DropDownButtons —
    /// identisch zur Komponenten-Bibliothek (<see cref="ComponentLibraryVm"/>),
    /// dynamisch aus <see cref="ToolTaxonomy"/> befuellt.
    public ObservableCollection<SubItemVm> SubsBohrgruppe      { get; } = new();
    public ObservableCollection<SubItemVm> SubsFraesgruppe     { get; } = new();
    public ObservableCollection<SubItemVm> SubsSpezialgruppe   { get; } = new();
    public ObservableCollection<SubItemVm> SubsDrehgruppe      { get; } = new();
    public ObservableCollection<SubItemVm> SubsWendeplatten    { get; } = new();
    public ObservableCollection<SubItemVm> SubsWerkzeughalter  { get; } = new();
    public ObservableCollection<SubItemVm> SubsVerlaengerungen { get; } = new();
    public ObservableCollection<SubItemVm> SubsZubehoerteile   { get; } = new();
    public ObservableCollection<SubItemVm> SubsMiscTools       { get; } = new();

    public AssemblyListVm(Func<AssemblyRepository> repoFactory, PartFileResolver resolver, AppPaths paths)
    {
        _repoFactory = repoFactory;
        _resolver = resolver;
        _paths = paths;
        View = CollectionViewSource.GetDefaultView(All);
        View.Filter = o => o is AssemblyRowVm r && r.MatchesFilter(SearchText, SelectedFamily, SelectedSubGroup);
    }

    partial void OnSearchTextChanged(string value) => View.Refresh();
    partial void OnSelectedFamilyChanged(ToolFamily? value) => View.Refresh();
    partial void OnSelectedSubGroupChanged(string? value) => View.Refresh();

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

            // Familien-Klassifikation aufbauen (gleiche Quelle wie die
            // Komponenten-Bibliothek) und jede Baugruppe nach ihrer
            // Schneidkomponente einsortieren.
            await ClassifyAndFillGroupsAsync(repo);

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

    /// Baut <see cref="ToolTaxonomy"/> aus den DB-ToolGroups (idempotent —
    /// die Komponenten-Bibliothek baut dieselbe Klassifikation), klassifiziert
    /// jede Baugruppe via <see cref="AssemblyClassifier"/> nach ihrer
    /// Schneidkomponente und befuellt die Ribbon-Sub-Item-Listen.
    private async Task ClassifyAndFillGroupsAsync(AssemblyRepository repo)
    {
        var groups = await repo.ListToolGroupsAsync();
        ToolTaxonomy.Build(groups);

        PropertyMappingFile mapping;
        try { mapping = PropertyMappingLoader.Load(_paths.PropertyMapping); }
        catch { mapping = new PropertyMappingFile(); }

        var childrenByAsm = (await repo.LoadAllChildGroupsAsync())
            .GroupBy(c => c.AsmAutoId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<AsmChildGroup>)g.ToList());

        foreach (var row in All)
        {
            var children = childrenByAsm.TryGetValue(row.Source.Auto_ID, out var cs)
                ? cs : Array.Empty<AsmChildGroup>();
            var (family, sub) = AssemblyClassifier.ClassifyAssembly(
                row.Source.GroupId, row.Source.SubGroup, children, mapping);
            row.Family = family;
            row.SubGroup = sub;
        }

        FillSubsCollection(SubsBohrgruppe,      ToolFamily.Bohrgruppe);
        FillSubsCollection(SubsFraesgruppe,     ToolFamily.Fraesgruppe);
        FillSubsCollection(SubsSpezialgruppe,   ToolFamily.Spezialgruppe);
        FillSubsCollection(SubsDrehgruppe,      ToolFamily.Drehgruppe);
        FillSubsCollection(SubsWendeplatten,    ToolFamily.Wendeplatten);
        FillSubsCollection(SubsWerkzeughalter,  ToolFamily.Werkzeughalter);
        FillSubsCollection(SubsVerlaengerungen, ToolFamily.Verlaengerungen);
        FillSubsCollection(SubsZubehoerteile,   ToolFamily.Zubehoerteile);
        FillSubsCollection(SubsMiscTools,       ToolFamily.MiscTools);

        // Rows wurden vor der Klassifikation in All eingefuegt (Family=null).
        // Falls beim Neuladen schon ein Familienfilter aktiv ist, wuerde die
        // Liste sonst leer bleiben — jetzt gegen die klassifizierten Rows neu
        // filtern.
        View.Refresh();
    }

    /// Befuellt eine Ribbon-Sub-Item-Liste — 1:1 wie
    /// <see cref="ComponentLibraryVm"/>: "Alle &lt;Familie&gt;" als Top-only-
    /// Filter, danach die Sub-Aggregat-Namen aus der Taxonomie mit Icon.
    private void FillSubsCollection(ObservableCollection<SubItemVm> target, ToolFamily family)
    {
        target.Clear();
        var familyToken = family.ToString();
        var familyName = family.DisplayName();

        target.Add(new SubItemVm
        {
            Name = $"Alle {familyName}",
            CommandParam = $"{familyToken}|",
            Icon = null,
            Command = FilterByGroupCommand,
        });

        foreach (var sub in ToolTaxonomy.GetSubs(family).OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
        {
            var iconKey = ToolTaxonomy.GetIconKey(sub);
            var icon = Application.Current?.TryFindResource(iconKey) as ImageSource;
            target.Add(new SubItemVm
            {
                Name = sub,
                CommandParam = $"{familyToken}|{sub}",
                Icon = icon,
                Command = FilterByGroupCommand,
            });
        }
    }

    /// Filter-Command. Param-Format: "Family" (Top-only) oder "Family|Sub".
    /// Identisch zu <see cref="ComponentLibraryVm"/>.
    [RelayCommand]
    private void FilterByGroup(string? param)
    {
        if (string.IsNullOrEmpty(param))
        {
            SelectedFamily = null;
            SelectedSubGroup = null;
            return;
        }
        var parts = param.Split('|', 2);
        var topToken = parts[0];
        var subToken = parts.Length > 1 ? parts[1] : "";

        if (!Enum.TryParse<ToolFamily>(topToken, ignoreCase: true, out var fam))
        {
            SelectedFamily = null;
            SelectedSubGroup = null;
            return;
        }

        SelectedFamily = fam;
        SelectedSubGroup = string.IsNullOrEmpty(subToken) ? null : subToken;
    }

    /// "Zeige alle Werkzeuge" — hebt Familien-/Untergruppen-Filter UND
    /// Textsuche auf, sodass die komplette Baugruppen-Liste sichtbar ist.
    [RelayCommand]
    private void ShowAllTools()
    {
        SelectedFamily = null;
        SelectedSubGroup = null;
        SearchText = "";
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
