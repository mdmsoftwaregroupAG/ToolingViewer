using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MdmTooling.Data;
using MdmTooling.Data.Entities;
using MdmTooling.Data.Repositories;
using MdmTooling.Gtc.Mapping;
using MdmTooling.Viewer.Services;

namespace MdmTooling.Viewer.ViewModels;

/// Container-VM fuer die Detail-Tabs in der Komponenten-Bibliothek.
/// Wird von <see cref="ComponentLibraryVm.SelectedRow"/> getriggert. Jede
/// Sub-VM laedt ihre Daten async und sortiert sie. <see cref="ActiveTab"/>
/// wird zwischen App-Sessions persistiert (siehe TabControl.SelectedIndex
/// Binding im View).
public partial class ComponentInfoTabsVm : ObservableObject
{
    private readonly Func<MdmDbContext> _dbFactory;
    private readonly AppPaths _paths;
    private PropertyMappingFile? _mapping;

    public ComponentPropertiesVm    Properties { get; }
    public ComponentUsageVm         Usage      { get; }
    public ComponentAssembliesVm    Assemblies { get; }
    public ComponentHistoryVm       History    { get; }
    public ComponentTechnoVm        Techno     { get; }

    /// 0=Stammdaten, 1=Eigenschaften, 2=Technologie, 3=Verwendung, 4=Historie, 5=Baugruppen.
    [ObservableProperty] private int activeTab;

    [ObservableProperty] private bool hasComponent;

    public ComponentInfoTabsVm(Func<MdmDbContext> dbFactory, AppPaths paths)
    {
        _dbFactory  = dbFactory;
        _paths      = paths;
        // ClampOptions + InsertMatch + Lookups (Vendor/Material/Coolant)
        // werden hier instanziiert + lazy geladen. Sobald die erste
        // Komponente selektiert wird sind die Listen bereit.
        var clampOptions  = new ClampOptionsService(dbFactory);
        var insertMatch   = new InsertMatchService(dbFactory);
        var lookups       = new LookupOptionsService(dbFactory);
        Properties  = new ComponentPropertiesVm(dbFactory, clampOptions, insertMatch, lookups);
        Usage       = new ComponentUsageVm(dbFactory);
        Assemblies  = new ComponentAssembliesVm(dbFactory);
        History     = new ComponentHistoryVm(dbFactory);
        Techno      = new ComponentTechnoVm(dbFactory);

        // IsAnyDirty propagieren wenn eine der beiden editierbaren Sub-VMs
        // ihren IsDirty-Status aendert. Der Save-Button im Ribbon bindet
        // sich darauf — ein Klick speichert beides hintereinander.
        Properties.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ComponentPropertiesVm.IsDirty))
                OnPropertyChanged(nameof(IsAnyDirty));
        };
        Techno.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ComponentTechnoVm.IsDirty))
                OnPropertyChanged(nameof(IsAnyDirty));
        };

        // Persistierten Tab-Index aus letzter Session uebernehmen — der
        // Setter feuert OnActiveTabChanged, das schreibt sofort wieder
        // (no-op wenn gleicher Wert). Range-Clamp gegen korrupte States.
        var saved = UiStateStore.Load().ComponentInfoTabIndex;
        if (saved is >= 0 and <= 5) activeTab = saved;
    }

    /// True wenn Properties ODER Techno aenderungen haben — Eingabesignal
    /// fuer den konsolidierten Save-Button im Ribbon.
    public bool IsAnyDirty => Properties.IsDirty || Techno.IsDirty;

    /// Konsolidierter Save: speichert Stammdaten/Properties UND Tech-Daten
    /// nacheinander (jeweils nur wenn dirty). Kein paralleler Save — der
    /// shared MdmDbContext duldet keine konkurrierenden SaveChanges.
    [RelayCommand]
    private async Task SaveAllAsync()
    {
        if (Properties.IsDirty) await Properties.SaveCommand.ExecuteAsync(null);
        if (Techno.IsDirty)     await Techno.SaveCommand.ExecuteAsync(null);
    }

    /// Persist bei jedem Tab-Wechsel — JSON-Schreibvorgang ist trivial
    /// klein, kein Throttling noetig.
    partial void OnActiveTabChanged(int value)
    {
        var state = UiStateStore.Load();
        if (state.ComponentInfoTabIndex == value) return;
        state.ComponentInfoTabIndex = value;
        UiStateStore.Save(state);
    }

    /// Laedt fuer alle vier Tabs parallel die Daten der uebergebenen Row.
    /// Wird beim Selection-Wechsel im Komponenten-DataGrid aufgerufen.
    public async Task LoadForAsync(ComponentRowVm? row)
    {
        if (row is null)
        {
            Properties.Clear();
            Usage.Clear();
            Assemblies.Clear();
            History.Clear();
            Techno.Clear();
            HasComponent = false;
            return;
        }

        HasComponent = true;

        // Mapping einmal pro Session lesen (oder pro Reload neu).
        if (_mapping is null)
        {
            try { _mapping = PropertyMappingLoader.Load(_paths.PropertyMapping); }
            catch { _mapping = new PropertyMappingFile(); }
        }

        var manufactId = row.Source.Manufact_ID.Trim();

        // ClampOptions lazy-laden vor Properties.LoadFor — die ComboBoxen
        // brauchen die Items vor dem Bind, sonst ist SelectedItem leer.
        await Properties.EnsureClampsLoadedAsync();

        // Property-Tab kann synchron arbeiten (Daten sind schon in der Row).
        Properties.LoadFor(row, _mapping);

        // DB-Roundtrips parallel — jede Sub-VM kapselt ihren Loader.
        var t1 = Usage.LoadAsync(manufactId);
        var t2 = Assemblies.LoadAsync(manufactId);
        var t3 = History.LoadAsync(manufactId);
        var t4 = Techno.LoadAsync(manufactId);
        await Task.WhenAll(t1, t2, t3, t4);
    }
}

