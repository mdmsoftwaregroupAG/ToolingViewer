using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MdmTooling.Data;
using MdmTooling.Gtc.Mapping;
using MdmTooling.Viewer.Services;
using Microsoft.EntityFrameworkCore;

namespace MdmTooling.Viewer.ViewModels;

/// Komponenten-Bibliothek: laedt alle <see cref="MdmTooling.Data.Entities.ToolComp"/>-
/// Records aus der DB. Die Klassifikation in Top-Familie + Sub-Gruppe
/// kommt aus der DB-Tabelle <c>ToolGroups</c> (Header-Zeilen mit
/// "Gruppe: <Name>" definieren Top-Familien-Bereiche, Detail-Zeilen
/// dazwischen sind die Sub-Gruppen). Sub-Items in den Ribbon-DropDowns
/// werden dynamisch aus diesen DB-Daten gefuellt — keine JSON, kein
/// hardcoded XAML.
public partial class ComponentLibraryVm : ObservableObject
{
    private readonly Func<MdmDbContext> _dbFactory;
    private readonly AppPaths _paths;
    private PropertyMappingFile? _mapping;

    public ObservableCollection<ComponentRowVm> All { get; } = new();
    public ICollectionView View { get; }

    /// Filter-Sektion oberhalb der Tabelle (Bemassungsskizze + Sub-Combo +
    /// Property-Inputs). Wird vom <see cref="ComponentLibraryView"/>
    /// gerendert. Aenderungen triggern via <see cref="ComponentFilterVm.FilterChanged"/>
    /// einen <see cref="View"/>.Refresh, sodass das DataGrid live filtert.
    public ComponentFilterVm Filter { get; } = new();

    /// Detail-Tabs rechts unten: Eigenschaften / Verwendung / Historie /
    /// NC-Listen. Bei jedem Wechsel in <see cref="SelectedRow"/> wird
    /// <see cref="ComponentInfoTabsVm.LoadForAsync"/> getriggert.
    public ComponentInfoTabsVm Tabs { get; }

    [ObservableProperty] private ComponentRowVm? selectedRow;
    [ObservableProperty] private string searchText = "";
    [ObservableProperty] private ToolFamily? selectedFamily;
    [ObservableProperty] private string? selectedSubGroup;
    [ObservableProperty] private string statusText = "";

    /// View setzt diesen Callback in OnLoaded — er rendert das aktive
    /// Library-Viewport in eine BitmapSource (Top-View + weiss). Wird vom
    /// HTML-Datenblatt-Export genutzt; Live-Snapshot enthaelt die volle
    /// Visual-Hierarchie inkl. Bemassung und Edge-Outlines im 96-DPI-
    /// Native-Look (keine fetten Off-screen-Edge-Linien).
    public Func<System.Windows.Media.Imaging.BitmapSource?>? ViewportSnapshotProvider { get; set; }

    /// Aktuell gewaehlter Detail-Typ (z.B. Schlichtfraeser/Hartmetallfraeser
    /// fuer Schaftfraeser-Aggregat). Die Combo in der Filter-Sektion setzt
    /// diesen Wert via <see cref="ComponentFilterVm.DetailTypeRequested"/>.
    /// Ist <c>null</c> wenn "Alle Typen" aktiv ist — der Filter greift dann
    /// nicht auf <c>ToolComp.GroupId</c>.
    [ObservableProperty] private int? selectedDetailMGroup;

    /// Pro Top-Familie eine ObservableCollection mit den Sub-Items —
    /// vom Ribbon-DropDownButton via <c>ItemsSource</c> gebunden.
    /// Der ItemContainerStyle generiert pro Item ein MenuItem mit
    /// <c>Header</c>, <c>Icon</c> und <c>Command</c>.
    public ObservableCollection<SubItemVm> SubsBohrgruppe      { get; } = new();
    public ObservableCollection<SubItemVm> SubsFraesgruppe     { get; } = new();
    public ObservableCollection<SubItemVm> SubsSpezialgruppe   { get; } = new();
    public ObservableCollection<SubItemVm> SubsDrehgruppe      { get; } = new();
    public ObservableCollection<SubItemVm> SubsWendeplatten    { get; } = new();
    public ObservableCollection<SubItemVm> SubsWerkzeughalter  { get; } = new();
    public ObservableCollection<SubItemVm> SubsVerlaengerungen { get; } = new();
    public ObservableCollection<SubItemVm> SubsZubehoerteile   { get; } = new();
    public ObservableCollection<SubItemVm> SubsMiscTools       { get; } = new();

