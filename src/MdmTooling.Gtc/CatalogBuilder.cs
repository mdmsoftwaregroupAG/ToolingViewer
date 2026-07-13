using MdmTooling.Core.Models;
using MdmTooling.Data.Entities;
using MdmTooling.Data.Repositories;
using MdmTooling.Gtc.Mapping;
using MdmTooling.Gtc.Models;
using MdmTooling.Gtc.Stacker;

namespace MdmTooling.Gtc;

/// Translates database entities (ToolAssembly + children) into a GTC Catalog
/// using the user-maintained PropertyMappingFile.
public class CatalogBuilder
{
    /// Stacker output passed alongside assembly data so axis_placements can be
    /// emitted per ISO 13399 / GTC norm. Contains placements keyed by trimmed
    /// CompId (without "#N" multi-copy suffix) plus per-component bboxes.
    /// AssemblyOal/Dc sind geometrisch aus den Placements berechnet — werden in
    /// BuildAssemblyProduct als Fallback emittiert wenn das assembly_mapping
    /// keine Val→OAL/DC-Slots setzt.
    /// AllPlacements enthält ALLE Kopien (auch Wendeplatten-Multi-Copies mit
    /// "#N"-Suffix), damit Konsumenten wie der StepMerger jede Kopie einzeln
    /// platzieren können.
    public sealed record StackerOutput(
        IReadOnlyDictionary<string, AssemblyStacker.ChildPlacement> Placements,
        IReadOnlyDictionary<string, BoundingBox> Bboxes,
        float AssemblyOal,
        float AssemblyDc = 0,
        IReadOnlyList<AssemblyStacker.ChildPlacement>? AllPlacements = null);

    private readonly PropertyMappingFile _mapping;
    private readonly DocumentResolver _docs;

    public DocumentResolver Resolver => _docs;

    /// GO2cam/Mastercam „specific number" für das Assembly-Produkt — gesetzt vom
    /// <see cref="GtcBuildService"/> aus der aufgelösten Tool_NcLists.T_NO (MDM-OP).
    /// Landet als <c>specific_number</c> am Assembly-Produkt und wird vom nativen
    /// Converter als ALIAS_IDENTIFICATION „GO2SpecificNumber" emittiert.
    public string? AssemblySpecificNumber { get; set; }

    public CatalogBuilder(PropertyMappingFile mapping, DocumentResolver documentResolver)
    {
        _mapping = mapping;
        _docs = documentResolver;
    }

