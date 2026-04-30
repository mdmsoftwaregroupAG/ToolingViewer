using System.Text.RegularExpressions;
using MdmTooling.Core.Models;
using MdmTooling.Data.Entities;
using MdmTooling.Gtc.Mapping;

namespace MdmTooling.Gtc.Stacker;

/// Computes the axial position of each assembly child along the tool axis.
///
/// Convention:
///   Tool tip at X = 0
///   Components stack toward NEGATIVE X (machine side)
///   PosIndex 0 → tool tip; higher PosIndex → toward machine
///
/// Algorithm (per child, in PosIndex order):
///   - Read child group mapping (oal_val, lf_val, axis)
///   - lengthAlongAxis  = mapping.OalVal ? Vals[oal] : bbox-axis-size
///   - localTipPos      = bbox.maxAxis  (component's "tip" in its local coord system)
///   - translation along axis = currentX - localTipPos
///   - currentX -= lengthAlongAxis
public sealed class AssemblyStacker
{
    public sealed record ChildInput(
        int PosIndex,
        string CompId,
        BoundingBox Bbox,
        IReadOnlyList<float?> Vals,
        int? GroupId,
        int? SubGroup,
        string? Description,
        string? KeyWord,
        string? ClampMe = null);

    public sealed record ChildPlacement(
        int PosIndex,
        string CompId,
        float TranslateX, float TranslateY, float TranslateZ,
        float RotXDeg, float RotYDeg, float RotZDeg,
        float LengthAlongAxis,
        string Axis,
        bool MappingUsed,
        bool MountInsertUsed);

    public sealed record AssemblyContext(
        int? AssemblyGroupId,
        IReadOnlyList<float?> AssemblyVals);

    private readonly PropertyMappingFile _mapping;
    private readonly IReadOnlyList<ToolMountInsert> _mountInserts;
    private readonly AssemblyContext? _ctx;

    public AssemblyStacker(
        PropertyMappingFile mapping,
        IReadOnlyList<ToolMountInsert>? mountInserts = null,
        AssemblyContext? assemblyContext = null)
    {
        _mapping = mapping;
        _mountInserts = mountInserts ?? Array.Empty<ToolMountInsert>();
        _ctx = assemblyContext;
    }

