using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MdmTooling.Data;
using MdmTooling.Data.Repositories;

namespace MdmTooling.Viewer.ViewModels;

/// Tab-VM fuer den Technologiedaten-Tab im BAUGRUPPEN-Detail (Bibliothek +
/// CAM-Liste). Liest <c>ToolCutValues</c>-Zeilen einer Baugruppe, gruppiert
/// nach PartMaterial. Pro Material: N Varianten. Spiegelt
/// <see cref="ComponentTechnoVm"/>; Save-Strategie DELETE-all + INSERT-all
/// (siehe <see cref="AssemblyTechnoRepository.SaveAsync"/>). Material-Picker und
/// Material-Lookups werden vom Komponenten-Tab wiederverwendet.
public partial class AssemblyTechnoVm : ObservableObject
{
    private readonly Func<MdmDbContext> _dbFactory;
    private string _toolAsmId = "";

    public ObservableCollection<AsmTechnoMaterialGroupVm> Materials { get; } = new();
    private readonly Dictionary<int, MaterialOption> _materialCache = new();

    [ObservableProperty] private AsmTechnoMaterialGroupVm? selectedMaterial;
    [ObservableProperty] private AsmTechnoVariantVm? selectedVariant;
    [ObservableProperty] private bool   isLoading;
    [ObservableProperty] private bool   isSaving;
    [ObservableProperty] private bool   isDirty;
    [ObservableProperty] private string statusText = "";
    [ObservableProperty] private StatusKind statusKind = StatusKind.Info;

    /// True wenn die Baugruppe keine Tech-Daten hat — fuer Empty-State-Hint.
    public bool IsEmpty => !IsLoading && Materials.Count == 0;