// ============================================================================
// EIGENSCHAFTEN
// ============================================================================

/// Editierbare Eigenschaften der aktuellen Komponente. Stammdaten +
/// Mapping-aufgeloeste ISO-Properties (DC, OAL, ...) als <see cref="EditableProperty"/>.
/// Save invertiert die ISO-Properties zurueck in die richtigen Val-Slots.
public partial class ComponentPropertiesVm : ObservableObject
{
    private readonly Func<MdmDbContext> _dbFactory;
    private readonly ClampOptionsService _clamps;
    private readonly InsertMatchService _inserts;
    private readonly LookupOptionsService _lookups;
    private readonly ComponentDetailRepository.ToolCompKey _emptyKey =
        new(0, 0, 0, 0, "");

    private ComponentDetailRepository.ToolCompKey _key;
    private GroupMapping? _gm;
    private Dictionary<string, int> _codeToValSlot = new(StringComparer.OrdinalIgnoreCase);

    public ObservableCollection<EditableProperty> Properties { get; } = new();

    /// Items fuer ClampMe- und ClampNext-Combos. Beide zeigen alle
    /// ToolSysClamp-Eintraege (kein IsMachine-Filter) — die
    /// Maschine/Werkstueck-Klassifikation ist in der DB nicht zuverlaessig
    /// gepflegt (~470 Eintraege haben IsMachine=NULL), und der User soll
    /// jeden Code als ClampMe ODER ClampNext setzen koennen.
    public IReadOnlyList<ClampOption> ClampMeOptions   => _clamps.All;
    public IReadOnlyList<ClampOption> ClampNextOptions => _clamps.All;

    public IReadOnlyList<LookupItem<int>> VendorOptions    => _lookups.Vendors;
    public IReadOnlyList<LookupItem<int>> MaterialOptions  => _lookups.Materials;
    public IReadOnlyList<LookupItem<int>> CoolantOptions   => _lookups.Coolants;
    public IReadOnlyList<LookupItem<int>> DirectionOptions => _lookups.Directions;

    /// Wendeplatten die zum aktuellen ClampNext-Wildcard passen. Live aus
    /// <see cref="InsertMatchService"/> berechnet — leer wenn ClampNext kein
    /// '*' enthaelt. <see cref="HasMatchingInserts"/> steuert die XAML-
    /// Sichtbarkeit des optionalen Combo-Felds.
    public ObservableCollection<InsertEntry> MatchingInserts { get; } = new();
    [ObservableProperty] private bool        hasMatchingInserts;
    [ObservableProperty] private InsertEntry? selectedMatchingInsert;