    public Catalog Build(AssemblyWithChildren input, StackerOutput? stack = null)
    {
        var asm = input.Assembly;
        // Assembly-Mapping = EINE flache Val→Property-Tabelle für alle Assemblies,
        // gematcht gegen ToolAssembly.Val* — nicht gegen ToolComp.Val*.
        var asmGroup = _mapping.FindAssembly();

        // Class-ID-Fallback: das `assembly_mapping` ist universell und enthält
        // typischerweise KEINE class id (würde sonst alle Assemblies in dieselbe
        // Klasse zwingen — falsch). Stattdessen erbt die Assembly ihre
        // gtc_generic/vendor_class_id vom Schneid-Werkzeug-Kind (tool_item):
        // Eine Schaftfräser-Assembly bekommt MILSQS, eine Bohr-Assembly DRLSLD.
        // Die DLL akzeptiert sonst keine Assembly ohne class id (leeres Feld
        // → Mastercam erkennt das Assembly nicht als solches).
        if (asmGroup is null
            || string.IsNullOrEmpty(asmGroup.GtcGenericClassId)
            || string.IsNullOrEmpty(asmGroup.GtcVendorClassId))
        {
            var toolChild = input.Children
                .Where(c => c.Component is not null)
                .Select(c => new
                {
                    Mapping = ApplyVariant(
                        _mapping.FindForComponent(c.GroupNo, c.SubGroup, c.Component!.GroupId, c.Component.SubGroup),
                        c.Component),
                })
                .FirstOrDefault(x => x.Mapping is not null
                                  && string.Equals(x.Mapping!.ToolType, "tool_item",
                                                   StringComparison.OrdinalIgnoreCase)
                                  // Wendeplatten/Inserts (ITINSRT = Fräs-/ISO-Platte,
                                  // INSC* = Dreh-/Gewinde-/Stech-Inserts) sind keine
                                  // Werkzeug-Hauptklasse — sie sitzen AM Werkzeug. Skip,
                                  // sonst erbt eine Eckfräser-Assembly fälschlich ITINSRT
                                  // statt MILSQI, bzw. ein Gewinde-Drehhalter fälschlich
                                  // INSCPRFG (von der Platte) statt TRNTHEI (vom Halter).
                                  && !IsCuttingInsertClass(x.Mapping.GtcGenericClassId));
            if (toolChild?.Mapping is { } inherited)
            {
                // Ein leeres asmGroup mit nur den vererbten class-ids überschreibt
                // NICHT die Val-Mappings aus dem assembly_mapping — die werden in
                // BuildAssemblyProduct getrennt via _mapping.AssemblyMapping gelesen.
                asmGroup = new GroupMapping
                {
                    Description       = asmGroup?.Description,
                    ToolType          = "assembly",
                    GtcGenericClassId = string.IsNullOrEmpty(asmGroup?.GtcGenericClassId)
                                        ? inherited.GtcGenericClassId
                                        : asmGroup.GtcGenericClassId,
                    GtcVendorClassId  = string.IsNullOrEmpty(asmGroup?.GtcVendorClassId)
                                        ? inherited.GtcVendorClassId
                                        : asmGroup.GtcVendorClassId,
                    ValueToProperty   = asmGroup?.ValueToProperty ?? new(),
                    StaticProperties  = asmGroup?.StaticProperties,
                    ScopedProperties  = asmGroup?.ScopedProperties,
                    OalVal            = asmGroup?.OalVal,
                    LfVal             = asmGroup?.LfVal,
                    DcVal             = asmGroup?.DcVal,
                };
            }
        }

        // Assembly-Klassen-Override: ein beliebiges Child-Mapping kann die GTC-
        // Klasse der GESAMT-Assembly explizit setzen (assembly_class), unabhängig
        // von der vom Schneid-Werkzeug-Kind geerbten Klasse. Beispiel: eine
        // Einstech-/Stech-Platte (1000:12, INSCPRFG) macht die Assembly zu TRNPEI
        // (parting/grooving), obwohl der Halter TRNTHEI ist — exakt wie Sandvik
        // (Vorlage.p21). Erstes Child mit gesetztem assembly_class gewinnt.
        var asmClassOverride = input.Children
            .Where(c => c.Component is not null)
            .Select(c => ApplyVariant(
                _mapping.FindForComponent(c.GroupNo, c.SubGroup, c.Component!.GroupId, c.Component.SubGroup),
                c.Component)?.AssemblyClass)
            .FirstOrDefault(ac => !string.IsNullOrEmpty(ac));
        if (!string.IsNullOrEmpty(asmClassOverride))
        {
            asmGroup = new GroupMapping
            {
                Description       = asmGroup?.Description,
                ToolType          = "assembly",
                GtcGenericClassId = asmClassOverride,
                GtcVendorClassId  = asmGroup?.GtcVendorClassId,
                ValueToProperty   = asmGroup?.ValueToProperty ?? new(),
                StaticProperties  = asmGroup?.StaticProperties,
                ScopedProperties  = asmGroup?.ScopedProperties,
                OalVal            = asmGroup?.OalVal,
                LfVal             = asmGroup?.LfVal,
                DcVal             = asmGroup?.DcVal,
            };
        }

        var catalog = new Catalog
        {
            Package = new Package
            {
                Id = (asm.Description ?? asm.Manufact_ID).Trim(),
                Descriptions =
                {
                    new Description
                    {
                        Short = "Assembly MDM Packet",
                        DisclaimerUrl = "/disclaimer/en-us/disclaimer_en.txt",
                    },
                },
            },
        };

        // 1. Children → tool_item / adaptive_item products.
        // Children mit Mapping `include_in_catalog: false` werden übersprungen
        // (Wendeplatten, mechanische Schrauben etc. — analog zu Sandvik die
        // diese auch nicht als eigenständige GTC-Items emittieren).
        // Reihenfolge: höchste PosIndex zuerst (= Halter / Aufnahme zuerst),
        // kleinste zuletzt (= Werkzeug).
        // ER-Spannsystem-Detection: wenn das Assembly eine Spannzange (3:50, ADPCL)
        // enthält UND diese aus dem Catalog gefiltert ist (include_in_catalog=false,
        // Geometrie ist in den Halter-STP gemerged), muss der Halter die Tool-seitige
        // Connection der Spannzange (ZYL-01) übernehmen — sonst kann Mastercam die
        // Chain Halter→Tool nicht verketten weil Halter.workpiece=SZD-02 und
        // Tool.machine=ZYL-01 nicht matchen.
        var spannzangeChild = input.Children.FirstOrDefault(c =>
            c.Component != null && c.GroupNo == 3 && c.SubGroup == 50);
        var spannzangeMapping = spannzangeChild != null
            ? _mapping.FindForComponent(spannzangeChild.GroupNo, spannzangeChild.SubGroup, spannzangeChild.Component!.GroupId, spannzangeChild.Component.SubGroup)
            : null;
        bool erHalterAbsorbed = spannzangeMapping is { IncludeInCatalog: false };

        foreach (var child in input.Children.OrderByDescending(c => c.PosIndex))
        {
            if (child.Component is null) continue;
            var childMapping = _mapping.FindForComponent(child.GroupNo, child.SubGroup, child.Component.GroupId, child.Component.SubGroup);
            if (childMapping is { IncludeInCatalog: false }) continue;

            var p = BuildComponentProduct(child.Component, child, stack, input.Vendors);

            // ER-/PG-Halter-Override: Halter ist ein adaptive_item-Aufnahmeklasse
            // (ADPRS, ADHPGSPC etc.), und es gibt eine gefilterte Spannzange im
            // Assembly → workpiece-Connection durch die Tool-Machine-Connection
            // ersetzen. Damit matched die Chain Halter→Tool direkt
            // (Halter.workpiece == Tool.machine):
            //   ER-Schaftfräser → ZYL-01, Tap → ZYL-21, PG-Bohrer → ZYL-01 etc.
            // Außerdem LF anheben um Spannmutter.LF (Protrusion vor Halter-Stirn,
            // 0 bei PG-Systemen), damit Projection-Length stimmt.
            bool isHolderAdapter = string.Equals(p.GtcGenericClassId, "ADPRS", StringComparison.OrdinalIgnoreCase)
                                || string.Equals(p.GtcGenericClassId, "ADHPGSPC", StringComparison.OrdinalIgnoreCase);
            if (erHalterAbsorbed && isHolderAdapter && p.ConnectionInterfaces is { } cis)
            {
                // Finde das Tool (tool_item) und dessen machine-Connection-Code.
                // Aufloesung per-Komponente via ConnectionResolver — sonst koennte
                // der Code bei from_db-Mappings leer sein (statischer ConnectionCode
                // existiert dann nicht).
                var toolMachineCode = input.Children
                    .Where(c => c.Component is not null)
                    .Select(c => new {
                        Map  = _mapping.FindForComponent(c.GroupNo, c.SubGroup, c.Component!.GroupId, c.Component.SubGroup),
                        Comp = c.Component!,
                    })
                    .Where(x => x.Map is not null
                             && string.Equals(x.Map.ToolType, "tool_item", StringComparison.OrdinalIgnoreCase)
                             && !IsCuttingInsertClass(x.Map.GtcGenericClassId))
                    .SelectMany(x => (x.Map!.ConnectionInterfaces ?? new())
                        .Where(ci => string.Equals(ci.Side, "machine", StringComparison.OrdinalIgnoreCase))
                        .Select(ci => ConnectionResolver.ResolveConnectionCode(ci, x.Map!, x.Comp.ClampMe, x.Comp.ClampNext)))
                    .FirstOrDefault(code => !string.IsNullOrEmpty(code));

                var holderWorkpiece = cis.FirstOrDefault(ci =>
                    string.Equals(ci.Side, "workpiece", StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(toolMachineCode) && holderWorkpiece != null
                    && !string.IsNullOrEmpty(holderWorkpiece.ConnectionCode))
                {
                    var oldWpCode = holderWorkpiece.ConnectionCode;
                    var oldWpToken = "W" + oldWpCode.Replace("-", "", StringComparison.Ordinal);
                    var newWpToken = "W" + toolMachineCode.Replace("-", "", StringComparison.Ordinal);

                    holderWorkpiece.ConnectionCode = toolMachineCode;
                    // Vendor-Class-ID: ADPRS_MHSKA63_WSZD02 → ADPRS_MHSKA63_W{tool-code-no-hyphen}
                    if (!string.IsNullOrEmpty(p.GtcVendorClassId)
                        && p.GtcVendorClassId.Contains(oldWpToken, StringComparison.OrdinalIgnoreCase))
                    {
                        p.GtcVendorClassId = p.GtcVendorClassId.Replace(oldWpToken, newWpToken,
                            StringComparison.OrdinalIgnoreCase);
                    }
                }

                // Halter.LF um Spannmutter.LF erhöhen (effektive Halter-Stirn liegt
                // bei holder.LF + Spannmutter.LF nach vorne, weil die Spannmutter mit
                // ihrer LF-Protrusion vor der Original-Halter-Stirn sitzt).
                var spannmutterLf = ResolveSpannmutterLf(input.Children);
                if (spannmutterLf > 0 && p.Properties.TryGetValue("LF", out var origLfObj))
                {
                    var origLf = ToDouble(origLfObj, 0);
                    if (origLf > 0)
                    {
                        var newLf = Clean(origLf + spannmutterLf);
                        p.Properties["LF"] = newLf;
                        // OAL des Halters genauso anheben (sonst wären LF und OAL
                        // inkonsistent — typisch bei adaptive_items: OAL ≥ LF).
                        if (p.Properties.TryGetValue("OAL", out var origOalObj))
                        {
                            var origOal = ToDouble(origOalObj, 0);
                            if (origOal > 0 && origOal < newLf)
                                p.Properties["OAL"] = newLf;
                        }
                    }
                }
            }

            catalog.Products.Add(p);
        }

        // 2. Top-level assembly
        var asmProduct = BuildAssemblyProduct(asm, asmGroup, input.Children, stack, input.Vendors);
        catalog.Products.Add(asmProduct);

        // 3. Subsets
        catalog.Subsets.Add(new Subset
        {
            Id = "AssemblyAssortment",
            Name = { ["eng"] = "AssemblyAssortment" },
            ProductIds = { asmProduct.ProductId },
        });
        catalog.Subsets.Add(new Subset
        {
            Id = "ItemAssortment",
            Name = { ["eng"] = "ItemAssortment" },
            ProductIds = catalog.Products
                .Where(x => x.ToolType != "assembly")
                .Select(x => x.ProductId).ToList(),
        });

        return catalog;
    }

    private Product BuildComponentProduct(ToolComp comp, AssemblyChildRow child, StackerOutput? stack,
                                          IReadOnlyDictionary<int, string> vendors)
    {
        // ToolAsmComps.GroupNo is sometimes null (especially for the cutting
        // tool itself), but ToolComps.GroupId/SubGroup is the authoritative
        // group classification of the part — fall back to that when the
        // assembly-side row has no group info.
        var groupMapping = _mapping.FindForComponent(child.GroupNo, child.SubGroup, comp.GroupId, comp.SubGroup);
        groupMapping = ApplyVariant(groupMapping, comp);
        var compId = comp.Manufact_ID.Trim();
        var p = new Product
        {
            ProductId   = compId,
            OrderCode   = compId,
            Designation = (comp.Description ?? comp.Manufact_ID).Trim(),
            Manufacturer = ResolveVendorName(comp.Manuf_Code, vendors),
            ToolType    = groupMapping?.ToolType ?? "tool_item",
            GtcGenericClassId = groupMapping?.GtcGenericClassId,
            GtcVendorClassId  = ResolveVendorClassId(groupMapping, comp),
            Documents   = _docs.Resolve(compId, prefix: "CAD_", isAssembly: false),
            Effectivity = new Effectivity(),
        };

        // ClampMe-basierter Override: innerhalb derselben Group:Sub gibt es
        // mechanisch unterschiedliche Tool-Varianten (z.B. 130:2 = Face-Mill
        // mit Arbor (ClampMe=ZYLB22) UND Einschraubfräser (ClampMe=M12)).
        // Beide brauchen unterschiedlichen connection_code + vendor_class_id.
        var clampOverride = ResolveClampMeOverride(groupMapping, comp.ClampMe);

        if (clampOverride?.GtcVendorClassId is { Length: > 0 } overrideVendorClass)
            p.GtcVendorClassId = overrideVendorClass;

        ApplyValueMapping(p.Properties, groupMapping, comp.GetVal);
        ApplyConditionalValueMapping(p.Properties, groupMapping, comp.GetVal);
        ApplyScopedProperties(p.Properties, groupMapping, comp.GetVal);
        ApplyStaticProperties(p.Properties, groupMapping?.StaticProperties);
        ApplyColumnMapping(p.Properties, groupMapping, comp);
        ApplyDesignationParser(p.Properties, groupMapping, comp);
        ApplyPropertyClasses(p.Properties, groupMapping);
        ApplyConnectionInterfaces(p, groupMapping, comp.GetVal, clampOverride, comp);
        p.AxisPlacements = BuildComponentAxisPlacements(compId, p.ToolType, p.GtcGenericClassId, stack, p.Properties, groupMapping, comp);

        return p;
    }

    private Product BuildAssemblyProduct(ToolAssembly asm, GroupMapping? mapping, IReadOnlyList<AssemblyChildRow> children, StackerOutput? stack,
                                         IReadOnlyDictionary<int, string> vendors)
    {
        var asmId = asm.Manufact_ID.Trim();
        // GO2cam zeigt in der Werkzeugliste die product_id (aus package_assortment.xml)
        // als Werkzeugname an — NICHT die designation. Die designation landet nur im
        // p21 als STRING_WITH_LANGUAGE und wird in der Liste ignoriert; verifiziert am
        // Sandvik-Referenzpaket, dessen Assembly mit product_id "Test" in GO2cam als
        // "Test" erscheint, obwohl die designation "CoroDrill Dura 462 …" lautet.
        // Damit der sprechende Name (z.B. "SL-Fräser-Ø16-AL" aus asm.Description) statt
        // der technischen Auto-ID "ASM …;1" (= Manufact_ID) erscheint, wird die
        // product_id aus der Description gebildet (Fallback: Manufact_ID, falls leer).
        // Bleibt konsistent: der AssemblyAssortment-Subset liest dasselbe ProductId-Feld,
        // assembly_children referenzieren die Kind-CompIds, und Asset-/Bild-Auflösung
        // läuft unverändert über asmId (Manufact_ID).
        var asmName = string.IsNullOrWhiteSpace(asm.Description) ? asmId : asm.Description.Trim();
        var p = new Product
        {
            ProductId   = asmName,
            Designation = asmName,
            // Maschinen-/CAM-Werkzeugnummer (Tool_NcLists.T_NO) als GO2cam-„specific
            // number". Nur setzen, wenn eine MDM-OP übergeben wurde, sonst kein Alias.
            SpecificNumber = string.IsNullOrWhiteSpace(AssemblySpecificNumber) ? null : AssemblySpecificNumber.Trim(),
            Manufacturer = ResolveVendorName(asm.Manuf_Code, vendors),
            ToolType    = "assembly",
            GtcGenericClassId = mapping?.GtcGenericClassId,
            // Sandvik-Konvention: Assembly-Produkt hat KEIN vendor_class_id — nur die
            // generic class. Verifiziert anhand des Sandvik-Reference-Pakets
            // "Gewinde mit ausgleichsfutter" (TAPCCYLF, vendor leer).
            GtcVendorClassId  = "",
            // Assembly hat keinen eigenen STP/DXF — nur das Bild wird ausgegeben.
            // 3D-Modell und 2D-Zeichnung des Gesamt-Pakets ergeben sich aus den Children.
            Documents   = BuildAssemblyDocuments(asmId),
            // GTC/Sandvik-Konvention: Maschine→Schneide (Halter zuerst, Tool zuletzt).
            // Der Converter erwartet erstes Kind = MCS-Root, weitere = {CSW},{CSW.CSW},...
            // PosIndex absteigend = höchster zuerst = maschinennaheste Aufnahme.
            //
            // Koaxiale Kinder (Schrauben/Muttern via ADCNUT/ADSEAL bzw. Group 4)
            // dürfen NICHT MCS-Root sein — sie sitzen am Tool, nicht an der Maschine.
            // Daher: nicht-koaxiale Kinder zuerst (sortiert nach PosIndex desc),
            // koaxiale Kinder ans Ende der Kette (also ans CSW-Ende = beim Tool).
            //
            // Filter für die Tool-Chain (assembly_children):
            //  - Komponenten mit include_in_catalog=false fliegen raus (mech. Teile,
            //    die Sandvik auch nicht als GTC-Items emittiert).
            //  - Wendeplatten (ITINSRT) fliegen ZUSÄTZLICH raus, auch wenn sie als
            //    Product im Catalog stehen: sie haben keine connection_interfaces
            //    und Mastercam kann eine Chain `Cutter → ITINSRT` nicht auflösen
            //    ("Failure to map tool item type"). Sie bleiben über den Catalog
            //    referenzierbar (ItemAssortment) und ihre Geometrie fließt über
            //    den Stacker in die OAL/DC der Assembly ein.
            AssemblyChildren = children
                .Where(c => c.Component != null)
                .Where(c =>
                {
                    var m = _mapping.FindForComponent(c.GroupNo, c.SubGroup, c.Component!.GroupId, c.Component.SubGroup);
                    if (m is null) return true;
                    if (!m.IncludeInCatalog) return false;
                    if (string.Equals(m.GtcGenericClassId, "ITINSRT", StringComparison.OrdinalIgnoreCase)) return false;
                    return true;
                })
                .Select(c =>
                {
                    var m = _mapping.FindForComponent(c.GroupNo, c.SubGroup, c.Component!.GroupId, c.Component.SubGroup);
                    bool isCoax = m is not null && (
                        string.Equals(m.GtcGenericClassId, "ADCNUT", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(m.GtcGenericClassId, "ADSEAL", StringComparison.OrdinalIgnoreCase) ||
                        c.GroupNo == 4);
                    return new { Child = c, IsCoaxial = isCoax };
                })
                .OrderBy(x => x.IsCoaxial ? 1 : 0)             // koaxial erst nach normalen
                .ThenByDescending(x => x.Child.PosIndex)        // innerhalb: PosIndex desc
                .Select((x, i) => new AssemblyChild
                {
                    ProductId = x.Child.CompId,
                    ReferenceDesignator = (i + 1).ToString(),
                })
                .ToList(),
        };

        ApplyValueMapping(p.Properties, mapping, asm.GetVal);
        ApplyConditionalValueMapping(p.Properties, mapping, asm.GetVal);
        ApplyScopedProperties(p.Properties, mapping, asm.GetVal);
        ApplyStaticProperties(p.Properties, mapping?.StaticProperties);

        // Fallback OAL aus Stacker (geometrisch berechnet) wenn das assembly_mapping
        // keinen Val→OAL-Slot setzt — sonst hätte die Assembly leere Properties und
        // Mastercam würde projection length aus dem Tool-Kind statt der gesamten
        // Assembly ableiten.
        if (!p.Properties.ContainsKey("OAL") && stack is { AssemblyOal: > 0 })
            p.Properties["OAL"] = Clean(stack.AssemblyOal);

        // Fallback DC/DCX: assembly bekommt den Schneid-Durchmesser des Cutter-Kindes
        // (tool_item, Group≠1000), wenn das assembly_mapping keinen DC-Slot setzt.
        // Ohne diesen Fallback hat die Assembly keine DC-Property und CAM muss den
        // Durchmesser aus dem Cutter-Kind ableiten — was bei mehreren tool_items
        // (Wendeplatten als ITINSRT plus Cutter-Body) nicht eindeutig ist.
        // ResolveCutterDc (Val→DC-Mapping des Cutters) hat Vorrang — der Stacker-
        // AssemblyDc ist eine AABB-Eckpunkt-Hülle ALLER Placements (inkl. Holder)
        // und damit für jede Drill-/Mill-Assembly mit HSK63-Halter ~89mm (= 63·√2),
        // völlig unbrauchbar als Cutting-Diameter. Hülle nur als Last-Resort, wenn
        // kein tool_item-Cutter mit DC-Mapping gefunden wurde.
        if (!p.Properties.ContainsKey("DC"))
        {
            double dc = ResolveCutterDc(children);
            if (dc <= 0 && stack is { AssemblyDc: > 0 }) dc = stack.AssemblyDc;
            if (dc > 0)
            {
                p.Properties["DC"]  = Clean(dc);
                if (!p.Properties.ContainsKey("DCX"))
                    p.Properties["DCX"] = Clean(dc);
            }
        }

        // Vorspannlänge / Auskraglänge = OAL_asm − LF_des_Hauptaufnahme-Halters.
        // ISO-13399-Code "LF" auf Assembly-Ebene = Auskraglänge (project length).
        // Hauptaufnahme = adaptive_item mit höchstem PosIndex.
        // Zusätzlich LGTA (vendor-spez. Tool Length Gauge Adjustment) emittieren —
        // das ist der Wert den Mastercam/CoroPlus als „Tool Projection" anzeigt.
        // Ohne LGTA fällt Mastercam auf die OAL des Schneidwerkzeug-Kindes zurück.
        var holderLf = ResolveHolderLf(children, stack);
        if (holderLf > 0 && p.Properties.TryGetValue("OAL", out var oalObj))
        {
            var oal = ToDouble(oalObj, 0);
            if (holderLf < oal)
            {
                var projection = Clean(oal - holderLf);
                p.Properties["LF"]   = projection;
                p.Properties["LGTA"] = projection;
                // KEIN LU = projection: LU (usable length / 71EBB33490FDA) ist die
                // Schneid-/Plattenlänge, NICHT die Auskraglänge. LU=projection (236)
                // ließ GO2cam das Schneidwerkzeug 236 statt ~22 lang zeichnen → Platte
                // 214 zu weit (236−22). Auskraglänge bleibt LF/LGTA. LU siehe unten.
            }
        }

        // LU (usable length) der Assembly = OAL des Schneid-Cutters (= Plattenlänge),
        // NICHT die Auskraglänge. GO2cam zeichnet das Schneidwerkzeug sonst um
        // (LU − Plattenlänge) zu lang (236 statt 22 → 214 zu weit). User-Feedback 2026-06.
        if (!p.Properties.ContainsKey("LU"))
        {
            double cutterLen = ResolveCutterOal(children);
            if (cutterLen > 0) p.Properties["LU"] = Clean(cutterLen);
        }

        // Wendeplattenbohrer mit Bohrkörper als Schaft (Gruppe-35-Platte +
        // Gruppe-2-Körper): LF/LGTA = LU = Plattenlänge (Cutter-OAL), NICHT die
        // Auskraglänge. GO2cam zeichnet das Schneidwerkzeug sonst um (Projektion −
        // Plattenlänge) zu lang (236 statt 22). Eng begrenzt auf diese modulare
        // Struktur, damit Schaftfräser/Kaiser-Bohrer (Projektion) unberührt bleiben.
        bool hasGroup35Cutter = children.Any(c => c.Component != null
            && (c.GroupNo == 35 || c.Component.GroupId == 35));
        bool hasGroup2Body = children.Any(c => c.Component != null
            && (c.GroupNo == 2 || c.Component.GroupId == 2));
        if (hasGroup35Cutter && hasGroup2Body
            && p.Properties.TryGetValue("LU", out var luForLf))
        {
            var lu = ToDouble(luForLf, 0);
            if (lu > 0) { p.Properties["LF"] = Clean(lu); p.Properties["LGTA"] = Clean(lu); }
        }

        // No axis_placements on assembly — per GTC example/axis_test convention,
        // those are only on individual tool_item products (so the STP injector
        // rewrites each child's STP). The assembly is composed from children.
        return p;
    }

    /// Liefert die Spannmutter-LF (Val4 von 3:61) — Protrusion der Mutter vor der
    /// Halter-Stirn. Wird zum Anheben des Halter-LF im ER-Merge-Modus benutzt.
    private double ResolveSpannmutterLf(IReadOnlyList<AssemblyChildRow> children)
    {
        foreach (var c in children)
        {
            if (c.Component is null) continue;
            if (c.GroupNo != 3 || c.SubGroup != 61) continue;
            var smMapping = _mapping.FindForComponent(c.GroupNo, c.SubGroup, c.Component.GroupId, c.Component.SubGroup);
            if (smMapping is null) continue;
            foreach (var (valKey, propCode) in smMapping.ValueToProperty)
            {
                if (!string.Equals(propCode, "LF", StringComparison.OrdinalIgnoreCase)) continue;
                if (!valKey.StartsWith("Val", StringComparison.OrdinalIgnoreCase)) continue;
                if (!int.TryParse(valKey.AsSpan(3), out var idx)) continue;
                var v = c.Component.GetVal(idx);
                if (v is not null) return v.Value;
            }
            break;
        }
        return 0;
    }

    /// Liefert den DC des Cutter-Body-Kindes (tool_item, Group ≠ 1000) als Fallback
    /// für den Assembly-DC. Wendeplatten (Group 1000) werden ausgeschlossen, weil
    /// deren DC-Slot der Insert-IC ist (Inkreis-Durchmesser der Schneidplatte),
    /// nicht der Werkzeug-Schneid-Durchmesser.
    private double ResolveCutterDc(IReadOnlyList<AssemblyChildRow> children)
    {
        foreach (var child in children)
        {
            if (child.Component is null) continue;
            if (child.GroupNo == 1000 || child.Component.GroupId == 1000) continue;
            var cm = _mapping.FindForComponent(child.GroupNo, child.SubGroup, child.Component.GroupId, child.Component.SubGroup);
            if (cm is null) continue;
            if (!string.Equals(cm.ToolType, "tool_item", StringComparison.OrdinalIgnoreCase)) continue;
            var dc = ResolveValSlotValue(cm.DcVal, child.Component.GetVal);
            var asDouble = ToDouble(dc, 0);
            if (asDouble > 0) return asDouble;
        }
        return 0;
    }

    /// OAL (= Länge) des Schneid-Cutters (tool_item, Group≠1000). Wird als Assembly-LU
    /// (usable length / Plattenlänge) genutzt — NICHT die Auskraglänge.
    private double ResolveCutterOal(IReadOnlyList<AssemblyChildRow> children)
    {
        foreach (var child in children)
        {
            if (child.Component is null) continue;
            if (child.GroupNo == 1000 || child.Component.GroupId == 1000) continue;
            var cm = _mapping.FindForComponent(child.GroupNo, child.SubGroup, child.Component.GroupId, child.Component.SubGroup);
            cm = ApplyVariant(cm, child.Component);
            if (cm is null) continue;
            if (!string.Equals(cm.ToolType, "tool_item", StringComparison.OrdinalIgnoreCase)) continue;
            var oal = ResolveValSlotValue(cm.OalVal, child.Component.GetVal);
            var asDouble = ToDouble(oal, 0);
            if (asDouble > 0) return asDouble;
        }
        return 0;
    }

    private double ResolveHolderLf(IReadOnlyList<AssemblyChildRow> children, StackerOutput? stack)
    {
        // Hauptaufnahme = adaptive_item mit höchstem PosIndex, das KEIN koaxiales
        // Zubehör (ADCNUT-Schraube, ADSEAL-Dichtscheibe) ist und nicht via
        // include_in_catalog=false aus dem Katalog gefiltert wird. Sonst gewinnt
        // bei AXD4000-Style-Assemblies die Zylinderschraube (PosIndex 3, ADCNUT,
        // tool_type adaptive_item) als „Halter" und LF/LGTA bleibt 0.
        // Plus: ADSEAL-Dichtscheibe (3:62) wird auch ausgeschlossen — die wird
        // separat als Halter-LF-Verlängerer addiert (siehe unten).
        var holder = children
            .Where(c => c.Component != null)
            .Select(c => new
            {
                Row = c,
                Mapping = _mapping.FindForComponent(c.GroupNo, c.SubGroup, c.Component!.GroupId, c.Component.SubGroup),
            })
            .Where(x => x.Mapping != null
                     && string.Equals(x.Mapping!.ToolType, "adaptive_item", StringComparison.OrdinalIgnoreCase)
                     && x.Mapping.IncludeInCatalog
                     && !string.Equals(x.Mapping.GtcGenericClassId, "ADCNUT", StringComparison.OrdinalIgnoreCase)
                     && !string.Equals(x.Mapping.GtcGenericClassId, "ADSEAL", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.Row.PosIndex)
            .FirstOrDefault();
        if (holder?.Mapping is null || holder.Row.Component is null) return 0;

        double holderLf = 0;
        foreach (var (valKey, propCode) in holder.Mapping.ValueToProperty)
        {
            if (!string.Equals(propCode, "LF", StringComparison.OrdinalIgnoreCase)) continue;
            if (!valKey.StartsWith("Val", StringComparison.OrdinalIgnoreCase)) continue;
            if (!int.TryParse(valKey.AsSpan(3), out var idx)) continue;
            var v = holder.Row.Component.GetVal(idx);
            if (v is not null) { holderLf = v.Value; break; }
        }
        // Mesh-Fallback: wenn der LF-Val-Slot in der DB leer/0 ist (oder das
        // Mapping ihn nicht trifft), aus der Halter-Bbox ableiten — der
        // Halter-Mesh-Origin sitzt per MDM-Konvention auf der Gauge-Line, damit
        // ist bbox.MaxX = X-Position der Front-Face = LF. Ohne diesen Fallback
        // emittiert der Catalog kein Assembly.LF/LGTA, und MC zeigt als
        // „Tool Projection" den cutter.LF statt der echten Projection
        // (= OAL_Assembly − holder.LF).
        if (holderLf <= 0 && stack?.Bboxes != null)
        {
            var compId = holder.Row.Component.Manufact_ID.Trim();
            if (stack.Bboxes.TryGetValue(compId, out var bb) && bb.MaxX > 0)
                holderLf = bb.MaxX;
        }
        if (holderLf <= 0) return 0;

        // Spannmutter (3:61, ADCNUT).LF (Val4) = Protrusion der Mutter vor der Halter-
        // Stirn → addiert auf effektive Halter-Stirn.
        // Spannzange (3:50, ADPCL).ZINS (Val5) = Tool-Insertion-Offset (negativ wenn
        // tap reference INNEN sitzt) → addiert auf effektive Halter-Stirn.
        // Vorspannlänge = OAL - (holder.LF + Spannmutter.LF + Spannzange.ZINS).
        //   Bsp ER-32 ASM P5279501;3: 114.5 - (80 + 4.5 + 0) = 30
        //   Bsp ER-25 Tap ASM EP2051302-M10;1: 161 - (100 + 0 + -4) = 65
        holderLf += ResolveValAsLength(children, groupId: 3, subGroup: 61, propCode: "LF");
        holderLf += ResolveValAsLength(children, groupId: 3, subGroup: 50, propCode: "ZINS");
        return holderLf;
    }

    private double ResolveValAsLength(IReadOnlyList<AssemblyChildRow> children, int groupId, int subGroup, string propCode)
    {
        foreach (var c in children)
        {
            if (c.Component is null) continue;
            if (c.GroupNo != groupId || c.SubGroup != subGroup) continue;
            var m = _mapping.FindForComponent(c.GroupNo, c.SubGroup, c.Component.GroupId, c.Component.SubGroup);
            if (m is null) continue;
            foreach (var (valKey, code) in m.ValueToProperty)
            {
                if (!string.Equals(code, propCode, StringComparison.OrdinalIgnoreCase)) continue;
                if (!valKey.StartsWith("Val", StringComparison.OrdinalIgnoreCase)) continue;
                if (!int.TryParse(valKey.AsSpan(3), out var idx)) continue;
                var v = c.Component.GetVal(idx);
                if (v is not null) return v.Value;
            }
            break;
        }
        return 0;
    }

    /// Per-component PCS/MCS/CSW. The DLL injects these as AXIS2_PLACEMENT_3D
    /// entries into the part's own STP file, which is how the assembly's
    /// component layout gets baked into the published GTC package.
    ///
    /// PCS = the part's "nullpunkt" relative to the assembly origin. The stacker
    ///       gives us this in MDM frame (X = tool axis, machine→tip); we convert
    ///       to GTC frame (Z = tool axis, machine = +Z, tip = -Z) via:
    ///         GTC.x = MDM.y, GTC.y = MDM.z, GTC.z = -MDM.x
    /// MCS = machine connection face, expressed relative to PCS in part-local terms.
    /// CSW = cutting tip (only on tool_item products), relative to PCS.
    /// ISO-13399 / GTC Konvention für Per-Bauteil axis_placements:
    ///   adaptive_item (Halter / Aufnahme):
    ///     CSW (Workpiece-Seite) am Nullpunkt [0,0,0]
    ///     PCS (Part Coord System) um Nominallänge LF (sonst OAL) versetzt
    ///   tool_item (Schneidwerkzeug):
    ///     nur PCS am Nullpunkt — kein CSW
    /// MCS wird in keinem Fall emittiert.
    private static AxisPlacements? BuildComponentAxisPlacements(
        string compId, string toolType, string? gtcClassId, StackerOutput? stack,
        Dictionary<string, object> properties, GroupMapping? gm = null, ToolComp? comp = null)
    {
        if (stack is null) return null;
        if (!stack.Bboxes.TryGetValue(compId, out var bb)) return null;
        if (bb.IsEmpty) return null;

        // pcs_from_stack: PCS-Origin = Stacker-Cumulative-Position statt [0,0,0].
        // Für Komponenten, deren Nullpunkt an einer definierten Stack-Position
        // sitzen muss (z.B. Bohrkörper-Nullpunkt an Halter-Nominallänge).
        double pcsX = 0;
        if (gm?.PcsFromStack == true && stack.Placements.TryGetValue(compId, out var stackPl))
            pcsX = stackPl.TranslateX;

        // MDM-Source-STPs sind in WORLD-X ausgerichtet. axis_z zeigt von Schneide
        // zur Maschinenseite (-X), axis_x bleibt auf +Z (radial).
        //   axis_z = (-1, 0, 0)
        //   axis_x = ( 0, 0, 1)
        // CSW-Origin liegt am Tip bei +LF in WORLD-X.
        var axisZ = new double[] { -1, 0, 0 };
        var axisX = new double[] {  0, 0, 1 };

        if (string.Equals(toolType, "tool_item", StringComparison.OrdinalIgnoreCase))
        {
            // Wenn das Tool eine ZPSC-Property hat (Z-Pos. Schraube), zusätzlich
            // CSW emittieren — daran hängen koaxial-platzierte Folge-Children
            // (Schrauben/Muttern) via {CSW.CSW.CSW}-Kette. Ohne CSW würde die
            // Schraube am Assembly-Origin landen, weil der Chain-Anker fehlt.
            var pcs = new AxisOrigin
            {
                Origin = new double[] { Clean(pcsX), 0, 0 },
                AxisZ  = axisZ,
                AxisX  = axisX,
            };
            AxisOrigin? csw = null;
            if (properties.TryGetValue("ZPSC", out var zpscObj))
            {
                var zpsc = ToDouble(zpscObj, 0);
                if (zpsc != 0)
                {
                    csw = new AxisOrigin
                    {
                        Origin = new double[] { Clean(zpsc), 0, 0 },
                        AxisZ  = axisZ,
                        AxisX  = axisX,
                    };
                }
            }
            // Schneidwerkzeug ohne ZPSC: CSW am Schneidpunkt (vorderes Mesh-Extrem
            // bbox.MaxX in +X). Eric Livres Importer platziert über MCS + CSW — ohne
            // CSW schwebt das Tool (z.B. die WP-Spitze eines modularen Bohrers).
            // Analog zu adaptive_items, die immer ein CSW emittieren.
            csw ??= new AxisOrigin
            {
                Origin = new double[] { Clean(bb.MaxX), 0, 0 },
                AxisZ  = axisZ,
                AxisX  = axisX,
            };
            return new AxisPlacements
            {
                Pcs = pcs,
                Mcs = new AxisOrigin { Origin = new double[] { 0, 0, 0 }, AxisZ = axisZ, AxisX = axisX },
                Csw = csw,
            };
        }

        // adaptive_item — PCS am Origin, CSW am Tip (LF-Distanz in +X).
        double refDist = bb.MaxX - bb.MinX;
        if (properties.TryGetValue("LF", out var lfObj))
            refDist = ToDouble(lfObj, refDist);
        else if (properties.TryGetValue("OAL", out var oalObj))
            refDist = ToDouble(oalObj, refDist);

        // csw_val (Mapping/Variante): expliziter Val-Slot für die CSW-Distanz —
        // überschreibt LF/OAL. Nötig wenn der nächste Komponenten-Sitz NICHT bei
        // LF liegt (z.B. modularer Bohrkörper: WP-Spitze sitzt an der Front/OAL).
        if (gm?.CswVal is { Length: > 0 } cswKey
            && cswKey.StartsWith("Val", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(cswKey.AsSpan(3), out var cswIdx)
            && comp?.GetVal(cswIdx) is { } cswVal && cswVal >= 0)
            refDist = cswVal;

        // ADCNUT (Spannmutter), ADSEAL (Dichtscheibe), ADPCL (Spannzange) sind alle
        // koaxial im ER-Spannsystem — sie sitzen konzentrisch um/in der Werkzeug-
        // Achse und addieren KEINE Werkzeug-Länge zur Stack-Kette. CSW = Origin damit
        // sie keinen Versatz für nachfolgende Children erzeugen.
        // ADPCL: ohne diesen Branch würde der Spannzangen-OAL (z.B. 40mm) die Tool-
        // Position um 40mm nach vorne pushen und Mastercam zeigt eine Projection-
        // Length die um die Spannzangen-Länge zu groß ist.
        bool isCoaxialAccessory =
            string.Equals(gtcClassId, "ADCNUT", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(gtcClassId, "ADSEAL", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(gtcClassId, "ADPCL",  StringComparison.OrdinalIgnoreCase);
        if (isCoaxialAccessory) refDist = 0;

        // CSW (Werkstück-Connection / nächster Komponentensitz): bei pcs_from_stack
        // auf die Mesh-Front (Stacker-Pos + bbox.MaxX), sonst klassisch bei refDist.
        double cswX = gm?.PcsFromStack == true ? pcsX + bb.MaxX : refDist;

        return new AxisPlacements
        {
            Pcs = new AxisOrigin
            {
                Origin = new double[] { Clean(pcsX), 0, 0 },
                AxisZ  = axisZ,
                AxisX  = axisX,
            },
            // MCS (Maschinen-Connection) am Bauteil-Ursprung: der Consumer legt die
            // Kind-MCS auf die Eltern-CSW → der Bauteil-Nullpunkt landet exakt an der
            // Eltern-Werkstückfläche (stabile, GTC-native Connection-Verkettung für
            // beliebige Tiefe, statt (0,0,0)-Transform am Assembly-Ursprung).
            Mcs = new AxisOrigin
            {
                Origin = new double[] { Clean(pcsX), 0, 0 },
                AxisZ  = axisZ,
                AxisX  = axisX,
            },
            Csw = new AxisOrigin
            {
                Origin = new double[] { Clean(cswX), 0, 0 },
                AxisZ  = axisZ,
                AxisX  = axisX,
            },
        };
    }

    private Documents? BuildAssemblyDocuments(string asmId)
    {
        var full = _docs.Resolve(asmId, prefix: "", isAssembly: true);
        if (full is null) return null;
        // Nur Bild behalten — 3D-Modell und 2D-Zeichnung weglassen.
        return new Documents { Picture = full.Picture };
    }

    /// True für Schneidplatten-/Insert-Klassen: ITINSRT (Fräs-/ISO-Wendeplatte)
    /// und INSC* (Dreh-/Gewinde-/Stech-Inserts, z.B. INSCPRFG/INSCTRN). Solche
    /// Items sitzen AM Werkzeug und sind nie die Werkzeug-Hauptklasse — die
    /// Assembly darf ihre Klasse nicht von ihnen erben und die Cutter-Connection-
    /// Suche muss sie überspringen. (Die Chain-Mitgliedschaft regelt separat nur
    /// ITINSRT aus — Dreh-Inserts bleiben als {CSW}-Item in der Kette, wie bei Sandvik.)
    private static bool IsCuttingInsertClass(string? gtcClassId)
        => !string.IsNullOrEmpty(gtcClassId)
           && (string.Equals(gtcClassId, "ITINSRT", StringComparison.OrdinalIgnoreCase)
               || gtcClassId.StartsWith("INSC", StringComparison.OrdinalIgnoreCase));

    private static double ToDouble(object? v, double fallback)
        => v switch
        {
            float f => f,
            double d => d,
            int i => i,
            long l => l,
            _ => fallback,
        };

    /// Rundet Krümel-Floats (≈ 0 oder mit Float-Drift) auf saubere Werte —
    /// vermeidet Catalog-Werte wie "-9.5367431640625E-07" und "-0", die manche
    /// GTC-Parser ablehnen.
    private static double Clean(double v)
    {
        if (Math.Abs(v) < 1e-4) return 0.0;
        return Math.Round(v, 4);
    }

    /// Per-Varianten-Override: liefert ein effektives GroupMapping, bei dem die
    /// erste über ClampMe/ClampNext (Substring, case-insensitive) matchende
    /// Variante ihre gesetzten Felder über das Basis-Mapping legt. Ohne Treffer
    /// (oder ohne Variants) wird das Basis-Mapping unverändert zurückgegeben.
    /// Nötig für Sammelgruppen (35:0, 2:71), die strukturell unterschiedliche
    /// Werkzeuge mit abweichenden Val-Layouts/Klassen/Connections enthalten.
    private static GroupMapping? ApplyVariant(GroupMapping? gm, ToolComp? comp)
    {
        if (gm?.Variants is null || gm.Variants.Count == 0 || comp is null) return gm;
        var cm = comp.ClampMe?.Trim() ?? "";
        var cn = comp.ClampNext?.Trim() ?? "";
        foreach (var v in gm.Variants)
        {
            bool hasCond = !string.IsNullOrEmpty(v.MatchClampMe) || !string.IsNullOrEmpty(v.MatchClampNext);
            if (!hasCond) continue;
            bool meOk = string.IsNullOrEmpty(v.MatchClampMe)
                || cm.Contains(v.MatchClampMe!, StringComparison.OrdinalIgnoreCase);
            bool nextOk = string.IsNullOrEmpty(v.MatchClampNext)
                || cn.Contains(v.MatchClampNext!, StringComparison.OrdinalIgnoreCase);
            if (!(meOk && nextOk)) continue;

            return new GroupMapping
            {
                Description                = gm.Description,
                GtcGenericClassId          = v.GtcGenericClassId ?? gm.GtcGenericClassId,
                GtcVendorClassId           = v.GtcVendorClassId  ?? gm.GtcVendorClassId,
                ToolType                   = gm.ToolType,
                ValueToProperty            = v.ValueToProperty            ?? gm.ValueToProperty,
                StaticProperties           = v.StaticProperties           ?? gm.StaticProperties,
                ScopedProperties           = gm.ScopedProperties,
                ConditionalValueToProperty = v.ConditionalValueToProperty ?? gm.ConditionalValueToProperty,
                ConnectionInterfaces       = v.ConnectionInterfaces       ?? gm.ConnectionInterfaces,
                OalVal                     = v.OalVal ?? gm.OalVal,
                LfVal                      = v.LfVal  ?? gm.LfVal,
                CswVal                     = v.CswVal ?? gm.CswVal,
                DcVal                      = v.DcVal  ?? gm.DcVal,
                PcsFromStack               = v.PcsFromStack ?? gm.PcsFromStack,
                Axis                       = gm.Axis,
                IncludeInCatalog           = gm.IncludeInCatalog,
                ClampMeOverrides           = gm.ClampMeOverrides,
                ConnectionAliases          = gm.ConnectionAliases,
                AutoDetected               = gm.AutoDetected,
            };
        }
        return gm;
    }

    /// ClampMe-basierter Override-Lookup: liefert den passenden Override-Block
    /// fuer den ToolComp-ClampMe-Wert (case-insensitive Trim-Match) oder null
    /// wenn das Mapping keine Overrides definiert oder ClampMe nicht matcht.
    private static ClampMeOverride? ResolveClampMeOverride(GroupMapping? gm, string? clampMe)
    {
        if (gm?.ClampMeOverrides is null) return null;
        if (string.IsNullOrWhiteSpace(clampMe)) return null;
        var key = clampMe.Trim();
        foreach (var (k, v) in gm.ClampMeOverrides)
        {
            if (string.Equals(k.Trim(), key, StringComparison.OrdinalIgnoreCase))
                return v;
        }
        return null;
    }

    /// Hersteller-Name aus der ToolVendor-Tabelle via Manuf_Code. Liefert null
    /// wenn der Code 0 ist (Default-/Unset-Wert) oder nicht in der Vendor-Map
    /// gefunden — dann wird kein Manufacturer-Feld in den Catalog emittiert.
    private static string? ResolveVendorName(int manufCode, IReadOnlyDictionary<int, string> vendors)
    {
        if (manufCode <= 0) return null;
        if (!vendors.TryGetValue(manufCode, out var name)) return null;
        var trimmed = name.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    /// Vendor-Class-Id-Resolver mit Template-Substitution:
    /// <list type="number">
    ///  <item>Wenn das Mapping ein <c>gtc_vendor_class_id</c> mit Platzhaltern
    ///        (<c>{ClampMe}</c> / <c>{ClampNext}</c>) enthaelt UND eine Komponente
    ///        vorliegt, werden die Platzhalter aus
    ///        <c>ToolComp.ClampMe</c>/<c>ToolComp.ClampNext</c> befuellt
    ///        (mit optionalem Alias-Mapping aus
    ///        <see cref="GroupMapping.ConnectionAliases"/>, Bindestriche entfernt).
    ///        Beispiel: <c>"ADPRS_M{ClampMe}_W{ClampNext}"</c> mit
    ///        <c>ClampMe="ZYL-01"</c>, <c>ClampNext="HORN-V06"</c>
    ///        → <c>"ADPRS_MZYL01_WHORNV06"</c>. Damit kann dieselbe Group:Sub
    ///        beliebig viele Varianten ohne pro-Variante-Override tragen —
    ///        Datentriebigkeit im Vendor-ID-Schema.</item>
    ///  <item>Statischer Wert (kein <c>{...}</c>) wird verbatim uebernommen —
    ///        Legacy-Verhalten fuer eindeutige Gruppen.</item>
    ///  <item>Fallback <c>{generic}_DEFAULT</c> wenn kein Template gesetzt
    ///        (GTC-Converter erwartet ein nicht-leeres Feld).</item>
    /// </list>
    private static string ResolveVendorClassId(GroupMapping? gm, ToolComp? comp)
    {
        if (gm?.GtcVendorClassId is { Length: > 0 } template)
        {
            return comp is not null
                ? ConnectionResolver.ResolveVendorClassIdTemplate(template, gm, comp.ClampMe, comp.ClampNext)
                : template;
        }
        if (!string.IsNullOrWhiteSpace(gm?.GtcGenericClassId)) return gm.GtcGenericClassId + "_DEFAULT";
        return "";
    }

    /// Assembly STP shares the holder's mesh frame (holder fixed at origin by stacker).
    /// MCS (machine spindle face) at the assembly origin; CSW at the cutting tip
    /// of the assembled tool, expressed along -Z per GTC convention.
    private static AxisPlacements? BuildAssemblyAxisPlacements(StackerOutput? stack)
    {
        if (stack is null) return null;
        var oal = stack.AssemblyOal;
        if (oal <= 0) return null;
        return new AxisPlacements
        {
            Pcs = new AxisOrigin { Origin = new double[] { 0, 0, 0 } },
            Mcs = new AxisOrigin { Origin = new double[] { 0, 0, 0 } },
            Csw = new AxisOrigin
            {
                Origin = new double[] { 0, 0, Clean(-oal) },
                AxisZ  = new double[] { 0, 0, -1 },
                AxisX  = new double[] { 1, 0, 0 },
            },
        };
    }

    private static void ApplyValueMapping(Dictionary<string, object> dest, GroupMapping? mapping, Func<int, float?> getVal)
    {
        if (mapping is null) return;
        foreach (var (valKey, propCode) in mapping.ValueToProperty)
        {
            if (!valKey.StartsWith("Val", StringComparison.OrdinalIgnoreCase)) continue;
            if (!int.TryParse(valKey.AsSpan(3), out var idx)) continue;
            var v = getVal(idx);
            if (v is null) continue;
            // Mehrere Property-Codes pro Val via Semikolon: "DMM;DCON" emittiert
            // beide Properties mit demselben Wert. Nützlich z.B. damit Schaft-Ø
            // sowohl als ISO-Standalone (DMM) als auch als Connection-Diameter
            // (DCON) verfügbar ist — verschiedene CAM-Systeme lesen unterschiedlich.
            foreach (var code in propCode.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                dest[code] = v.Value;
        }
    }

    /// Vorzeichen-abhängiges Mapping — z.B. Val7 < 0 → CHW (Fasen-Breite),
    /// Val7 > 0 → RE (Eckenradius). Wert wird IMMER absolut emittiert; Val=0
    /// produziert keine Property.
    private static void ApplyConditionalValueMapping(Dictionary<string, object> dest, GroupMapping? mapping, Func<int, float?> getVal)
    {
        if (mapping?.ConditionalValueToProperty is null) return;
        foreach (var (valKey, cond) in mapping.ConditionalValueToProperty)
        {
            if (!valKey.StartsWith("Val", StringComparison.OrdinalIgnoreCase)) continue;
            if (!int.TryParse(valKey.AsSpan(3), out var idx)) continue;
            var v = getVal(idx);
            if (v is null) continue;
            string? code = v.Value > 0 ? cond.Positive
                         : v.Value < 0 ? cond.Negative
                         : null;
            if (string.IsNullOrEmpty(code)) continue;
            dest[code] = Math.Abs(v.Value);
        }
    }

    /// Emits properties of the form `"KAPR": { "value": 90, "name_scope": "titp" }`.
    private static void ApplyScopedProperties(Dictionary<string, object> dest, GroupMapping? mapping, Func<int, float?> getVal)
    {
        if (mapping?.ScopedProperties is null) return;
        foreach (var (valKey, scoped) in mapping.ScopedProperties)
        {
            if (!valKey.StartsWith("Val", StringComparison.OrdinalIgnoreCase)) continue;
            if (!int.TryParse(valKey.AsSpan(3), out var idx)) continue;
            var v = getVal(idx);
            if (v is null) continue;
            dest[scoped.Code] = new ScopedValue { Value = v.Value, NameScope = scoped.NameScope };
        }
    }

    /// Copies constant properties (BMC, HAND, BBD, CCMS, …) verbatim into the
    /// product. Values come straight from the mapping JSON and are emitted as-is.
    private static void ApplyStaticProperties(Dictionary<string, object> dest, Dictionary<string, object>? statics)
    {
        if (statics is null) return;
        foreach (var (k, v) in statics)
        {
            if (v is null) continue;
            dest[k] = v;
        }
    }

    /// Emits properties sourced from ToolComp DB COLUMNS (not Val slots), per the
    /// mapping's column_to_property table. Most importantly HAND from the coded
    /// Direction column: 1 = L (left); 0 OR NULL = R (right). NULL defaults to R
    /// because the overwhelming majority of turning tools are right-hand (e.g.
    /// RFA/SCLCR holders) — confirmed by the user. Other supported columns pass
    /// their trimmed string value (or Weight) through. Multiple codes per column
    /// via ';'.
    private static void ApplyColumnMapping(Dictionary<string, object> dest, GroupMapping? mapping, ToolComp comp)
    {
        if (mapping?.ColumnToProperty is null) return;
        foreach (var (column, propCode) in mapping.ColumnToProperty)
        {
            object? value = column switch
            {
                "Direction" => comp.Direction == 1 ? "L" : "R", // 1 = L; 0 or NULL = R
                "User1"     => Trim(comp.User1),
                "User2"     => Trim(comp.User2),
                "User3"     => Trim(comp.User3),
                "User4"     => Trim(comp.User4),
                "Design"    => Trim(comp.Design),
                "KeyWord"   => Trim(comp.KeyWord),
                "Weight"    => comp.Weight,
                _           => null,
            };
            if (value is null) continue;
            if (value is string s && s.Length == 0) continue;
            foreach (var code in propCode.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                dest[code] = value;
        }

        static string? Trim(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
    }

    /// Extrahiert ISO-13399-Code-Properties aus dem Bezeichnungs-String (oder der
    /// Manufact_ID) per Regex mit benannten Gruppen — die Codes (Plattenform,
    /// Sitzgroesse, Hand, Einstellwinkel ...) stecken im Namen wie SCLCR2525X09
    /// oder 254RG-16CC01-110, nicht in Val-Slots. Jede benannte Gruppe → Property;
    /// optionale value_maps uebersetzen das Token (z.B. "RG" → "T"). Emittiert als
    /// String (ISO-Code-Properties sind Strings). Keine Treffer/leerer Pattern → no-op.
    private static void ApplyDesignationParser(Dictionary<string, object> dest, GroupMapping? mapping, ToolComp comp)
    {
        var dp = mapping?.DesignationParser;
        if (dp is null || string.IsNullOrWhiteSpace(dp.Pattern)) return;
        var text = (string.Equals(dp.Source, "id", StringComparison.OrdinalIgnoreCase)
                    ? comp.Manufact_ID : comp.Description)?.Trim();
        if (string.IsNullOrEmpty(text)) return;

        System.Text.RegularExpressions.Match m;
        try
        {
            m = System.Text.RegularExpressions.Regex.Match(text, dp.Pattern,
                System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        }
        catch { return; } // ungueltiges Pattern → still ignorieren
        if (!m.Success) return;

        foreach (var (groupName, propCode) in dp.Groups)
        {
            var grp = m.Groups[groupName];
            if (!grp.Success) continue;
            var val = grp.Value?.Trim();
            if (string.IsNullOrEmpty(val)) continue;
            if (dp.ValueMaps is not null
                && dp.ValueMaps.TryGetValue(groupName, out var vm)
                && vm.TryGetValue(val, out var mapped))
                val = mapped;
            if (string.IsNullOrEmpty(val)) continue;
            foreach (var code in propCode.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                dest[code] = val;
        }
    }

    /// Wraps top-level properties named in <c>property_classes</c> into a
    /// <see cref="ClassedValue"/> so the gtcparser binds them under the given PLIB
    /// class instead of the registry default. Run AFTER all property emitters so
    /// every emitted value (Val/static/column/designation) can be re-classed. Only
    /// touches already-present scalar properties; skips ScopedValue/ClassedValue.
    private static void ApplyPropertyClasses(Dictionary<string, object> dest, GroupMapping? mapping)
    {
        if (mapping?.PropertyClasses is null) return;
        foreach (var (code, spec) in mapping.PropertyClasses)
        {
            if (string.IsNullOrEmpty(spec)) continue;
            if (!dest.TryGetValue(code, out var existing)) continue;
            if (existing is ClassedValue or ScopedValue) continue;
            // Spec format "BSU" (version defaults to 001) or "BSU#version"
            // (e.g. "71DDA089C8D1E#003") — PLIB classes carry a version that GTC
            // consumers validate; the insert-identity/cutting classes are '003'.
            var hash = spec.IndexOf('#');
            var bsu = hash > 0 ? spec[..hash] : spec;
            var ver = hash > 0 ? spec[(hash + 1)..] : null;
            dest[code] = new ClassedValue { Value = existing, ClassBsu = bsu, ClassVersion = ver };
        }
    }

    private static void ApplyConnectionInterfaces(Product p, GroupMapping? mapping, Func<int, float?> getVal,
                                                  ClampMeOverride? clampOverride = null,
                                                  ToolComp? comp = null)
    {
        if (mapping?.ConnectionInterfaces is null) return;
        p.ConnectionInterfaces = new();
        foreach (var iface in mapping.ConnectionInterfaces)
        {
            // Connection-Code-Aufloesung in Reihenfolge:
            //  1. ClampMeOverride.MachineConnectionCode (nur machine-Seite) — Legacy.
            //  2. from_db (ClampMe / ClampNext) per-Komponente — datengetrieben, skaliert
            //     auf beliebig viele Schnittstellen-Varianten innerhalb derselben Group:Sub.
            //  3. Statischer iface.ConnectionCode aus dem Mapping — Default.
            string? connectionCode = ConnectionResolver.ResolveConnectionCode(
                iface, mapping, comp?.ClampMe, comp?.ClampNext);
            if (clampOverride?.MachineConnectionCode is { Length: > 0 } overrideCode
                && string.Equals(iface.Side, "machine", StringComparison.OrdinalIgnoreCase))
            {
                connectionCode = overrideCode;
            }
            var ci = new ConnectionInterface
            {
                Side = iface.Side,
                ConnectionCode = connectionCode ?? "",
            };
            ApplyValueMapping(ci.Properties, new GroupMapping { ValueToProperty = iface.ValueToProperty }, getVal);
            ApplyStaticProperties(ci.Properties, iface.StaticProperties);

            // Fallback: GTC-Converter braucht eine nicht-leere properties-Struktur auf
            // jeder ConnectionInterface. Wenn alle gemappten Vals NULL waren UND keine
            // static_properties greifen, ziehen wir DCON aus dem Haupt-DC-Slot.
            if (ci.Properties.Count == 0)
            {
                var dcVal = ResolveValSlotValue(mapping.DcVal, getVal);
                if (dcVal is not null)
                    ci.Properties["DCON"] = dcVal;
            }
            p.ConnectionInterfaces.Add(ci);
        }
    }

    private static object? ResolveValSlotValue(string? slot, Func<int, float?> getVal)
    {
        if (string.IsNullOrEmpty(slot) || !slot.StartsWith("Val", StringComparison.OrdinalIgnoreCase)) return null;
        if (!int.TryParse(slot.AsSpan(3), out var idx)) return null;
        var v = getVal(idx);
        return v is null ? null : (object)v.Value;
    }
}