    /// Linear-stack mode for ALL components:
    /// PosIndex 0 sits at the tool tip; subsequent ones stack toward negative axis.
    /// Each component's local MaxX is aligned with the cumulative cursor, then cursor
    /// advances by the component's bbox length.
    /// Additionally every placement is shifted by `axialOffset` (= ToolAssembly.Val3,
    /// the holder's nominal length), pushing the whole assembly forward along +X so
    /// the tool overhang matches the catalog dimension.
    /// Special case: GroupId=1000 (Wendeplatten) are positioned via ToolMountInsert
    /// + the same axial offset so they ride along with the rest of the tool.
    /// Position-rules verified against ASM 626.111;3, 615.301;1, P8407498;1:
    ///
    /// 1) Holder = highest PosIndex → fixed at its local origin.
    /// 2) Tool   = the component whose GroupId == Assembly.GroupId
    ///    (i.e. the "main" component the tool catalog is named after).
    ///    Its local MaxX is positioned at HolderBboxMinX + OAL,
    ///    where OAL = ToolAssembly.{Val4 or Val5} (group-specific via mapping).
    /// 3) Wendeplatten (Group 1000) → ToolMountInsert relative to their HOST
    ///    (the component referenced by Manufact_ID in the table). The host's
    ///    own transform is composed onto the insert. PositionZ from the table
    ///    is the axial coordinate (along the tool axis), PositionX/Y are the
    ///    cross-section offsets.
    /// 4) Adapter components (between tool and holder) → linear stack in the
    ///    gap between them.
    /// Cumulative stacking from holder mesh-nullpunkt.
    ///
    /// Verified against ASM 880-D1700L20-03: holder nominal length (ToolComps.Val3 = 80),
    /// tool tip ends up at global X = 80 + 69 (tool bbox MaxX) = 149 = OAL.
    ///
    /// Algorithm:
    ///   - Holder (max PosIndex) → fix at lokal mesh nullpunkt (global X = 0)
    ///   - Cumulative_X starts at HolderNominalLength (= ToolComps[Holder].Val3)
    ///   - Iterate components from HIGHEST PosIndex toward 1, skipping holder + Wendeplatten:
    ///       transform[component].X = Cumulative_X
    ///       Cumulative_X += ToolComps[component].Val3
    ///   - Wendeplatten (Group 1000) → ToolMountInsert relative to their host's transform.
    public IReadOnlyList<ChildPlacement> Place(IEnumerable<ChildInput> childrenSeq)
    {
        var children = childrenSeq.OrderBy(c => c.PosIndex).ToList();
        if (children.Count == 0) return Array.Empty<ChildPlacement>();

        // Holder = max PosIndex unter den nicht-koaxialen Komponenten.
        // ADCNUT/ADSEAL/Schrauben (Group 4) sitzen koaxial und sollen NICHT als
        // Stack-Wurzel dienen — sonst würde z.B. eine Zylinderschraube mit Pos=3
        // fälschlich zum Maschinen-Halter erklärt.
        var nonCoaxial = children.Where(c => !IsCoaxialChild(c)).ToList();
        var holder = nonCoaxial.Count > 0
            ? nonCoaxial[nonCoaxial.Count - 1]
            : children[children.Count - 1];

        // The tool component = the one whose GroupId matches the assembly's GroupId.
        // Its tip is positioned at OAL (from ToolAssembly), measured from holder mesh-origin.
        var asmGroupId = _ctx?.AssemblyGroupId;
        var tool = children
            .Where(c => c.GroupId == asmGroupId && c.GroupId != 1000 && !ReferenceEquals(c, holder))
            .OrderBy(c => c.PosIndex)
            .FirstOrDefault();
        float oal = ResolveOal(asmGroupId);

        // Holder is fixed at its mesh nullpunkt (lokal X=0).
        var transforms = new Dictionary<string, (float tx, float ty, float tz, float rx, float ry, float rz)>(
            StringComparer.OrdinalIgnoreCase);
        transforms[holder.CompId.Trim()] = (0, 0, 0, 0, 0, 0);

        // Tool axis is ALWAYS X — confirmed by user: every component in every assembly
        // uses X as the tool axis (along the spindle). No auto-detect, no per-component
        // bbox heuristic, no mapping override.
        const string globalAxis = "X";

        // Cumulative cursor: starts at the holder's nominal length (Val3 from ToolComps).
        float holderNomLen = NominalLength(holder);
        float cumulative = holderNomLen;

        // Process all non-holder, non-Wendeplatte components in decreasing PosIndex order
        // (Halter-side first, tool last) so we can stack outward from the machine side.
        var stackComponents = children
            .Where(c => !ReferenceEquals(c, holder) && c.GroupId != 1000)
            .OrderByDescending(c => c.PosIndex)
            .ToList();

        // Koaxiale Komponenten (Schrauben/Muttern) später platzieren — die brauchen
        // die Tool-Position als Referenz. Sie hängen nicht in der Stack-Kette.
        var coaxialDeferred = new List<ChildInput>();

        // ER-Spannsystem mit Dichtscheibe (3:62) — Dichtscheibe und Spannmutter (3:61)
        // werden um die Spannmutter-LF (Val4 = Protrusion vor Halter-Stirn) nach vorn
        // verschoben. Ohne Dichtscheibe oder ohne Spannmutter → 0 (kein Offset).
        float dichtscheibeShift = 0f;
        var dichtscheibeChild = stackComponents.FirstOrDefault(c => c.GroupId == 3 && c.SubGroup == 62);
        if (dichtscheibeChild != null)
        {
            var spannmutterChild = children.FirstOrDefault(c => c.GroupId == 3 && c.SubGroup == 61);
            if (spannmutterChild?.Vals is { Count: >= 4 } sv)
                dichtscheibeShift = sv[3] ?? 0f;
        }

        // Spannzangen-ZINS (Val5 von 3:50) — Tool-Insertion-Offset. Negativ wenn der
        // tap reference INNEN sitzt (z.B. ER-Gewindebohrzangen GB mit ZINS=-4: Tap wird
        // 4mm tiefer im Halter gegriffen). Verschiebt Spannzange UND Spannmutter (ohne
        // Dichtscheibe) um diesen Wert in X — die ganze Collet-Anordnung sitzt im Halter
        // entsprechend tiefer.
        // Bei normalen Spannzangen ist ZINS=0 → kein Offset.
        float spannzangeZins = 0f;
        var spannzangeChild = children.FirstOrDefault(c => c.GroupId == 3 && c.SubGroup == 50);
        if (spannzangeChild?.Vals is { Count: >= 5 } svz)
            spannzangeZins = svz[4] ?? 0f;

        foreach (var c in stackComponents)
        {
            var axis = globalAxis;

            if (IsCoaxialChild(c)) { coaxialDeferred.Add(c); continue; }

            // A component is treated as a concentric INSERT (sits inside the holder, does
            // NOT extend the stack chain) when either:
            //   1. Its mesh origin sits at the front face (bbox.MaxX ≈ 0, MinX < 0), OR
            //   2. It belongs to ToolGroup 3 (ER spring-collet system: collet, lock-nut,
            //      sealing washer, lock-screw — all sit concentrically inside the holder).
            bool isAnchoredInsert = IsAnchoredAlong(c.Bbox, axis);
            bool isErInsert       = c.GroupId == 3;
            bool isInsert         = isAnchoredInsert || isErInsert;

            // ER-Spannsystem: Spannzange (3:50) UND Dichtscheibe (3:62) sitzen beide
            // konzentrisch im Halter und INNEN in der Spannmutter — keine erweitert
            // den Tool-Stack. Die Halter-Nominallänge berücksichtigt schon den
            // Collet-Schaft im Bore. PG (PowerGrip) wird identisch behandelt.

            // For inserts: align the component's FRONT FACE (bbox.MaxX in local frame)
            // with holderNomLen. Equivalent to t = holderNomLen - bbox.MaxX.
            // For the TOOL: OAL-based position whenever property_mapping.json has an
            // explicit `oal_val` for the assembly's group. This makes the rule fully
            // data-driven (per-Gruppe stabil) — eintragen in der Mapping-JSON aktiviert
            // OAL-basierte Positionierung automatisch, kein Code-Change nötig.
            bool asmHasMappedOal = asmGroupId.HasValue
                && _mapping.Groups.TryGetValue($"{asmGroupId.Value}:0", out var asmGm)
                && !string.IsNullOrEmpty(asmGm.OalVal);
            bool toolUsesOal = ReferenceEquals(c, tool) && oal > 0 && asmHasMappedOal;

            float anchorPos;
            if (isInsert)
            {
                anchorPos = holderNomLen - GetAxisMax(c.Bbox, axis);
                // Dichtscheibe sitzt VOR dem Halter (back-face an holderNomLen statt
                // front-face) — verschiebt sich um Spannmutter.LF (= deren Protrusion
                // vor der Halter-Stirn) nach vorne, damit Dichtscheibe und Spannmutter
                // koplanar sitzen.
                if (c.GroupId == 3 && c.SubGroup == 62)
                    anchorPos += dichtscheibeShift;
                // Spannzange folgt dem ZINS-Offset (Tap-Insertion-Offset). Bei
                // Gewindebohrzangen mit ZINS=-4 sitzt die Collet-Stirn 4mm tiefer im
                // Halter → Mesh-Origin verschiebt sich entsprechend.
                if (c.GroupId == 3 && c.SubGroup == 50)
                    anchorPos += spannzangeZins;
            }
            else if (toolUsesOal)
                anchorPos = oal - GetAxisMax(c.Bbox, axis);
            else
                anchorPos = cumulative;

            // -CenterOnAxis nur bei Inserts anwenden (deren CAD-Origin sitzt an
            // einem Feature, nicht zwingend auf der Rotationsachse → Mesh muss
            // radial zentriert werden). Für normale Stack-Komponenten und das
            // Tool selbst wird das Mesh AS-IS belassen — der CAD hat seinen
            // Origin schon korrekt auf der Achse, leichte Bbox-Asymmetrien
            // (z.B. durch Inserts auf dem Cutter) sollen nicht kompensiert werden.
            float tx, ty, tz;
            if (isInsert)
            {
                tx = (axis == "X") ? anchorPos : -CenterOnAxis(c.Bbox, "X");
                ty = (axis == "Y") ? anchorPos : -CenterOnAxis(c.Bbox, "Y");
                tz = (axis == "Z") ? anchorPos : -CenterOnAxis(c.Bbox, "Z");
            }
            else
            {
                tx = (axis == "X") ? anchorPos : 0;
                ty = (axis == "Y") ? anchorPos : 0;
                tz = (axis == "Z") ? anchorPos : 0;
            }
            transforms[c.CompId.Trim()] = (tx, ty, tz, 0, 0, 0);

            if (!isInsert)
                cumulative += NominalLength(c);
        }

        // Pass 2 — koaxiale Komponenten (Schrauben/Muttern). Tool ist jetzt platziert.
        // Position = tool_position + tool.ZPSC. Die Schraubenbreite (BL) ist nur
        // die Schrauben-Eigendimension, sie verschiebt die Position nicht.
        // Y/Z = 0 (Mesh-Origin liegt schon auf der Rotationsachse).
        //
        // Spezialfall ADCNUT (Spannmutter) im ER-System mit Dichtscheibe:
        // Spannmutter und Dichtscheibe teilen sich die gleiche Mesh-Origin-Konvention
        // (beide am gemeinsamen Front-Face). Daher wird die Spannmutter direkt auf die
        // Dichtscheiben-X-Position gesetzt — sonst entsteht ein Versatz von
        // (tool.tx + ZPSC) − (holderNomLen − dichtscheibe.bbox.MaxX) zwischen den beiden,
        // weil sie aus zwei unterschiedlichen Anker-Formeln kommen.
        foreach (var c in coaxialDeferred)
        {
            float baseX = 0f;
            var coaxKey = $"{c.GroupId ?? -1}:{c.SubGroup ?? 0}";
            bool isAdcnut = _mapping.Groups.TryGetValue(coaxKey, out var coaxMap)
                         && string.Equals(coaxMap.GtcGenericClassId, "ADCNUT", StringComparison.OrdinalIgnoreCase);

            if (isAdcnut)
            {
                // Spannmutter sitzt mit Back-Face am Halter-Front-Face.
                // Mit Dichtscheibe: gleiche X wie die Dichtscheibe (per früherem User-Feedback
                //   sollen Spannmutter & Dichtscheibe koplanar sitzen).
                // Ohne Dichtscheibe: an der Halter-Stirn (= holderNomLen) + ZINS-Offset
                //   der Spannzange (für Gewindebohrzangen mit ZINS=-4 verschiebt sich die
                //   ganze Collet-Anordnung 4mm nach hinten in den Halter).
                if (dichtscheibeChild != null
                    && transforms.TryGetValue(dichtscheibeChild.CompId.Trim(), out var dscPos))
                {
                    baseX = dscPos.tx;
                }
                else
                {
                    baseX = holderNomLen + spannzangeZins;
                }
            }
            else if (tool != null && transforms.TryGetValue(tool.CompId.Trim(), out var toolPos))
            {
                // Andere koaxiale Komponenten (z.B. Group 4 Zylinderschrauben für
                // Multifunktionsfräser) → tool-relativ via ZPSC.
                baseX = toolPos.tx + ResolvePropertyValue(tool, "ZPSC");
            }

            float ctx2 = (globalAxis == "X") ? baseX : 0;
            float cty2 = (globalAxis == "Y") ? baseX : 0;
            float ctz2 = (globalAxis == "Z") ? baseX : 0;
            transforms[c.CompId.Trim()] = (ctx2, cty2, ctz2, 0, 0, 0);
        }

        // Now build the placement list in the original PosIndex order.
        var result = new List<ChildPlacement>();
        foreach (var c in children)
        {
            var groupKey = $"{c.GroupId ?? -1}:{c.SubGroup ?? 0}";
            _mapping.Groups.TryGetValue(groupKey, out var gm);
            var axis = gm?.Axis ?? "X";
            float length = GetAxisSize(c.Bbox, axis);

            // ---- Wendeplatten (Group 1000) via ToolMountInsert ---------------
            if (c.GroupId == 1000)
            {
                var mi = TryFindMountInsert(c);
                if (mi != null)
                {
                    var hostId = mi.Manufact_ID.Trim();
                    transforms.TryGetValue(hostId, out var host);
                    float mx = (float)(mi.PositionZ ?? 0);
                    float my = (float)(mi.PositionX ?? 0);
                    float mz = (float)(mi.PositionY ?? 0);
                    // RotAngleZ = step angle BETWEEN copies around the tool axis (X).
                    //              Often 360/Amount.
                    // RotAngleXY = "Winkel Plane" — the per-blade tilt of the cutting edge
                    //              away from the tool axis. Applied around Y.
                    // TiltAngle  = additional tilt around X (rare).
                    // StartAngleZ = offset for the first blade.
                    float stepAngle  = (float)NormalizeAngle(mi.RotAngleZ);
                    float rotXY      = (float)NormalizeAngle(mi.RotAngleXY);
                    float startAngle = (float)NormalizeAngle(mi.StartAngleZ);
                    float tilt       = (float)(mi.TiltAngle ?? 0);
                    int   amount     = (mi.Amount ?? 1);
                    if (amount < 1) amount = 1;

                    // Form↔DB↔MDM-Mapping (siehe ToolMountInsert.cs für Details):
                    //   PositionZ → MDM.X (axial, Werkzeugachse)
                    //   PositionX → MDM.Y (cross-section)
                    //   PositionY → MDM.Z (cross-section)
                    //   RotAngleZ ("Rotationswinkel Z") → Rotation um MDM.X = Werkzeugachse,
                    //     Step-Winkel zwischen Kopien (× index)
                    //   StartAngleZ → Anfangs-Index-Winkel um MDM.X
                    //   CopyZAngle ("Kippwinkel Y") → Rotation um MDM.Y
                    //     (visuell verifiziert mit AXD4000-063A05RA: KippY=-10°)
                    //   TiltAngle ("Kippwinkel X") + RotAngleXY ("Winkel Plane")
                    //     → Rotation um MDM.Z
                    float kippY = (float)(mi.CopyZAngle ?? 0);  // SQL-Schema-Misnomer

                    for (int i = 0; i < amount; i++)
                    {
                        float indexAngleDeg = startAngle + i * stepAngle;
                        double rad = indexAngleDeg * Math.PI / 180.0;
                        double cosA = Math.Cos(rad);
                        double sinA = Math.Sin(rad);

                        // Rotate the (my, mz) cross-section vector around X.
                        double rotY = my * cosA - mz * sinA;
                        double rotZ = my * sinA + mz * cosA;

                        float ftx = host.tx + mx;
                        float fty = host.ty + (float)rotY;
                        float ftz = host.tz + (float)rotZ;

                        string copyId = (amount > 1) ? $"{c.CompId.Trim()}#{i + 1}" : c.CompId;
                        result.Add(new ChildPlacement(
                            c.PosIndex, copyId, ftx, fty, ftz,
                            indexAngleDeg,          // RotX (um Werkzeugachse, per Kopie)
                            kippY,                  // RotY = Kippwinkel(Y)
                            tilt + rotXY,           // RotZ = Kippwinkel(X) + Winkel(Plane)
                            length, axis, false, true));
                    }
                    continue;
                }
            }

            if (transforms.TryGetValue(c.CompId.Trim(), out var pre))
            {
                result.Add(new ChildPlacement(
                    c.PosIndex, c.CompId, pre.tx, pre.ty, pre.tz,
                    pre.rx, pre.ry, pre.rz, length, axis, false, false));
                continue;
            }

            // Should not normally reach here; default to local origin.
            result.Add(new ChildPlacement(
                c.PosIndex, c.CompId, 0, 0, 0, 0, 0, 0,
                length, axis, false, false));
        }
        return result;
    }