    [ObservableProperty] private string manufactId   = "";
    [ObservableProperty] private string description  = "";
    [ObservableProperty] private string design       = "";
    [ObservableProperty] private string keyWord      = "";
    [ObservableProperty] private string clampMe      = "";
    [ObservableProperty] private string clampNext    = "";
    [ObservableProperty] private string weight       = "";
    [ObservableProperty] private string remark       = "";
    [ObservableProperty] private string erpNr           = "";
    [ObservableProperty] private string articleNoVendor = "";
    [ObservableProperty] private string maxRpm          = "";
    [ObservableProperty] private LookupItem<int>? selectedVendor;
    [ObservableProperty] private LookupItem<int>? selectedMaterial;
    [ObservableProperty] private LookupItem<int>? selectedCoolant;
    [ObservableProperty] private LookupItem<int>? selectedDirection;
    [ObservableProperty] private string statusText   = "";
    [ObservableProperty] private StatusKind statusKind = StatusKind.Info;
    [ObservableProperty] private bool   isDirty;
    [ObservableProperty] private bool   isSaving;
    /// True wenn die aktuelle Group ein gepflegtes Property-Mapping hat
    /// (mind. ein ISO-Code-Eintrag). Steuert im XAML den Empty-State-Hint
    /// im Properties-Bereich.
    [ObservableProperty] private bool   hasProperties;

    public ComponentPropertiesVm(Func<MdmDbContext> dbFactory, ClampOptionsService clamps,
        InsertMatchService inserts, LookupOptionsService lookups)
    {
        _dbFactory = dbFactory;
        _clamps    = clamps;
        _inserts   = inserts;
        _lookups   = lookups;
        _key = _emptyKey;
    }

    /// Garantiert dass die ClampOptions + Insert-Match-Daten + Lookups
    /// geladen sind, bevor das XAML die Combos bindet. Idempotent.
    /// Nach dem Load wird OnPropertyChanged fuer die Combo-Listen
    /// gefeuert (Initial-Bind-Snapshot war leer).
    public async Task EnsureClampsLoadedAsync()
    {
        await _clamps.EnsureLoadedAsync();
        await _inserts.EnsureLoadedAsync();
        await _lookups.EnsureLoadedAsync();
        OnPropertyChanged(nameof(ClampMeOptions));
        OnPropertyChanged(nameof(ClampNextOptions));
        OnPropertyChanged(nameof(VendorOptions));
        OnPropertyChanged(nameof(MaterialOptions));
        OnPropertyChanged(nameof(CoolantOptions));
        OnPropertyChanged(nameof(DirectionOptions));
    }

    /// Aktualisiert die Match-Liste. Wird beim Setter von <see cref="ClampNext"/>
    /// und nach <see cref="LoadFor"/> aufgerufen.
    private void RefreshMatchingInserts()
    {
        SelectedMatchingInsert = null;
        MatchingInserts.Clear();
        var matches = _inserts.Match(ClampNext);
        foreach (var m in matches) MatchingInserts.Add(m);
        HasMatchingInserts = MatchingInserts.Count > 0;
    }

    public void Clear()
    {
        _key   = _emptyKey;
        _gm    = null;
        _codeToValSlot.Clear();
        UnsubscribeProps();
        Properties.Clear();
        ManufactId = Description = Design = KeyWord =
            ClampMe = ClampNext = Weight = Remark = ErpNr = ArticleNoVendor = MaxRpm = StatusText = "";
        SelectedVendor = SelectedMaterial = SelectedCoolant = SelectedDirection = null;
        IsDirty = false;
    }