    public AssemblyTechnoVm(Func<MdmDbContext> dbFactory)
    {
        _dbFactory = dbFactory;
        Materials.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEmpty));
    }

    public void Clear()
    {
        DetachVariants();
        Materials.Clear();
        SelectedMaterial = null;
        SelectedVariant = null;
        StatusText = "";
        IsDirty = false;
        _toolAsmId = "";
    }

    public async Task LoadAsync(string toolAsmId)
    {
        _toolAsmId = (toolAsmId ?? "").Trim();
        IsLoading = true;
        StatusText = "";
        try
        {
            await using var db = _dbFactory();
            var repo = new AssemblyTechnoRepository(db);

            var rows = await repo.LoadAsync(_toolAsmId);

            // Material-Display-Namen NUR fuer die vorkommenden PartMaterials
            // nachschlagen — Lookup vom Komponenten-Repo wiederverwendet.
            var neededIds = rows.Select(r => r.PartMaterial).Distinct()
                .Where(id => !_materialCache.ContainsKey(id)).ToList();
            if (neededIds.Count > 0)
            {
                var allMats = await new ComponentTechnoRepository(db).LoadMaterialsAsync();
                foreach (var m in allMats.Where(m => neededIds.Contains(m.MatNormID)))
                    _materialCache[m.MatNormID] = new MaterialOption(m.MatNormID, m.DisplayName, m.Quality, m.TechCode);
            }
            DetachVariants();
            Materials.Clear();

            foreach (var grp in rows.GroupBy(r => r.PartMaterial).OrderBy(g => g.Key))
            {
                var matOption = _materialCache.TryGetValue(grp.Key, out var mo)
                                ? mo
                                : new MaterialOption(grp.Key, $"#{grp.Key}", null, null);
                var matVm = new AsmTechnoMaterialGroupVm(matOption);
                foreach (var rec in grp.OrderBy(r => r.Priority))
                {
                    var v = AsmTechnoVariantVm.FromRecord(rec);
                    v.PropertyChanged += OnVariantChanged;
                    matVm.Variants.Add(v);
                }
                Materials.Add(matVm);
            }

            SelectedMaterial = Materials.FirstOrDefault();
            SelectedVariant = SelectedMaterial?.Variants.FirstOrDefault();

            IsDirty = false;
            StatusText = rows.Count == 0
                ? "Keine Technologiedaten hinterlegt."
                : $"{Materials.Count} Werkstoff(e), {rows.Count} Variante(n) geladen.";
            StatusKind = StatusKind.Info;
        }
        catch (Exception ex)
        {
            StatusText = $"Lade-Fehler: {ex.Message}";
            StatusKind = StatusKind.Error;
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(IsEmpty));
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (string.IsNullOrEmpty(_toolAsmId)) return;
        IsSaving = true;
        try
        {
            var records = new List<AssemblyTechnoRepository.AsmCutRecord>();
            foreach (var mg in Materials)
                foreach (var v in mg.Variants)
                    records.Add(v.ToRecord(mg.MatNormID));

            await using var db = _dbFactory();
            var repo = new AssemblyTechnoRepository(db);
            await repo.SaveAsync(_toolAsmId, records);

            IsDirty = false;
            StatusText = $"Gespeichert um {DateTime.Now:HH:mm:ss} ({records.Count} Variante(n))";
            StatusKind = StatusKind.Success;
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

    [RelayCommand]
    private async Task AddMaterialAsync()
    {
        var picked = await Views.MaterialPickerWindow.PickAsync(
            _dbFactory,
            System.Windows.Application.Current?.MainWindow);
        if (picked is null) return;

        var existing = Materials.FirstOrDefault(m => m.MatNormID == picked.MatNormID);
        if (existing != null)
        {
            SelectedMaterial = existing;
            SelectedVariant  = existing.Variants.FirstOrDefault();
            StatusText = $"Werkstoff '{existing.Display}' ist bereits angelegt.";
            StatusKind = StatusKind.Info;
            return;
        }

        var matOption = new MaterialOption(picked.MatNormID, picked.DisplayName, picked.Quality, picked.TechCode);
        var mg = new AsmTechnoMaterialGroupVm(matOption);
        var defVariant = new AsmTechnoVariantVm { User1 = "Neu" };
        defVariant.PropertyChanged += OnVariantChanged;
        mg.Variants.Add(defVariant);
        Materials.Add(mg);
        SelectedMaterial = mg;
        SelectedVariant = defVariant;
        IsDirty = true;
    }

    [RelayCommand]
    private void RemoveMaterial(AsmTechnoMaterialGroupVm? mg)
    {
        if (mg is null) return;
        var msg = mg.Variants.Count > 1
            ? $"Werkstoff '{mg.Display}' mit {mg.Variants.Count} Varianten entfernen?"
            : $"Werkstoff '{mg.Display}' entfernen?";
        if (System.Windows.MessageBox.Show(msg, "Werkstoff entfernen",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question)
            != System.Windows.MessageBoxResult.Yes) return;

        foreach (var v in mg.Variants) v.PropertyChanged -= OnVariantChanged;
        Materials.Remove(mg);
        if (SelectedMaterial == mg) SelectedMaterial = Materials.FirstOrDefault();
        SelectedVariant = SelectedMaterial?.Variants.FirstOrDefault();
        IsDirty = true;
    }

    [RelayCommand]
    private void AddVariant()
    {
        if (SelectedMaterial is null) return;
        var template = SelectedVariant ?? SelectedMaterial.Variants.LastOrDefault();
        var v = template != null ? template.Clone() : new AsmTechnoVariantVm { User1 = "Neu" };
        v.User1 = $"{v.User1} (Kopie)";
        v.PropertyChanged += OnVariantChanged;
        SelectedMaterial.Variants.Add(v);
        SelectedVariant = v;
        IsDirty = true;
    }

    [RelayCommand]
    private void RemoveVariant(AsmTechnoVariantVm? v)
    {
        if (v is null || SelectedMaterial is null) return;
        var name = string.IsNullOrWhiteSpace(v.User1) ? "(unbenannt)" : v.User1;
        if (System.Windows.MessageBox.Show(
                $"Variante '{name}' entfernen?", "Variante entfernen",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question)
            != System.Windows.MessageBoxResult.Yes) return;

        v.PropertyChanged -= OnVariantChanged;
        SelectedMaterial.Variants.Remove(v);
        if (SelectedVariant == v) SelectedVariant = SelectedMaterial.Variants.FirstOrDefault();
        IsDirty = true;
    }

    private void OnVariantChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AsmTechnoVariantVm.User1)
            or nameof(AsmTechnoVariantVm.RadialDepth) or nameof(AsmTechnoVariantVm.AxialDepth)
            or nameof(AsmTechnoVariantVm.Vc) or nameof(AsmTechnoVariantVm.Rpm)
            or nameof(AsmTechnoVariantVm.Fn) or nameof(AsmTechnoVariantVm.Vf)
            or nameof(AsmTechnoVariantVm.FPlunge) or nameof(AsmTechnoVariantVm.FRetract))
        {
            IsDirty = true;
        }
    }

    private void DetachVariants()
    {
        foreach (var mg in Materials)
            foreach (var v in mg.Variants)
                v.PropertyChanged -= OnVariantChanged;
    }
}