    /// Component's nominal length = ToolComps.Val3 (verified for holders + tools).
    /// Special case Group 5:10 (Ausdrehkopf EWD mit HSK-Schaft): Val3 endet an der
    /// Vorderseite des Grundkörpers, Val6 ist der zusätzliche Bund/Schulter, an der
    /// die nächste Komponente (Werkzeughalter) anliegt → Nennlänge = Val3 + Val6.
    private static float NominalLength(ChildInput c)
    {
        if (c.Vals == null || c.Vals.Count < 3) return 0f;
        float val3 = c.Vals[2] ?? 0f;
        if (c.GroupId == 5 && c.SubGroup == 10)
        {
            float val6 = (c.Vals.Count >= 6 ? c.Vals[5] : null) ?? 0f;
            return val3 + val6;
        }
        return val3;
    }

    private static string LongestAxis(BoundingBox bb)
    {
        if (bb.SizeX >= bb.SizeY && bb.SizeX >= bb.SizeZ) return "X";
        if (bb.SizeY >= bb.SizeZ) return "Y";
        return "Z";
    }

    /// Detects "anchored insert" components: bbox.Max along axis ≈ 0 and MinX < 0.
    /// Origin sits at the front face — these are collets, lock-nuts, inserts, etc.
    /// They sit concentrically inside the holder/tool, not in series.
    private static bool IsAnchoredAlong(BoundingBox bb, string axis)
    {
        const float Eps = 0.5f;
        return axis switch
        {
            "Y" => Math.Abs(bb.MaxY) < Eps && bb.MinY < -Eps,
            "Z" => Math.Abs(bb.MaxZ) < Eps && bb.MinZ < -Eps,
            _   => Math.Abs(bb.MaxX) < Eps && bb.MinX < -Eps,
        };
    }

