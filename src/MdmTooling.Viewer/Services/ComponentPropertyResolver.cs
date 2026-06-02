using MdmTooling.Data.Entities;
using MdmTooling.Gtc.Mapping;

namespace MdmTooling.Viewer.Services;

/// Pure-Function-Resolver: liest fuer einen <see cref="ToolComp"/> + dessen
/// <see cref="GroupMapping"/> einen Property-Wert (z.B. "DC", "APMX") aus
/// dem richtigen Val-Slot. Wird von der Filter-Sektion in der Komponenten-
/// Bibliothek genutzt, damit Filter-Eingaben mit dem real gespeicherten
/// numerischen Wert verglichen werden koennen.
///
/// Dieselbe Konvention wie der GTC-Catalog-Builder:
///   - <see cref="GroupMapping.ValueToProperty"/>:  "Val3" → "LU" (oder "L;LCF" multi)
///   - <see cref="GroupMapping.ConditionalValueToProperty"/>:
///        "Val7" → { positive: "RE", negative: "CHW" } (Vorzeichen-abhaengig)
///   - Multi-Codes (";"-separiert) heissen: derselbe Val-Slot wird unter
///     mehreren ISO-Codes gefuehrt — der Lookup matcht auf JEDEN davon.
///
/// Connection-Interfaces (machine/workpiece) werden bewusst NICHT
/// durchsucht — die UI-Filter agieren auf den Werkzeug-Eigenwerten, nicht
/// auf den dynamischen Schnittstellen-Properties. Das deckt sich mit dem
/// Bild des Users (Filter fuer DC/APMX/LU/LF/ZEFP — alles Tool-Eigenwerte).
public static class ComponentPropertyResolver
{
    /// Loest <paramref name="isoCode"/> (z.B. "DC") gegen das Mapping auf
    /// und liest den passenden Val-Slot aus <paramref name="comp"/>. Liefert
    /// <c>null</c> wenn kein Mapping vorliegt, der Slot leer ist, oder die
    /// Conditional-Regel nicht greift.
    public static float? GetPropertyValue(ToolComp comp, GroupMapping? gm, string isoCode)
    {
        if (gm is null || string.IsNullOrEmpty(isoCode)) return null;

        // 1. Standard-Mapping  Val<n> → "<code>" oder "<code1>;<code2>"
        foreach (var kv in gm.ValueToProperty)
        {
            if (!HasCode(kv.Value, isoCode)) continue;
            var idx = ParseValIndex(kv.Key);
            if (idx <= 0) continue;
            var raw = comp.GetVal(idx);
            if (raw is null) continue;
            return raw;
        }

        // 2. Conditional-Mapping: positive/negative-Branch matcht den Code.
        //    Wert wird im positive-Fall direkt, im negative-Fall absolut
        //    zurueckgegeben (analog GTC-Catalog-Builder).
        if (gm.ConditionalValueToProperty is { } cond)
        {
            foreach (var kv in cond)
            {
                var idx = ParseValIndex(kv.Key);
                if (idx <= 0) continue;
                var raw = comp.GetVal(idx);
                if (raw is null || raw == 0f) continue;

                var v = raw.Value;
                if (v > 0f && string.Equals(kv.Value.Positive, isoCode, StringComparison.OrdinalIgnoreCase))
                    return v;
                if (v < 0f && string.Equals(kv.Value.Negative, isoCode, StringComparison.OrdinalIgnoreCase))
                    return Math.Abs(v);
            }
        }

        // 3. Scoped-Mapping (z.B. KAPR mit name_scope) — der nackte Code
        //    matcht hier ebenfalls, der name_scope ist nur fuer den
        //    GTC-Export relevant.
        if (gm.ScopedProperties is { } scoped)
        {
            foreach (var kv in scoped)
            {
                if (!string.Equals(kv.Value.Code, isoCode, StringComparison.OrdinalIgnoreCase)) continue;
                var idx = ParseValIndex(kv.Key);
                if (idx <= 0) continue;
                var raw = comp.GetVal(idx);
                if (raw is null) continue;
                return raw;
            }
        }

        // 4. Static-Property — wird selten als Filter relevant sein, aber
        //    fuer Vollstaendigkeit: numerische Statics (z.B. PANG=45) als
        //    Wert zurueckgeben. Strings ignorieren.
        if (gm.StaticProperties is { } statics
            && statics.TryGetValue(isoCode, out var staticVal))
        {
            return staticVal switch
            {
                float f  => f,
                double d => (float)d,
                int i    => i,
                long l   => l,
                System.Text.Json.JsonElement je when je.ValueKind == System.Text.Json.JsonValueKind.Number
                          && je.TryGetDouble(out var jd) => (float)jd,
                _ => null,
            };
        }

        return null;
    }

    /// Liefert alle ISO-Codes, die laut Mapping fuer diese Group definiert
    /// sind (Standard + Conditional + Scoped). Wird vom FilterVm benutzt um
    /// die Filter-Eingabefelder zu generieren. Statics bleiben aussen vor —
    /// die sind per Definition konstant und damit als Filter sinnlos.
    public static IEnumerable<string> EnumerateMappedCodes(GroupMapping? gm)
    {
        if (gm is null) yield break;
        foreach (var v in gm.ValueToProperty.Values)
            foreach (var part in v.Split(';', StringSplitOptions.RemoveEmptyEntries))
                yield return part.Trim();

        if (gm.ConditionalValueToProperty is { } cond)
            foreach (var c in cond.Values)
            {
                if (!string.IsNullOrEmpty(c.Positive)) yield return c.Positive!;
                if (!string.IsNullOrEmpty(c.Negative)) yield return c.Negative!;
            }

        if (gm.ScopedProperties is { } scoped)
            foreach (var s in scoped.Values)
                if (!string.IsNullOrEmpty(s.Code)) yield return s.Code;
    }

    private static bool HasCode(string codeOrCsv, string isoCode)
    {
        if (string.IsNullOrEmpty(codeOrCsv)) return false;
        if (codeOrCsv.IndexOf(';') < 0)
            return string.Equals(codeOrCsv.Trim(), isoCode, StringComparison.OrdinalIgnoreCase);
        foreach (var part in codeOrCsv.Split(';', StringSplitOptions.RemoveEmptyEntries))
            if (string.Equals(part.Trim(), isoCode, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    /// "Val12" → 12, alles andere → 0. Toleriert "VAL3" (case) und Leading-
    /// Whitespace, weil das Mapping vom User in JSON gepflegt wird.
    private static int ParseValIndex(string key)
    {
        if (string.IsNullOrEmpty(key)) return 0;
        var s = key.Trim();
        if (s.Length < 4) return 0;
        if (!s.StartsWith("Val", StringComparison.OrdinalIgnoreCase)) return 0;
        return int.TryParse(s.AsSpan(3), out var n) ? n : 0;
    }
}