    public ComponentLibraryVm(Func<MdmDbContext> dbFactory, AppPaths paths)
    {
        _dbFactory = dbFactory;
        _paths = paths;
        Tabs = new ComponentInfoTabsVm(dbFactory, paths);
        View = CollectionViewSource.GetDefaultView(All);
        View.Filter = o => o is ComponentRowVm r
            && r.MatchesFilter(SearchText, SelectedFamily, SelectedSubGroup)
            && (SelectedDetailMGroup is null || r.Source.GroupId == SelectedDetailMGroup.Value)
            && Filter.MatchesRow(r);

        // Filter-VM-Events: Property-Inputs triggern Refresh; Detail-Combo
        // triggert SelectedDetailMGroup-Setter und damit View.Refresh.
        Filter.FilterChanged += (_, _) => View.Refresh();
        Filter.DetailTypeRequested += (_, e) =>
        {
            // Combo → Library-State. Reset MGroup-Filter wenn "Alle Typen"
            // gewaehlt wurde, sonst eingrenzen auf die selektierte MGroup.
            SelectedDetailMGroup = e.MGroup;
        };
    }

    /// HTML-Datenblatt fuer die aktuell selektierte Komponente exportieren.
    /// Ribbon-Button im Komponenten-Tab. Output:
    /// <c>%USERPROFILE%\OneDrive\Documents\MY MDM\TOOLING\COMPONENTS\&lt;safe-id&gt;\datasheet.html</c>.
    [RelayCommand]
    private async Task ExportComponentHtmlAsync()
    {
        if (SelectedRow is null)
        {
            StatusText = "Keine Komponente selektiert.";
            return;
        }

        // Mapping einmalig laden — selbe Quelle wie im Properties-Tab.
        if (_mapping is null)
        {
            try { _mapping = PropertyMappingLoader.Load(_paths.PropertyMapping); }
            catch { _mapping = new PropertyMappingFile(); }
        }

        try
        {
            StatusText = "Erzeuge HTML-Datenblatt …";

            // Lookups aus Properties-Tab uebernehmen (bereits geladen) —
            // Vendor/Material/Coolant fuer Stammdaten-Dekodierung.
            var vendor   = ToVendorLookup(Tabs.Properties.VendorOptions);
            var material = ToMaterialLookup(Tabs.Properties.MaterialOptions);
            var coolant  = ToCoolantLookup(Tabs.Properties.CoolantOptions);

            var resolver = new PartFileResolver(_paths);
            var renderer = new Rendering.ComponentMeshRenderer();
            var dxfRenderer = new Rendering.DxfMeshRenderer();
            var exporter = new ComponentHtmlExporter();

            // Live-Viewport-Snapshot bevorzugt (Top + weiss + Bemassung +
            // 96-DPI-Edges). Fallback-Renderer (PRT off-screen) springt nur
            // ein wenn der Provider null oder noch nicht gerendert ist.
            var snapshot = ViewportSnapshotProvider?.Invoke();

            var path = await exporter.ExportAsync(
                SelectedRow.Source, _mapping, resolver,
                snapshot, renderer, dxfRenderer,
                vendor, material, coolant);

            StatusText = $"HTML-Datenblatt: {path}";
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path)
                {
                    UseShellExecute = true,
                });
            }
            catch { /* Browser-Open ist best-effort */ }
        }
        catch (Exception ex)
        {
            StatusText = $"HTML-Export-Fehler: {ex.Message}";
        }
    }

    private static VendorLookup ToVendorLookup(IReadOnlyList<LookupItem<int>> items) =>
        new(items.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First().Display));

    private static MaterialLookup ToMaterialLookup(IReadOnlyList<LookupItem<int>> items) =>
        new(items.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First().Display));

    private static CoolantLookup ToCoolantLookup(IReadOnlyList<LookupItem<int>> items) =>
        new(items.GroupBy(i => (short)i.Id).ToDictionary(g => g.Key, g => g.First().Display));

    public string FilterStatusText
    {
        get
        {
            if (SelectedFamily is null) return "Alle";
            var top = SelectedFamily.Value.DisplayName();
            if (SelectedSubGroup is null) return top;
            if (SelectedSubGroup == "") return $"{top} › Sonstige";
            return $"{top} › {SelectedSubGroup}";
        }
    }

    partial void OnSearchTextChanged(string value) => View.Refresh();

    partial void OnSelectedFamilyChanged(ToolFamily? value)
    {
        ReconfigureFilter();
        View.Refresh();
        OnPropertyChanged(nameof(FilterStatusText));
    }

    partial void OnSelectedSubGroupChanged(string? value)
    {
        // Sub-Wechsel im Ribbon → Detail-MGroup-Filter zuruecksetzen, sonst
        // bleibt z.B. ein "Hartmetallfraeser"-Filter beim Wechsel auf
        // Kugelfraeser haengen und die Liste ist unerwartet leer.
        SelectedDetailMGroup = null;
        ReconfigureFilter();
        View.Refresh();
        OnPropertyChanged(nameof(FilterStatusText));
    }

    partial void OnSelectedDetailMGroupChanged(int? value)
    {
        View.Refresh();
    }

    /// Bei jedem Selection-Wechsel im Komponenten-DataGrid die 4 Detail-
    /// Tabs neu laden. Async-Fire-and-Forget: die Tabs zeigen ihren
    /// IsLoading-Spinner waehrend die DB-Roundtrips laufen, der UI-Thread
    /// bleibt responsive. Exceptions werden in den Sub-VMs ge-catched +
    /// als StatusText angezeigt — daher kein await noetig.
    partial void OnSelectedRowChanged(ComponentRowVm? value)
    {
        _ = Tabs.LoadForAsync(value);
    }

    /// Sammelt alle GroupMappings + die MGroups der aktiven Sub-Aggregat
    /// und gibt sie an die Filter-VM weiter. Damit:
    ///  - Detail-Typ-Combo (links oben in der Filter-Sektion) bekommt die
    ///    Liste der MGroups, fuer die <see cref="ToolDetailTypes"/> einen
    ///    Anzeigenamen kennt — leer wenn nichts gepflegt ist (Combo wird
    ///    dann ausgeblendet).
    ///  - Property-Filter-Inputs werden aus der Union der ISO-Codes
    ///    aller relevanten Mappings gebaut.
    private void ReconfigureFilter()
    {
        IEnumerable<ComponentRowVm> rowsInScope = All;
        if (SelectedFamily is { } fam) rowsInScope = rowsInScope.Where(r => r.Family == fam);
        if (!string.IsNullOrEmpty(SelectedSubGroup))
            rowsInScope = rowsInScope.Where(r =>
                string.Equals(r.SubGroup, SelectedSubGroup, StringComparison.OrdinalIgnoreCase));

        var rowsList = rowsInScope.ToList();

        var mappings = rowsList
            .Select(r => r.GroupMapping)
            .OfType<GroupMapping>()
            .Distinct()
            .ToList();

        // Aggregat-MGroups: bevorzugt aus der Taxonomie-Definition (deckt
        // auch MGroups ohne ToolGroups-Description, z.B. 106 fuer Schaft-
        // fraeser); Fallback auf die in den Rows tatsaechlich vorhandenen
        // GroupIds, falls die Aggregat-Definition leer ist.
        IReadOnlyList<int> aggregateMGroups = !string.IsNullOrEmpty(SelectedSubGroup)
            ? ToolTaxonomy.GetMGroupsForSub(SelectedSubGroup)
            : Array.Empty<int>();
        if (aggregateMGroups.Count == 0)
            aggregateMGroups = rowsList.Select(r => r.Source.GroupId).Distinct().OrderBy(x => x).ToList();

        Filter.Configure(SelectedFamily, SelectedSubGroup, SelectedDetailMGroup, aggregateMGroups, mappings);
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        StatusText = "Lade ...";
        try
        {
            await using var db = _dbFactory();
            var comps     = await db.ToolComps.AsNoTracking().ToListAsync();
            var groups    = await db.ToolGroups.AsNoTracking().ToListAsync();
            // ToolPropText: Detail-Typ-Klassifikation (z.B. Schlichtfraeser/
            // Hartmetallfraeser fuer Schaftfraeser-Aggregat). Fehlertolerant
            // — wenn die Tabelle nicht existiert oder leer ist, bleibt die
            // Detail-Combo in der Filter-Sektion einfach ausgeblendet.
            List<MdmTooling.Data.Entities.ToolPropText> propTexts;
            try { propTexts = await db.ToolPropTexts.AsNoTracking().ToListAsync(); }
            catch { propTexts = new(); }

            // 1. Klassifikatoren aus DB aufbauen — Header-Zeilen
            //    "Gruppe: <Name>" markieren Top-Familien-Bereiche.
            ToolTaxonomy.Build(groups);
            ToolDetailTypes.Build(propTexts);

            // 2. Sub-Item-Listen pro Familie befuellen — fuer die Ribbon-
            //    DropDown-MenuItems (dynamisch aus DB-Descriptions).
            FillSubsCollection(SubsBohrgruppe,      ToolFamily.Bohrgruppe);
            FillSubsCollection(SubsFraesgruppe,     ToolFamily.Fraesgruppe);
            FillSubsCollection(SubsSpezialgruppe,   ToolFamily.Spezialgruppe);
            FillSubsCollection(SubsDrehgruppe,      ToolFamily.Drehgruppe);
            FillSubsCollection(SubsWendeplatten,    ToolFamily.Wendeplatten);
            FillSubsCollection(SubsWerkzeughalter,  ToolFamily.Werkzeughalter);
            FillSubsCollection(SubsVerlaengerungen, ToolFamily.Verlaengerungen);
            FillSubsCollection(SubsZubehoerteile,   ToolFamily.Zubehoerteile);
            FillSubsCollection(SubsMiscTools,       ToolFamily.MiscTools);

            // 3. Mapping-File laden (fuer gtc_class_id-Heuristik-Fallback,
            //    falls eine ToolComp keinen ToolGroups-Eintrag hat).
            //    Auf _mapping cachen — die Filter-VM braucht das Mapping
            //    spaeter beim Sub-Gruppen-Wechsel zur Property-Aufloesung.
            try { _mapping = PropertyMappingLoader.Load(_paths.PropertyMapping); }
            catch { _mapping = null; }

            All.Clear();
            foreach (var c in comps
                         .OrderBy(c => c.GroupId)
                         .ThenBy(c => c.SubGroup)
                         .ThenBy(c => c.Manufact_ID))
            {
                GroupMapping? gm = null;
                if (_mapping != null)
                {
                    var key = $"{c.GroupId}:{c.SubGroup}";
                    var wildcardKey = $"{c.GroupId}:*";
                    if (!_mapping.Groups.TryGetValue(key, out gm))
                        _mapping.Groups.TryGetValue(wildcardKey, out gm);
                }
                var (family, sub) = ToolTaxonomy.Classify(gm, c);
                All.Add(new ComponentRowVm(c, sub, family, sub, gm));
            }

            // Diagnose: pro Top-Familie wie viele Komponenten gelandet
            // sind. Wenn z.B. "Drehgruppe: 0" steht, ist die Klassifikation
            // falsch — vermutlich fehlt ein "Gruppe: Dreh*"-Header in
            // der ToolGroups-Tabelle oder die MGroup-Bereiche passen nicht.
            var counts = All.GroupBy(r => r.Family).ToDictionary(g => g.Key, g => g.Count());
            var fams = Enum.GetValues<ToolFamily>()
                .Select(f => $"{f.DisplayName()}: {(counts.TryGetValue(f, out var n) ? n : 0)}");
            StatusText = $"{All.Count} Komponenten · {string.Join(" · ", fams)}";

            if (All.Count > 0 && SelectedRow == null)
                SelectedRow = All.FirstOrDefault();

            // Initiale Filter-Sektion-Konfiguration — Diagramm + Subs
            // erscheinen sofort, auch ohne dass der User vorher einen
            // Familien-Tab gewechselt hat.
            ReconfigureFilter();
        }
        catch (Exception ex)
        {
            StatusText = "DB-Fehler: " + ex.Message;
        }
    }

    private void FillSubsCollection(ObservableCollection<SubItemVm> target, ToolFamily family)
    {
        target.Clear();
        var familyToken = family.ToString();
        var familyName = family.DisplayName();

        // "Alle <Familie>" als erster Eintrag — Top-only-Filter (Param ohne Sub).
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

    /// Filter-Command. Param-Format:
    ///   leer/null      → Reset
    ///   "Family"       → Top-only
    ///   "Family|Sub"   → exakte Sub-Gruppe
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

    [RelayCommand]
    private void ResetFilter()
    {
        SelectedFamily = null;
        SelectedSubGroup = null;
        SearchText = "";
    }
}

/// Datenmodell fuer ein DropDown-MenuItem im Ribbon (dynamisch aus DB).
/// Wird vom XAML-ItemContainerStyle gemappt: Name → MenuItem.Header,
/// Icon → MenuItem.Icon, Command/CommandParam → MenuItem.Command/Parameter.
/// Icon ist eine pre-resolved ImageSource — kein Converter im XAML noetig.
/// Command wird von der Library-VM beim Befuellen gesetzt; das XAML braucht
/// keinen RelativeSource-Trick um zur FilterByGroupCommand zu kommen.
public sealed class SubItemVm
{
    public string Name { get; init; } = "";
    public string CommandParam { get; init; } = "";
    public ImageSource? Icon { get; init; }
    public System.Windows.Input.ICommand? Command { get; init; }
}