    private float ResolveOal(int? asmGroupId)
    {
        if (_ctx == null || asmGroupId == null) return 0f;
        // Try mapping override first.
        var key = $"{asmGroupId}:0";
        string slot = "Val4";
        if (_mapping.Groups.TryGetValue(key, out var gm) && !string.IsNullOrEmpty(gm.OalVal))
            slot = gm.OalVal!;
        // OAL-Slots werden jetzt durchgängig per property_mapping.json `oal_val`
        // konfiguriert (29:0→Val7, 100:0/101:0→Val5, …). Kein Code-Special-Case mehr.

        if (!slot.StartsWith("Val", StringComparison.OrdinalIgnoreCase)) return 0f;
        if (!int.TryParse(slot.AsSpan(3), out var idx)) return 0f;
        if (idx < 1 || idx > 25) return 0f;
        var v = _ctx.AssemblyVals[idx - 1];
        return v ?? 0f;
    }

    /// Koaxiale Komponente: ADCNUT-Klasse oder MDM-Group 4 (Schrauben).
    /// Diese sitzen NICHT in der Stack-Kette, sondern werden vom Tool über ZPSC
    /// (oder analog) positioniert. Werden auch von der Holder-Auswahl ausgeschlossen.
    ///
    /// ADSEAL (Dichtscheibe) wurde bewusst HERAUSGENOMMEN: die Dichtscheibe sitzt
    /// im ER-System INNEN in der Spannmutter, an der gleichen Position wie die
    /// Spannzange (= an der Halter-Vorderseite). Wird sie als koaxial behandelt,
    /// landet sie bei `tool+ZPSC` und ragt visuell vor die Spannmutter raus.
    /// Stattdessen läuft sie nun durch den Stack-Loop und wird wie die Spannzange
    /// als anchored insert an `holderNomLen - bbox.MaxX` platziert.
    private bool IsCoaxialChild(ChildInput c)
    {
        if (c.GroupId == 4) return true;   // Zylinderschrauben
        var key = $"{c.GroupId ?? -1}:{c.SubGroup ?? 0}";
        if (!_mapping.Groups.TryGetValue(key, out var gm))
            _mapping.Groups.TryGetValue($"{c.GroupId}:*", out gm);
        if (gm is null) return false;
        var cls = gm.GtcGenericClassId;
        return string.Equals(cls, "ADCNUT", StringComparison.OrdinalIgnoreCase);
    }

