using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using GeoAPP.Models;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;
using OSGeo.OGR;

namespace GeoAPP.Services.Analysis;

/// <summary>
/// Luki QGIS P0 (Faza 2): merge, fix/validity, join by field, count points, reproject —
/// własne implementacje C#/OGR, nie port Processing.
/// </summary>
public static class Phase2VectorToolsService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly Regex EpsgRx = new(@"EPSG\s*:\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public readonly record struct ToolboxResult(
        IReadOnlyList<DrawingEntity> Entities,
        IReadOnlyList<AnalysisResultRow> Rows,
        string Summary);

    public static ToolboxResult MergeLayers(
        DrawingDocument document,
        IReadOnlyList<string> layerIds,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        if (layerIds is null || layerIds.Count == 0)
            throw new ArgumentException("Podaj co najmniej jedną warstwę do scalenia.");

        AnalysisGeometry.EnsureGdal();
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int sources = 0;

        foreach (string layerId in layerIds.Distinct(StringComparer.Ordinal))
        {
            string sourceName = document.FindLayer(layerId)?.Name ?? layerId;
            int before = entities.Count;

            foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == layerId))
            {
                DrawingEntity copy = e.Clone();
                copy.Id = Guid.NewGuid().ToString("N");
                copy.LayerId = resultLayerId;
                copy.Attributes["merge_source"] = sourceName;
                entities.Add(copy);
            }

            foreach (DrawingParcel p in document.Parcels.Where(p => p.LayerId == layerId && p.Vertices.Count >= 3))
            {
                entities.Add(new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Polygon,
                    Vertices = p.Vertices.Select(v => v.Clone()).ToList(),
                    Text = p.Number,
                    ObjectCode = "ANALIZA_MERGE",
                    Attributes =
                    {
                        ["merge_source"] = sourceName,
                        ["parcel"] = p.Number ?? ""
                    }
                });
            }

            if (document.FindLayer(layerId)?.IsProjectPointsLayer == true && projectPoints is not null)
            {
                foreach (SurveyPoint sp in projectPoints)
                {
                    if (!SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex v)) continue;
                    entities.Add(new DrawingEntity
                    {
                        LayerId = resultLayerId,
                        Kind = DrawingEntityKind.Point,
                        Vertices = [v],
                        Text = sp.Number,
                        LinkedPointNumber = sp.Number,
                        ObjectCode = "ANALIZA_MERGE",
                        Attributes =
                        {
                            ["merge_source"] = sourceName,
                            ["point"] = sp.Number
                        }
                    });
                }
            }

            int added = entities.Count - before;
            if (added > 0) sources++;
            rows.Add(new AnalysisResultRow
            {
                Category = "Merge",
                Name = sourceName,
                Value = added.ToString(Inv),
                Unit = "obj",
                Details = $"warstwa → {resultLayerId}",
                NumericValue = added
            });
        }

        string summary = entities.Count == 0
            ? "Merge: brak obiektów na wybranych warstwach."
            : $"Merge: {entities.Count} obiekt(ów) z {sources} warstw.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static ToolboxResult FixGeometries(
        DrawingDocument document,
        string layerId,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        string sourceName = document.FindLayer(layerId)?.Name ?? layerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int valid = 0, fixedCount = 0, invalid = 0;

        foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(document, layerId, projectPoints))
        {
            using (geom)
            {
                bool wasValid = geom.IsValid();
                Geometry? work;
                if (wasValid)
                {
                    work = geom.Clone();
                }
                else
                {
                    try
                    {
                        // GDAL MakeValid wymaga tablicy opcji (może być pusta)
                        work = geom.MakeValid([]);
                    }
                    catch
                    {
                        // fallback: Buffer(0) często „naprawia” self-intersections
                        work = geom.Buffer(0, SpatialBufferService.DefaultQuadrantSegments);
                    }
                }

                if (work is null || work.IsEmpty())
                {
                    work?.Dispose();
                    invalid++;
                    rows.Add(new AnalysisResultRow
                    {
                        Category = "Fix",
                        Name = label,
                        Value = "invalid",
                        Unit = "",
                        Details = "nie naprawiono",
                        NumericValue = 0
                    });
                    continue;
                }

                using (work)
                {
                    if (wasValid) valid++;
                    else fixedCount++;

                    List<DrawingEntity> parts = AnalysisGeometry.ToPolygonEntities(
                        work, resultLayerId, "FixGeom", $"{sourceName}:{label}");
                    if (parts.Count == 0)
                    {
                        // linie / punkty — skopiuj jako linie z ringów lub centroid
                        using Geometry? c = work.Centroid();
                        if (c is not null && !c.IsEmpty())
                        {
                            parts.Add(new DrawingEntity
                            {
                                LayerId = resultLayerId,
                                Kind = DrawingEntityKind.Point,
                                Vertices = [new MapVertex(c.GetX(0), c.GetY(0))],
                                ObjectCode = "ANALIZA_FIX",
                                Attributes =
                                {
                                    ["analysis"] = "FixGeom",
                                    ["source"] = $"{sourceName}:{label}",
                                    ["was_valid"] = wasValid ? "1" : "0"
                                }
                            });
                        }
                    }

                    foreach (DrawingEntity p in parts)
                    {
                        p.Attributes["was_valid"] = wasValid ? "1" : "0";
                        entities.Add(p);
                    }

                    rows.Add(new AnalysisResultRow
                    {
                        Category = "Fix",
                        Name = label,
                        Value = wasValid ? "OK" : "fixed",
                        Unit = "",
                        Details = $"części={parts.Count}",
                        NumericValue = parts.Count
                    });
                }
            }
        }

        string summary =
            $"Fix geometries [{sourceName}]: OK={valid}, naprawione={fixedCount}, odrzucone={invalid}, wynik={entities.Count}.";
        return new ToolboxResult(entities, rows, summary);
    }

    public static JoinByLocationService.JoinResult JoinByField(
        DrawingDocument document,
        string targetLayerId,
        string joinLayerId,
        string fieldName,
        string attributePrefix = "j_")
    {
        if (string.IsNullOrWhiteSpace(fieldName))
            throw new ArgumentException("Podaj nazwę pola do join (np. nr, kod, id).");

        string targetName = document.FindLayer(targetLayerId)?.Name ?? targetLayerId;
        string joinName = document.FindLayer(joinLayerId)?.Name ?? joinLayerId;
        string key = fieldName.Trim();

        var joinIndex = new Dictionary<string, (DrawingEntity Entity, Dictionary<string, string> Attrs)>(
            StringComparer.OrdinalIgnoreCase);

        foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == joinLayerId))
        {
            string? kv = LookupField(e, key);
            if (string.IsNullOrWhiteSpace(kv)) continue;
            joinIndex[kv] = (e, new Dictionary<string, string>(e.Attributes, StringComparer.OrdinalIgnoreCase));
        }

        if (joinIndex.Count == 0)
            throw new InvalidOperationException(
                $"Warstwa join [{joinName}] nie ma wartości pola [{key}].");

        var rows = new List<AnalysisResultRow>();
        int joined = 0;

        foreach (DrawingEntity target in document.Entities.Where(e => e.LayerId == targetLayerId))
        {
            string? tv = LookupField(target, key);
            if (string.IsNullOrWhiteSpace(tv) || !joinIndex.TryGetValue(tv, out var hit))
                continue;

            int copied = 0;
            foreach (var kv in hit.Attrs)
            {
                if (kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
                target.Attributes[attributePrefix + kv.Key] = kv.Value;
                copied++;
            }

            target.Attributes[attributePrefix + "match"] = tv;
            joined++;
            rows.Add(new AnalysisResultRow
            {
                Category = "JoinField",
                Name = target.Text ?? target.Kind.ToString(),
                Value = tv,
                Unit = "",
                Details = $"skopiowano {copied} atr. z [{joinName}] (pole {key})",
                EntityId = target.Id,
                NumericValue = copied
            });
        }

        string summary =
            $"Join by field [{key}]: {joined} dopasowań ({targetName} <- {joinName}).";
        return new JoinByLocationService.JoinResult(rows, joined, summary);
    }

    public static IReadOnlyList<AnalysisResultRow> CountPointsInPolygon(
        DrawingDocument document,
        string polygonLayerId,
        string pointLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        AnalysisGeometry.EnsureGdal();
        string polyName = document.FindLayer(polygonLayerId)?.Name ?? polygonLayerId;
        string ptName = document.FindLayer(pointLayerId)?.Name ?? pointLayerId;

        var points = new List<(string Label, double X, double Y)>();
        DrawingLayer? ptLayer = document.FindLayer(pointLayerId);
        if (ptLayer?.IsProjectPointsLayer == true && projectPoints is not null)
        {
            foreach (SurveyPoint sp in projectPoints)
            {
                if (!SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex v)) continue;
                points.Add((sp.Number, v.X, v.Y));
            }
        }
        else
        {
            foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == pointLayerId))
            {
                if (e.Kind != DrawingEntityKind.Point || e.Vertices.Count < 1) continue;
                points.Add((e.Text ?? e.Id, e.Vertices[0].X, e.Vertices[0].Y));
            }
        }

        var rows = new List<AnalysisResultRow>();
        int total = 0;

        foreach ((string label, Geometry geom) in AnalysisGeometry.EnumerateLayerFeatures(document, polygonLayerId, projectPoints))
        {
            using (geom)
            {
                wkbGeometryType flat = (wkbGeometryType)((int)geom.GetGeometryType() & 0xFF);
                if (flat is not (wkbGeometryType.wkbPolygon or wkbGeometryType.wkbMultiPolygon))
                    continue;

                int count = 0;
                foreach (var (pl, x, y) in points)
                {
                    using var pt = new Geometry(wkbGeometryType.wkbPoint);
                    pt.AddPoint_2D(x, y);
                    if (geom.Contains(pt) || geom.Intersect(pt))
                        count++;
                }

                total += count;
                // zapisz atrybut na encjach poligonu o tej samej etykiecie gdy możliwe
                foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == polygonLayerId))
                {
                    if ((e.Text ?? e.ObjectCode ?? e.Kind.ToString()) == label)
                        e.Attributes["point_count"] = count.ToString(Inv);
                }

                rows.Add(new AnalysisResultRow
                {
                    Category = "CountPoints",
                    Name = label,
                    Value = count.ToString(Inv),
                    Unit = "pkt",
                    Details = $"poligony [{polyName}] x punkty [{ptName}]",
                    NumericValue = count
                });
            }
        }

        if (rows.Count == 0)
        {
            rows.Add(new AnalysisResultRow
            {
                Category = "CountPoints",
                Name = polyName,
                Value = "0",
                Unit = "pkt",
                Details = "brak poligonów",
                NumericValue = 0
            });
        }
        else
        {
            rows.Insert(0, new AnalysisResultRow
            {
                Category = "CountPoints",
                Name = "SUMA",
                Value = total.ToString(Inv),
                Unit = "pkt",
                Details = $"{rows.Count} stref · {points.Count} punktów źródłowych",
                NumericValue = total
            });
        }

        return rows;
    }

    public static ToolboxResult ReprojectLayer(
        DrawingDocument document,
        string layerId,
        int sourceEpsg,
        int targetEpsg,
        string resultLayerId,
        IReadOnlyList<SurveyPoint>? projectPoints = null)
    {
        if (sourceEpsg <= 0 || targetEpsg <= 0)
            throw new ArgumentOutOfRangeException(nameof(targetEpsg), "EPSG musi być > 0.");

        string sourceName = document.FindLayer(layerId)?.Name ?? layerId;
        var entities = new List<DrawingEntity>();
        var rows = new List<AnalysisResultRow>();
        int n = 0;

        void AddTransformed(DrawingEntity src)
        {
            DrawingEntity copy = src.Clone();
            copy.Id = Guid.NewGuid().ToString("N");
            copy.LayerId = resultLayerId;
            for (int i = 0; i < copy.Vertices.Count; i++)
            {
                MapVertex v = copy.Vertices[i];
                // MapVertex / SurveyPoint: X=northing, Y=easting (PL) — jak CoordinateTransformService
                var (xn, ye, _) = CoordinateTransformService.Transform(v.X, v.Y, sourceEpsg, targetEpsg);
                copy.Vertices[i] = new MapVertex(xn, ye);
            }

            copy.Attributes["crs_from"] = "EPSG:" + sourceEpsg.ToString(Inv);
            copy.Attributes["crs_to"] = "EPSG:" + targetEpsg.ToString(Inv);
            copy.ObjectCode ??= "ANALIZA_REPROJECT";
            entities.Add(copy);
            n++;
        }

        DrawingLayer? layer = document.FindLayer(layerId);
        if (layer?.IsProjectPointsLayer == true && projectPoints is not null)
        {
            foreach (SurveyPoint sp in projectPoints)
            {
                if (!SpatialAnalysisEngine.TryParsePoint(sp, out MapVertex v)) continue;
                var (xn, ye, _) = CoordinateTransformService.Transform(v.X, v.Y, sourceEpsg, targetEpsg);
                entities.Add(new DrawingEntity
                {
                    LayerId = resultLayerId,
                    Kind = DrawingEntityKind.Point,
                    Vertices = [new MapVertex(xn, ye)],
                    Text = sp.Number,
                    LinkedPointNumber = sp.Number,
                    ObjectCode = "ANALIZA_REPROJECT",
                    Attributes =
                    {
                        ["crs_from"] = "EPSG:" + sourceEpsg.ToString(Inv),
                        ["crs_to"] = "EPSG:" + targetEpsg.ToString(Inv)
                    }
                });
                n++;
            }
        }
        else
        {
            foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == layerId))
                AddTransformed(e);

            foreach (DrawingParcel p in document.Parcels.Where(p => p.LayerId == layerId && p.Vertices.Count >= 3))
            {
                AddTransformed(new DrawingEntity
                {
                    Kind = DrawingEntityKind.Polygon,
                    Vertices = p.Vertices.Select(v => v.Clone()).ToList(),
                    Text = p.Number
                });
            }
        }

        rows.Add(new AnalysisResultRow
        {
            Category = "Reproject",
            Name = sourceName,
            Value = $"{sourceEpsg}→{targetEpsg}",
            Unit = "EPSG",
            Details = $"obiektów={n}",
            NumericValue = n
        });

        string summary = n == 0
            ? $"Reproject: brak geometrii na [{sourceName}]."
            : $"Reproject [{sourceName}]: EPSG:{sourceEpsg} -> EPSG:{targetEpsg}, {n} obiekt(ow).";
        return new ToolboxResult(entities, rows, summary);
    }

    public static int ParseEpsg(string? crsCode, int fallback = 2180)
    {
        if (string.IsNullOrWhiteSpace(crsCode)) return fallback;
        Match m = EpsgRx.Match(crsCode);
        if (m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, Inv, out int epsg))
            return epsg;
        if (int.TryParse(crsCode.Trim(), NumberStyles.Integer, Inv, out epsg))
            return epsg;
        return fallback;
    }

    private static string? LookupField(DrawingEntity e, string key)
    {
        if (e.Attributes.TryGetValue(key, out string? v) && !string.IsNullOrWhiteSpace(v))
            return v.Trim();
        if (key.Equals("text", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(e.Text))
            return e.Text.Trim();
        if (key.Equals("nr", StringComparison.OrdinalIgnoreCase) || key.Equals("number", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(e.Text)) return e.Text.Trim();
            if (e.Attributes.TryGetValue("nr", out string? nr) && !string.IsNullOrWhiteSpace(nr)) return nr.Trim();
        }

        if (key.Equals("objectcode", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(e.ObjectCode))
            return e.ObjectCode.Trim();
        if (key.Equals("id", StringComparison.OrdinalIgnoreCase))
            return e.Id;
        return null;
    }
}