    public void LoadFor(ComponentRowVm row, PropertyMappingFile mapping)
    {
        var c = row.Source;
        _key = new ComponentDetailRepository.ToolCompKey(
            c.GroupId, c.SubGroup, c.Status, c.Manuf_Code, c.Manufact_ID);
        _gm = row.GroupMapping;

        ManufactId  = c.Manufact_ID?.Trim() ?? "";
        Description = c.Description?.Trim() ?? "";
        Design      = c.Design?.Trim()      ?? "";
        KeyWord     = c.KeyWord?.Trim()     ?? "";
        ClampMe     = c.ClampMe?.Trim()     ?? "";
        ClampNext   = c.ClampNext?.Trim()   ?? "";
        Weight      = c.Weight?.ToString(CultureInfo.InvariantCulture) ?? "";
        Remark      = c.Remark              ?? "";
        ErpNr           = c.User1?.Trim() ?? "";
        ArticleNoVendor = c.User4?.Trim() ?? "";

        // Lookup-Combo-Selection: nullable Item finden via Linq, kein Abschluss-
        // Trigger fuer IsDirty (initiales Setting beim Load).
        // Hersteller: Manuf_Code 0/leer → Default "Hoffmann" (MDM-Konvention).
        SelectedVendor    = c.Manuf_Code > 0
            ? _lookups.Vendors.FirstOrDefault(v => v.Id == c.Manuf_Code)
            : _lookups.Vendors.FirstOrDefault(v => v.Display.Equals("Hoffmann", StringComparison.OrdinalIgnoreCase));
        SelectedMaterial  = c.CutMaterial is { } cm ? _lookups.Materials.FirstOrDefault(m => m.Id == cm) : null;
        SelectedCoolant   = c.Coolant     is { } co ? _lookups.Coolants.FirstOrDefault(p => p.Id == co) : null;
        // NULL = Rechts (CW) per MDM-Konvention — Default zeigen statt leer.
        var dirVal = (int)(c.Direction ?? 0);
        SelectedDirection = _lookups.Directions.FirstOrDefault(d => d.Id == dirVal);

        // Max. Drehzahl RPMX direkt aus dem Mapping resolven — als String
        // damit User editieren kann.
        var rpmRaw = ComponentPropertyResolver.GetPropertyValue(c, row.GroupMapping, "RPMX");
        MaxRpm = rpmRaw?.ToString(CultureInfo.InvariantCulture) ?? "";

        UnsubscribeProps();
        Properties.Clear();
        _codeToValSlot.Clear();

        if (_gm is not null)
        {
            // 1. value_to_property → editierbare Felder mit Val-Slot-Backing.
            //    Multi-Code-Strings ("L;LCF") werden auf das ERSTE Token
            //    reduziert — beim Speichern wird der Wert dann an alle
            //    gemappten Codes gleich geschrieben (durch den geteilten
            //    Val-Slot).
            foreach (var kv in _gm.ValueToProperty)
            {
                var slot = ParseValIndex(kv.Key);
                if (slot <= 0) continue;
                var primaryCode = kv.Value.Split(';', StringSplitOptions.RemoveEmptyEntries)
                                          .Select(s => s.Trim())
                                          .FirstOrDefault();
                if (string.IsNullOrEmpty(primaryCode)) continue;
                _codeToValSlot[primaryCode] = slot;

                var raw = c.GetVal(slot);
                var entry = new EditableProperty(
                    primaryCode,
                    PropertyLabels.FormatLabel(primaryCode),
                    raw?.ToString(CultureInfo.InvariantCulture) ?? "");
                entry.PropertyChanged += OnEntryChanged;
                Properties.Add(entry);
            }

            // 2. static_properties → read-only Felder. HAND ist Sonderfall:
            //    R/L-Combo, Wert kommt aus DB-Spalte ToolComps.Direction
            //    (NULL/0=R, 1=L). Save schreibt HAND zurueck in Direction.
            //    Andere Statics (BMC, MTP, GAMF, ...) bleiben read-only
            //    weil property_mapping.json die Quelle ist.
            if (_gm.StaticProperties is not null)
            {
                foreach (var kv in _gm.StaticProperties)
                {
                    if (string.IsNullOrEmpty(kv.Key)) continue;
                    if (kv.Key.Equals("CCMS", StringComparison.OrdinalIgnoreCase)) continue;

                    string entryValue;
                    IReadOnlyList<string>? choices = null;

                    if (kv.Key.Equals("HAND", StringComparison.OrdinalIgnoreCase))
                    {
                        choices    = new[] { "R (CW)", "L (CCW)" };
                        entryValue = c.Direction == 1 ? "L (CCW)" : "R (CW)";
                    }
                    else
                    {
                        entryValue = kv.Value?.ToString() ?? "";
                    }

                    var entry = new EditableProperty(
                        kv.Key,
                        PropertyLabels.FormatLabel(kv.Key),
                        entryValue,
                        choices);
                    entry.PropertyChanged += OnEntryChanged;
                    Properties.Add(entry);
                }
            }
        }

        // Initialer Match — die Setter-Refresh-Path wurde von Property-
        // Initialisierungen (LoadFor) zwar getriggert, aber wir muessen
        // sicher sein dass die finale ClampNext-Variante auch gematcht ist.
        RefreshMatchingInserts();

        IsDirty = false;
        HasProperties = Properties.Count > 0;
        if (Properties.Count == 0)
        {
            StatusText = $"Kein Property-Mapping in property_mapping.json fuer Group {row.Source.GroupId}:{row.Source.SubGroup} gepflegt.";
            StatusKind = StatusKind.Warning;
        }
        else
        {
            StatusText = $"{Properties.Count} Properties geladen.";
            StatusKind = StatusKind.Info;
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (string.IsNullOrEmpty(_key.Manufact_ID)) return;

        IsSaving = true;
        try
        {
            // Stammdaten-Felder direkt aus den TextBoxen.
            float? weightVal = null;
            if (!string.IsNullOrWhiteSpace(Weight)
                && float.TryParse(Weight.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var w))
                weightVal = w;

            // Property-Felder zurueck in Val-Slots. Bei leerem Input → null.
            var newVals = new Dictionary<int, float?>();
            foreach (var p in Properties)
            {
                if (!_codeToValSlot.TryGetValue(p.Code, out var slot)) continue;
                var s = (p.Value ?? "").Trim().Replace(',', '.');
                if (string.IsNullOrEmpty(s))
                    newVals[slot] = null;
                else if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                    newVals[slot] = v;
                // Ungueltige Eingabe → ueberspringen (alten Wert behalten).
            }

            // RPMX zurueck in Val-Slot wenn die Property gemappt ist.
            if (!string.IsNullOrWhiteSpace(MaxRpm)
                && _codeToValSlot.TryGetValue("RPMX", out var rpmSlot)
                && float.TryParse(MaxRpm.Trim().Replace(',', '.'),
                                  NumberStyles.Float, CultureInfo.InvariantCulture, out var rpm))
                newVals[rpmSlot] = rpm;

            // HAND-Property aus den Eigenschaften (R/L) → DB-Spalte Direction
            // (R=0, L=1). Hat Vorrang gegenueber SelectedDirection (das ist
            // jetzt nur noch internes Backing nach LoadFor).
            short? directionFromHand = null;
            var handEntry = Properties.FirstOrDefault(p => p.Code.Equals("HAND", StringComparison.OrdinalIgnoreCase));
            if (handEntry != null)
                // "L (CCW)" oder bare "L" → 1, alles andere → 0. StartsWith
                // matcht beide Display-Varianten ("R" und "R (CW)").
                directionFromHand = handEntry.Value.TrimStart().StartsWith("L", StringComparison.OrdinalIgnoreCase) ? (short)1 : (short)0;

            var extra = new ComponentDetailRepository.ExtendedFields(
                ErpNr,
                ArticleNoVendor,
                SelectedVendor?.Id,
                SelectedMaterial?.Id,
                (short?)SelectedCoolant?.Id,
                directionFromHand ?? (short?)SelectedDirection?.Id);

            await using var db = _dbFactory();
            var repo = new ComponentDetailRepository(db);
            var ok = await repo.SaveAsync(
                _key,
                Description, Design, KeyWord, ClampMe, ClampNext, weightVal, Remark,
                newVals, extra);

            if (ok)
            {
                StatusText = $"Gespeichert um {DateTime.Now:HH:mm:ss}";
                StatusKind = StatusKind.Success;
                IsDirty = false;
            }
            else
            {
                StatusText = "Save fehlgeschlagen — Komponente nicht gefunden.";
                StatusKind = StatusKind.Error;
            }
        }
        catch (Exception ex)
        {
            StatusText = $"Save-Fehler: {ex.Message}";
            StatusKind = StatusKind.Error;
        }
        finally
        {
            IsSaving = false;
        }
    }

    partial void OnDescriptionChanged(string value) => IsDirty = true;
    partial void OnDesignChanged(string value)      => IsDirty = true;
    partial void OnKeyWordChanged(string value)     => IsDirty = true;
    partial void OnClampMeChanged(string value)     => IsDirty = true;
    partial void OnClampNextChanged(string value)
    {
        IsDirty = true;
        RefreshMatchingInserts();
    }
    partial void OnWeightChanged(string value)             => IsDirty = true;
    partial void OnRemarkChanged(string value)             => IsDirty = true;
    partial void OnErpNrChanged(string value)              => IsDirty = true;
    partial void OnArticleNoVendorChanged(string value)    => IsDirty = true;
    partial void OnMaxRpmChanged(string value)             => IsDirty = true;
    partial void OnSelectedVendorChanged(LookupItem<int>? v)    => IsDirty = true;
    partial void OnSelectedMaterialChanged(LookupItem<int>? v)  => IsDirty = true;
    partial void OnSelectedCoolantChanged(LookupItem<int>? v)   => IsDirty = true;
    partial void OnSelectedDirectionChanged(LookupItem<int>? v) => IsDirty = true;

    private void OnEntryChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditableProperty.Value)) IsDirty = true;
    }

    private void UnsubscribeProps()
    {
        foreach (var p in Properties) p.PropertyChanged -= OnEntryChanged;
    }

    private static int ParseValIndex(string key)
    {
        if (string.IsNullOrEmpty(key)) return 0;
        var s = key.Trim();
        if (s.Length < 4 || !s.StartsWith("Val", StringComparison.OrdinalIgnoreCase)) return 0;
        return int.TryParse(s.AsSpan(3), out var n) ? n : 0;
    }
}