    /// Holt einen ISO-13399-Property-Wert via Mapping (z.B. "ZPSC") aus den
    /// Vals des Child. Liefert 0, wenn Property nicht gemappt oder Wert null.
    private float ResolvePropertyValue(ChildInput c, string propCode)
    {
        var key = $"{c.GroupId ?? -1}:{c.SubGroup ?? 0}";
        if (!_mapping.Groups.TryGetValue(key, out var gm))
            _mapping.Groups.TryGetValue($"{c.GroupId}:*", out gm);
        if (gm?.ValueToProperty is null) return 0f;
        foreach (var (valKey, code) in gm.ValueToProperty)
        {
            if (!string.Equals(code, propCode, StringComparison.OrdinalIgnoreCase)) continue;
            if (!valKey.StartsWith("Val", StringComparison.OrdinalIgnoreCase)) continue;
            if (!int.TryParse(valKey.AsSpan(3), out var idx)) continue;
            if (idx < 1 || idx > c.Vals.Count) return 0f;
            return c.Vals[idx - 1] ?? 0f;
        }
        return 0f;
    }

    private static float GetAxisMin(BoundingBox bb, string axis) => axis switch
    {
        "Y" => bb.MinY,
        "Z" => bb.MinZ,
        _   => bb.MinX,
    };

