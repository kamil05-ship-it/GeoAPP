using System;
using System.Collections.Generic;
using System.Globalization;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Drawing;

/// <summary>
/// Śledzenie zmian GML różnicowych (cykl życia GUGiK: startObiekt / startWersjaObiekt /
/// koniecObiekt / koniecWersjaObiekt oraz aliasy 2015 poczatekWersjiObiektu…).
/// </summary>
public static class GmlChangeTracking
{
    public const string AttrOperation = "gmlZmiana";
    public const string AttrLokalnyId = "lokalnyId";
    public const string AttrStartObiekt = "startObiekt";
    public const string AttrStartWersja = "startWersjaObiekt";
    public const string AttrKoniecObiekt = "koniecObiekt";
    public const string AttrKoniecWersja = "koniecWersjaObiekt";
    public const string AttrPoczatekWersji = "poczatekWersjiObiektu";
    public const string AttrKoniecWersji = "koniecWersjiObiektu";
    public const string AttrLocalDirty = "gmlLocalDirty";

    public static bool IsRegulatoryEntity(DrawingEntity entity, DrawingDocument? doc = null)
    {
        if (entity.Attributes.TryGetValue("freeGeometry", out string? free) &&
            free.Equals("true", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!string.IsNullOrWhiteSpace(entity.ObjectCode))
            return true;
        if (entity.Attributes.ContainsKey("gmlElement") || entity.Attributes.ContainsKey(AttrLokalnyId))
            return true;
        if (doc is null) return false;
        DrawingLayer? layer = doc.FindLayer(entity.LayerId);
        return layer?.GmlDatabase is GmlDatabaseKind.Bdot or GmlDatabaseKind.Gesut
            or GmlDatabaseKind.Egib or GmlDatabaseKind.Dzialki;
    }

    public static string? LokalnyId(DrawingEntity entity)
    {
        if (entity.Attributes.TryGetValue(AttrLokalnyId, out string? id) && !string.IsNullOrWhiteSpace(id))
            return id.Trim();
        return null;
    }

    public static GmlChangeOperation GetOperation(DrawingEntity entity)
    {
        if (entity.Attributes.TryGetValue(AttrOperation, out string? raw) &&
            !string.IsNullOrWhiteSpace(raw))
        {
            return ParseOperation(raw);
        }

        if (HasEndLifecycle(entity.Attributes))
            return GmlChangeOperation.Delete;

        return GmlChangeOperation.Unchanged;
    }

    public static GmlChangeOperation ParseOperation(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return GmlChangeOperation.Unchanged;
        string s = raw.Trim();
        if (s.Equals("I", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("Insert", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("Nowy", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("Dodanie", StringComparison.OrdinalIgnoreCase))
            return GmlChangeOperation.Insert;
        if (s.Equals("U", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("Update", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("Zmiana", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("Modyfikacja", StringComparison.OrdinalIgnoreCase))
            return GmlChangeOperation.Update;
        if (s.Equals("D", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("Delete", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("Usuniecie", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("Usunięcie", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("Archiwum", StringComparison.OrdinalIgnoreCase))
            return GmlChangeOperation.Delete;
        if (Enum.TryParse(s, true, out GmlChangeOperation op))
            return op;
        return GmlChangeOperation.Unchanged;
    }

    public static string ToCode(GmlChangeOperation op) => op switch
    {
        GmlChangeOperation.Insert => "I",
        GmlChangeOperation.Update => "U",
        GmlChangeOperation.Delete => "D",
        _ => ""
    };

    public static string PolishLabel(GmlChangeOperation op) => op switch
    {
        GmlChangeOperation.Insert => "nowy",
        GmlChangeOperation.Update => "zmieniony",
        GmlChangeOperation.Delete => "usunięty",
        _ => "bez zmian"
    };

    public static bool HasEndLifecycle(IReadOnlyDictionary<string, string> attrs) =>
        HasAttr(attrs, AttrKoniecObiekt) || HasAttr(attrs, AttrKoniecWersja) ||
        HasAttr(attrs, AttrKoniecWersji);

    public static DateTime? TryParseLifecycle(IReadOnlyDictionary<string, string> attrs, params string[] keys)
    {
        foreach (string key in keys)
        {
            if (!attrs.TryGetValue(key, out string? raw) || string.IsNullOrWhiteSpace(raw))
                continue;
            if (DateTime.TryParse(raw, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime dt))
                return dt;
            if (DateTime.TryParse(raw, new CultureInfo("pl-PL"),
                    DateTimeStyles.AssumeLocal, out dt))
                return dt.ToUniversalTime();
        }

        return null;
    }

    public static string FormatUtc(DateTime utc) =>
        utc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    public static void MarkUnchanged(DrawingEntity entity)
    {
        entity.Attributes.Remove(AttrOperation);
        entity.Attributes.Remove(AttrLocalDirty);
        entity.Attributes.Remove(AttrKoniecObiekt);
        entity.Attributes.Remove(AttrKoniecWersja);
        entity.Attributes.Remove(AttrKoniecWersji);
        EnsureStartLifecycle(entity, touchVersion: false);
    }

    public static void MarkInsert(DrawingEntity entity, DateTime? whenUtc = null)
    {
        DateTime t = whenUtc ?? DateTime.UtcNow;
        string stamp = FormatUtc(t);
        EnsureLokalnyId(entity);
        entity.Attributes[AttrOperation] = ToCode(GmlChangeOperation.Insert);
        entity.Attributes[AttrLocalDirty] = "true";
        entity.Attributes[AttrStartObiekt] = stamp;
        entity.Attributes[AttrStartWersja] = stamp;
        entity.Attributes[AttrPoczatekWersji] = stamp;
        entity.Attributes.Remove(AttrKoniecObiekt);
        entity.Attributes.Remove(AttrKoniecWersja);
        entity.Attributes.Remove(AttrKoniecWersji);
    }

    public static void MarkUpdate(DrawingEntity entity, DateTime? whenUtc = null)
    {
        if (GetOperation(entity) == GmlChangeOperation.Insert)
        {
            // Nowy lokalnie — pozostaje Insert nawet po edycji geometrii.
            entity.Attributes[AttrLocalDirty] = "true";
            DateTime tIns = whenUtc ?? DateTime.UtcNow;
            string stampIns = FormatUtc(tIns);
            entity.Attributes[AttrStartWersja] = stampIns;
            entity.Attributes[AttrPoczatekWersji] = stampIns;
            return;
        }

        if (GetOperation(entity) == GmlChangeOperation.Delete)
            return;

        DateTime t = whenUtc ?? DateTime.UtcNow;
        string stamp = FormatUtc(t);
        EnsureLokalnyId(entity);
        EnsureStartLifecycle(entity, touchVersion: false);
        entity.Attributes[AttrOperation] = ToCode(GmlChangeOperation.Update);
        entity.Attributes[AttrLocalDirty] = "true";
        entity.Attributes[AttrStartWersja] = stamp;
        entity.Attributes[AttrPoczatekWersji] = stamp;
        entity.Attributes.Remove(AttrKoniecObiekt);
        entity.Attributes.Remove(AttrKoniecWersja);
        entity.Attributes.Remove(AttrKoniecWersji);
    }

    public static void MarkDelete(DrawingEntity entity, DateTime? whenUtc = null)
    {
        DateTime t = whenUtc ?? DateTime.UtcNow;
        string stamp = FormatUtc(t);
        EnsureLokalnyId(entity);
        EnsureStartLifecycle(entity, touchVersion: false);
        entity.Attributes[AttrOperation] = ToCode(GmlChangeOperation.Delete);
        entity.Attributes[AttrLocalDirty] = "true";
        entity.Attributes[AttrKoniecObiekt] = stamp;
        entity.Attributes[AttrKoniecWersja] = stamp;
        entity.Attributes[AttrKoniecWersji] = stamp;
        entity.Attributes[AttrStartWersja] = stamp;
        entity.Attributes[AttrPoczatekWersji] = stamp;
    }

    public static void InferOperationFromLifecycle(DrawingEntity entity)
    {
        if (HasEndLifecycle(entity.Attributes))
        {
            entity.Attributes[AttrOperation] = ToCode(GmlChangeOperation.Delete);
            return;
        }

        DateTime? startObj = TryParseLifecycle(entity.Attributes, AttrStartObiekt);
        DateTime? startVer = TryParseLifecycle(entity.Attributes, AttrStartWersja, AttrPoczatekWersji);
        if (startObj is not null && startVer is not null &&
            Math.Abs((startVer.Value - startObj.Value).TotalSeconds) > 1)
        {
            entity.Attributes[AttrOperation] = ToCode(GmlChangeOperation.Update);
            return;
        }

        if (entity.Attributes.ContainsKey(AttrOperation))
            return;

        // Plik różnicowy często zawiera tylko obiekty zmienione — bez jawnego kodu traktuj jako Insert,
        // gdy brak końca cyklu (import różnicowy i tak sklasyfikuje po lokalnyId).
    }

    public static void ApplyLifecycleToFeatureAttributes(DrawingEntity entity)
    {
        GmlChangeOperation op = GetOperation(entity);
        DateTime now = DateTime.UtcNow;
        switch (op)
        {
            case GmlChangeOperation.Insert:
                MarkInsert(entity, now);
                break;
            case GmlChangeOperation.Update:
                MarkUpdate(entity, now);
                break;
            case GmlChangeOperation.Delete:
                MarkDelete(entity, now);
                break;
            default:
                EnsureStartLifecycle(entity, touchVersion: false);
                break;
        }
    }

    public static bool IsChanged(DrawingEntity entity)
    {
        GmlChangeOperation op = GetOperation(entity);
        return op is GmlChangeOperation.Insert or GmlChangeOperation.Update or GmlChangeOperation.Delete;
    }

    private static void EnsureLokalnyId(DrawingEntity entity)
    {
        if (!entity.Attributes.TryGetValue(AttrLokalnyId, out string? id) || string.IsNullOrWhiteSpace(id))
            entity.Attributes[AttrLokalnyId] = Guid.NewGuid().ToString();
    }

    private static void EnsureStartLifecycle(DrawingEntity entity, bool touchVersion)
    {
        string stamp = FormatUtc(DateTime.UtcNow);
        if (!HasAttr(entity.Attributes, AttrStartObiekt))
            entity.Attributes[AttrStartObiekt] = stamp;
        if (touchVersion || !HasAttr(entity.Attributes, AttrStartWersja))
            entity.Attributes[AttrStartWersja] = HasAttr(entity.Attributes, AttrStartWersja)
                ? entity.Attributes[AttrStartWersja]
                : entity.Attributes[AttrStartObiekt];
        if (!HasAttr(entity.Attributes, AttrPoczatekWersji))
            entity.Attributes[AttrPoczatekWersji] = entity.Attributes[AttrStartWersja];
    }

    private static bool HasAttr(IReadOnlyDictionary<string, string> attrs, string key) =>
        attrs.TryGetValue(key, out string? v) && !string.IsNullOrWhiteSpace(v);
}