/// Eine PartMaterial-Gruppe innerhalb der Tech-Daten einer Baugruppe.
/// Spiegelt <see cref="TechnoMaterialGroupVm"/>; nutzt dieselben Material-
/// Anzeige-Helfer (<see cref="MaterialIsoSymbols"/>, <see cref="MaterialOption"/>).
public sealed class AsmTechnoMaterialGroupVm
{
    public int MatNormID { get; }
    public string Display { get; }
    public string? Quality { get; }
    public double? TechCode { get; }
    public string TechCodeDisplay => TechCode.HasValue ? $"Tech {TechCode.Value:F0}" : "";
    public bool HasTechCode => TechCode.HasValue;
    public string SymbolText { get; }
    public string SymbolColor { get; }
    public bool HasSymbol => !string.IsNullOrEmpty(SymbolText);
    public ObservableCollection<AsmTechnoVariantVm> Variants { get; } = new();

    public AsmTechnoMaterialGroupVm(MaterialOption material)
    {
        MatNormID = material.MatNormID;
        Display   = material.DisplayName;
        Quality   = material.Quality;
        TechCode  = material.TechCode;
        var sym = MaterialIsoSymbols.ForQuality(material.Quality);
        SymbolText  = sym.Letter;
        SymbolColor = sym.Color;
    }
}

/// Eine Variante (= eine ToolCutValues-Zeile). Schnittwerte als float? —
/// leere Felder bleiben null, nicht 0. Val-Belegung siehe
/// <see cref="MdmTooling.Data.Entities.ToolCutValue"/>.
public partial class AsmTechnoVariantVm : ObservableObject
{
    public int Manuf_Code { get; set; } = 1;
    public int MachineGroup { get; set; } = 1;
    public int Priority { get; set; }   // read-only Anzeige, nur Sortierung
    public int? Status { get; set; }
    public string? Remark { get; set; } // DB-Spalte Remark, mitgefuehrt
    public string? User2 { get; set; }

    [ObservableProperty] private string? user1;      // Variantenname (DB-Spalte User1)
    [ObservableProperty] private float? radialDepth; // Val7 (ae)
    [ObservableProperty] private float? axialDepth;  // Val8 (ap)
    [ObservableProperty] private float? vc;          // Val1
    [ObservableProperty] private float? rpm;         // Val6 (n)
    [ObservableProperty] private float? fn;          // Val2
    [ObservableProperty] private float? vf;          // Val3
    [ObservableProperty] private float? fPlunge;     // Val5 (F↓)
    [ObservableProperty] private float? fRetract;    // Val4 (F↑)

    public static AsmTechnoVariantVm FromRecord(AssemblyTechnoRepository.AsmCutRecord r) => new()
    {
        Manuf_Code   = r.Manuf_Code,
        MachineGroup = r.MachineGroup,
        Priority     = r.Priority,
        Status       = r.Status,
        User1        = r.User1,
        User2        = r.User2,
        Remark       = r.Remark,
        RadialDepth  = r.RadialDepth,
        // (Reihenfolge identisch; User1 ist jetzt der editierbare Name)
        AxialDepth   = r.AxialDepth,
        Vc           = r.Vc,
        Rpm          = r.Rpm,
        Fn           = r.Fn,
        Vf           = r.Vf,
        FPlunge      = r.FPlunge,
        FRetract     = r.FRetract,
    };

    public AssemblyTechnoRepository.AsmCutRecord ToRecord(int partMaterial) => new(
        Manuf_Code, MachineGroup, partMaterial, Priority, Remark,
        Vc, Fn, Vf, FRetract, FPlunge, Rpm, RadialDepth, AxialDepth,
        Status, User1, User2);

    public AsmTechnoVariantVm Clone() => new()
    {
        Manuf_Code = Manuf_Code,
        MachineGroup = MachineGroup,
        Priority = 0,                 // neu => eindeutige Priority beim Save
        Status = Status,
        User1 = User1,
        User2 = User2,
        Remark = Remark,
        RadialDepth = RadialDepth,
        AxialDepth = AxialDepth,
        Vc = Vc,
        Rpm = Rpm,
        Fn = Fn,
        Vf = Vf,
        FPlunge = FPlunge,
        FRetract = FRetract,
    };
}