    private ToolMountInsert? TryFindMountInsert(ChildInput child)
    {
        if (_mountInserts.Count == 0) return null;

        // Strings to match against (Wendeplatte's identifying texts)
        var candidates = new List<string?>
        {
            child.Description,
            child.KeyWord,
            child.CompId,
        };

        foreach (var mi in _mountInserts)
        {
            if (string.IsNullOrWhiteSpace(mi.MatchInsert)) continue;
            var pattern = WildcardToRegex(mi.MatchInsert.Trim());
            foreach (var cand in candidates)
            {
                if (string.IsNullOrWhiteSpace(cand)) continue;
                if (pattern.IsMatch(cand)) return mi;
            }
        }
        return null;
    }

    private static Regex WildcardToRegex(string pattern)
    {
        // "TC**1102**" → "TC.*1102.*"
        // Convert glob "**" / "*" / "?" tokens to regex.
        var escaped = Regex.Escape(pattern)
            .Replace("\\*\\*", ".*")
            .Replace("\\*",   ".*")
            .Replace("\\?",   ".");
        return new Regex("^" + escaped + "$", RegexOptions.IgnoreCase);
    }

    private static double NormalizeAngle(double? angleDeg)
    {
        if (!angleDeg.HasValue) return 0;
        var a = angleDeg.Value % 360.0;
        return a;
    }

    private static bool TryReadVal(IReadOnlyList<float?> vals, string slot, out float value)
    {
        value = 0;
        if (slot.Length < 4 || !slot.StartsWith("Val", StringComparison.OrdinalIgnoreCase)) return false;
        if (!int.TryParse(slot.AsSpan(3), out var idx)) return false;
        if (idx < 1 || idx > 25) return false;
        var v = vals[idx - 1];
        if (!v.HasValue) return false;
        value = v.Value;
        return true;
    }

    private static float GetAxisSize(BoundingBox bb, string axis) => axis switch
    {
        "Y" => bb.SizeY,
        "Z" => bb.SizeZ,
        _   => bb.SizeX,
    };

    private static float GetAxisMax(BoundingBox bb, string axis) => axis switch
    {
        "Y" => bb.MaxY,
        "Z" => bb.MaxZ,
        _   => bb.MaxX,
    };

    private static float CenterOnAxis(BoundingBox bb, string axis) => axis switch
    {
        "Y" => (bb.MinY + bb.MaxY) / 2f,
        "Z" => (bb.MinZ + bb.MaxZ) / 2f,
        _   => (bb.MinX + bb.MaxX) / 2f,
    };
}