/// Kategorisierung fuer den Status-Banner im Properties-Tab.
/// Wird im XAML auf Background/Foreground gemappt.
public enum StatusKind { Info, Success, Warning, Error }

public partial class EditableProperty : ObservableObject
{
    public string Code  { get; }
    public string Label { get; }
    [ObservableProperty] private string value = "";
    /// Optional: feste Auswahlmenge fuer das Wert-Feld. Wenn gesetzt, wird
    /// im XAML eine ComboBox (statt TextBox) gerendert. Fuer Enum-Properties
    /// wie HAND ("R"/"L"), HFL etc.
    public IReadOnlyList<string>? EnumChoices { get; }
    public bool IsEnum => EnumChoices is { Count: > 0 };

    public EditableProperty(string code, string label, string value, IReadOnlyList<string>? enumChoices = null)
    {
        Code        = code;
        Label       = label;
        Value       = value;
        EnumChoices = enumChoices;
    }
}

// ============================================================================
// VERWENDUNG
// ============================================================================

public partial class ComponentUsageVm : ObservableObject
{
    private readonly Func<MdmDbContext> _dbFactory;
    public ObservableCollection<ComponentDetailRepository.UsageEntry> Entries { get; } = new();
    [ObservableProperty] private bool   isLoading;
    [ObservableProperty] private string statusText = "";

    /// Rechtsklick "Oeffnen in MDM" — sendet die CardId per Win32-PostMessage
    /// an das laufende Delphi-MDM-Hauptfenster. Status (success/fehler)
    /// landet im StatusText-Feld.
    [RelayCommand]
    private void OpenInMdm(int? cardId)
    {
        if (cardId is null or <= 0)
        {
            StatusText = "Kein Werkstueck-Bezug — Komponente steckt in keiner CAM-Operation.";
            return;
        }
        var result = MdmInteropService.OpenInMdm(cardId.Value);
        StatusText = result.Message;
    }

    public ComponentUsageVm(Func<MdmDbContext> dbFactory) => _dbFactory = dbFactory;

    public void Clear()
    {
        Entries.Clear();
        StatusText = "";
    }

    public async Task LoadAsync(string manufactId)
    {
        IsLoading = true;
        try
        {
            await using var db = _dbFactory();
            var repo = new ComponentDetailRepository(db);
            var rows = await repo.LoadUsageAsync(manufactId);

            Entries.Clear();
            foreach (var r in rows) Entries.Add(r);
            StatusText = rows.Count == 0
                ? "Keine Verwendungen gefunden."
                : $"{rows.Count} Baugruppen-Verwendungen.";
        }
        catch (Exception ex)
        {
            StatusText = $"Lade-Fehler: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }
}

// ============================================================================
// BAUGRUPPEN — alle Asm in denen die Komponente steckt + Navigation
// ============================================================================

public partial class ComponentAssembliesVm : ObservableObject
{
    private readonly Func<MdmDbContext> _dbFactory;
    public ObservableCollection<ComponentDetailRepository.AssemblyUsageEntry> Entries { get; } = new();
    [ObservableProperty] private bool   isLoading;
    [ObservableProperty] private string statusText = "";

    /// Vom MainVm gesetzt — Context-Menu "Gehe zu Baugruppe" triggert dies
    /// mit der ASM-Manufact_ID. MainVm wechselt auf Browser-Workspace und
    /// selektiert die Assembly.
    public Action<string>? NavigateToAssembly { get; set; }

    [RelayCommand]
    private void GoToAssembly(string? asmManufactId)
    {
        if (string.IsNullOrWhiteSpace(asmManufactId)) return;
        NavigateToAssembly?.Invoke(asmManufactId);
    }

    public ComponentAssembliesVm(Func<MdmDbContext> dbFactory) => _dbFactory = dbFactory;

    public void Clear()
    {
        Entries.Clear();
        StatusText = "";
    }

    public async Task LoadAsync(string manufactId)
    {
        IsLoading = true;
        try
        {
            await using var db = _dbFactory();
            var repo = new ComponentDetailRepository(db);
            var rows = await repo.LoadAssembliesAsync(manufactId);

            Entries.Clear();
            foreach (var r in rows) Entries.Add(r);
            StatusText = rows.Count == 0
                ? "Keine Baugruppen-Verwendung gefunden."
                : $"{rows.Count} Baugruppen-Verwendungen.";
        }
        catch (Exception ex)
        {
            StatusText = $"Lade-Fehler: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }
}

// ============================================================================
// HISTORIE
// ============================================================================

public partial class ComponentHistoryVm : ObservableObject
{
    private readonly Func<MdmDbContext> _dbFactory;
    public ObservableCollection<ComponentDetailRepository.HistoryEntry> Entries { get; } = new();
    [ObservableProperty] private bool   isLoading;
    [ObservableProperty] private string statusText = "";

    public ComponentHistoryVm(Func<MdmDbContext> dbFactory) => _dbFactory = dbFactory;

    public void Clear()
    {
        Entries.Clear();
        StatusText = "";
    }

    public async Task LoadAsync(string manufactId)
    {
        IsLoading = true;
        try
        {
            await using var db = _dbFactory();
            var repo = new ComponentDetailRepository(db);
            var rows = await repo.LoadHistoryAsync(manufactId);

            Entries.Clear();
            foreach (var r in rows) Entries.Add(r);
            StatusText = rows.Count == 0
                ? "Keine Historien-Eintraege."
                : $"{rows.Count} Eintraege.";
        }
        catch (Exception ex)
        {
            StatusText = $"Lade-Fehler: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }
}

// ============================================================================
// NC-LISTEN
// ============================================================================

public partial class ComponentNcListVm : ObservableObject
{
    private readonly Func<MdmDbContext> _dbFactory;
    public ObservableCollection<ComponentDetailRepository.NcListEntry> Entries { get; } = new();
    [ObservableProperty] private bool   isLoading;
    [ObservableProperty] private string statusText = "";

    public ComponentNcListVm(Func<MdmDbContext> dbFactory) => _dbFactory = dbFactory;

    public void Clear()
    {
        Entries.Clear();
        StatusText = "";
    }

    public async Task LoadAsync(string manufactId)
    {
        IsLoading = true;
        try
        {
            await using var db = _dbFactory();
            var repo = new ComponentDetailRepository(db);
            var rows = await repo.LoadNcListsAsync(manufactId);

            Entries.Clear();
            foreach (var r in rows) Entries.Add(r);
            StatusText = rows.Count == 0
                ? "Keine NC-Listen-Verwendung."
                : $"{rows.Count} NC-Listen-Eintraege.";
        }
        catch (Exception ex)
        {
            StatusText = $"Lade-Fehler: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }
}
