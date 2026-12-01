using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using GeoAPP.Models.Operaty;

namespace GeoAPP.Services.Operaty;

/// <summary>Eksport paczki ośrodkowej (folder / ZIP) spójny z archiwum operaty/.</summary>
public static class OperatPackageExporter
{
    public sealed class ExportResult
    {
        public string FolderPath { get; set; } = "";
        public string? ZipPath { get; set; }
        public int FileCount { get; set; }
        public OperatCompletenessReport Completeness { get; set; } = new();
        public List<string> WrittenFiles { get; set; } = new();
    }

    /// <summary>
    /// Generuje folder paczki z spisem, placeholderami braków i kopiami załączników.
    /// Opcjonalnie ZIP obok folderu.
    /// </summary>
    public static ExportResult Export(
        OperatDocument doc,
        string outputDirectory,
        bool createZip = true)
    {
        if (string.IsNullOrWhiteSpace(outputDirectory))
            throw new ArgumentException("Brak katalogu wyjściowego.", nameof(outputDirectory));

        Directory.CreateDirectory(outputDirectory);
        string safeTitle = SanitizeFileName(doc.Title);
        string zakresCode = doc.Zakres switch
        {
            PodgikZakres.Zakres1 => "Z1",
            PodgikZakres.Zakres2 => "Z2",
            PodgikZakres.Zakres4 => "Z4",
            _ => "XX"
        };
        string folderName = $"PODGiK_{zakresCode}_{safeTitle}_v{doc.Version}";
        string folder = Path.Combine(outputDirectory, folderName);
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);

        OperatCompletenessReport report = OperatCompletenessValidator.Validate(doc);
        var result = new ExportResult
        {
            FolderPath = folder,
            Completeness = report
        };

        // 0) Manifest + spis
        string manifest = BuildManifest(doc, report);
        Write(folder, "00_SPIS_PACZKI.txt", manifest, result);

        // 1) Pełny tekst operatu
        string plain = OperatDocumentStore.ComposePlainText(doc);
        Write(folder, "00_OPERAT_PELNY.txt", plain, result);

        // 2) Elementy wg profilu (lub sekcje gdy brak profilu)
        OperatZakresProfile? profile = OperatZakresCatalog.Find(doc.Zakres);
        if (profile is not null)
        {
            foreach (OperatRequiredItem item in profile.RequiredItems.OrderBy(i => i.Order))
            {
                string fileName = string.IsNullOrWhiteSpace(item.SuggestedFileName)
                    ? $"{item.Order:00}_{item.Code}.txt"
                    : item.SuggestedFileName;

                bool satisfied = report.Present.Any(p =>
                    p.StartsWith(item.Code + ":", StringComparison.OrdinalIgnoreCase));

                if (satisfied)
                {
                    string content = BuildItemContent(doc, item);
                    // Zachowaj rozszerzenie sugerowane; treść tekstowa dla csv/svg gdy brak pliku
                    if (fileName.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                    {
                        string? svgPath = FindAttachmentPath(doc, item.Code, ".svg");
                        if (svgPath is not null && File.Exists(svgPath))
                        {
                            string dest = Path.Combine(folder, Path.GetFileName(fileName));
                            File.Copy(svgPath, dest, overwrite: true);
                            result.WrittenFiles.Add(dest);
                            result.FileCount++;
                            continue;
                        }
                    }

                    if (fileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                    {
                        string csv = BuildCsvForItem(doc, item);
                        Write(folder, fileName, csv, result);
                        continue;
                    }

                    Write(folder, Path.ChangeExtension(fileName, ".txt") ?? fileName, content, result);
                }
                else
                {
                    string placeholder =
                        $"# PLACEHOLDER — brakujący element paczki\r\n" +
                        $"Kod: {item.Code}\r\n" +
                        $"Tytuł: {item.Title}\r\n" +
                        $"Obowiązkowy: {(item.Mandatory ? "TAK" : "nie")}\r\n" +
                        $"Operat: {doc.Title} (v{doc.Version})\r\n" +
                        $"Wygenerowano: {DateTimeOffset.Now:yyyy-MM-dd HH:mm}\r\n" +
                        $"Uzupełnij w GeoAPP (Operaty) przed statusem „Do podpisu”.\r\n";
                    string phName = "BRAK_" + (Path.ChangeExtension(fileName, ".txt") ?? fileName);
                    Write(folder, phName, placeholder, result);
                }
            }
        }
        else
        {
            foreach (OperatSection s in doc.Sections.OrderBy(x => x.Order))
            {
                string name = $"{s.Order:00}_{SanitizeFileName(s.Title)}.txt";
                var sb = new StringBuilder();
                sb.AppendLine(s.Title);
                sb.AppendLine(new string('=', Math.Min(60, s.Title.Length)));
                sb.AppendLine(s.Body ?? "");
                if (s.TableRows.Count > 0)
                {
                    sb.AppendLine();
                    foreach (string row in s.TableRows)
                        sb.AppendLine(row);
                }
                Write(folder, name, sb.ToString(), result);
            }
        }

        // 3) Kopia załączników
        string attDir = Path.Combine(folder, "zalaczniki");
        Directory.CreateDirectory(attDir);
        foreach (OperatAttachment a in doc.Attachments.OrderBy(x => x.Number))
        {
            string destName = $"Zal_{a.Number:00}_{SanitizeFileName(a.FileName)}";
            string dest = Path.Combine(attDir, destName);
            if (!string.IsNullOrWhiteSpace(a.RelativePath) && File.Exists(a.RelativePath))
            {
                File.Copy(a.RelativePath, dest, overwrite: true);
            }
            else
            {
                File.WriteAllText(dest + ".txt",
                    $"Załącznik {a.Number}: {a.FileName}\r\nOpis: {a.Caption}\r\nŚcieżka (niedostępna): {a.RelativePath}\r\n",
                    Encoding.UTF8);
                dest += ".txt";
            }
            result.WrittenFiles.Add(dest);
            result.FileCount++;
        }

        if (createZip)
        {
            string zipPath = folder + ".zip";
            if (File.Exists(zipPath))
                File.Delete(zipPath);
            ZipFile.CreateFromDirectory(folder, zipPath, CompressionLevel.Optimal, includeBaseDirectory: false);
            result.ZipPath = zipPath;
        }

        return result;
    }

    private static string BuildManifest(OperatDocument doc, OperatCompletenessReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("PACZKA PODGiK — GeoAPP");
        sb.AppendLine("======================");
        sb.AppendLine($"Operat:     {doc.Title}");
        sb.AppendLine($"Typ:        {OperatDocumentStore.TypeLabel(doc.Type)}");
        sb.AppendLine($"Zakres:     {OperatZakresCatalog.Label(doc.Zakres)}");
        sb.AppendLine($"Status:     {OperatDocumentStore.StatusLabel(doc.Status)}");
        sb.AppendLine($"Wersja:     {doc.Version}");
        sb.AppendLine($"Obiekt:     {doc.ObjectName}");
        sb.AppendLine($"Wykonawca:  {doc.ContractorName}");
        sb.AppendLine($"Zleceniodawca: {doc.ClientName}");
        sb.AppendLine($"CRS:        {doc.CrsName} / {doc.HeightSystem}");
        sb.AppendLine($"Data pomiaru: {doc.SurveyDate}");
        if (!string.IsNullOrWhiteSpace(doc.WorkNoticeNumber))
            sb.AppendLine($"Zgłoszenie: {doc.WorkNoticeNumber}");
        sb.AppendLine($"Wygenerowano: {DateTimeOffset.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine();
        sb.AppendLine("KOMPLETNOŚĆ");
        sb.AppendLine(report.Summary);
        if (report.Present.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Obecne:");
            foreach (string p in report.Present)
                sb.AppendLine("  [OK] " + p);
        }
        if (report.MissingMandatory.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Braki obowiązkowe:");
            foreach (string m in report.MissingMandatory)
                sb.AppendLine("  [!!] " + m);
        }
        if (report.MissingOptional.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Braki opcjonalne:");
            foreach (string m in report.MissingOptional)
                sb.AppendLine("  [--] " + m);
        }
        sb.AppendLine();
        sb.AppendLine("Pliki BRAK_* oznaczają placeholdery do uzupełnienia.");
        return sb.ToString();
    }

    private static string BuildItemContent(OperatDocument doc, OperatRequiredItem item)
    {
        var sb = new StringBuilder();
        sb.AppendLine(item.Title);
        sb.AppendLine(new string('=', Math.Min(60, item.Title.Length)));
        sb.AppendLine($"[code:{item.Code.ToLowerInvariant()}]");
        sb.AppendLine();

        foreach (OperatSection s in doc.Sections.OrderBy(x => x.Order))
        {
            if (!SectionLikelyMatches(s, item.Code)) continue;
            sb.AppendLine(s.Title);
            sb.AppendLine(s.Body ?? "");
            if (s.TableRows.Count > 0)
            {
                sb.AppendLine();
                foreach (string row in s.TableRows)
                    sb.AppendLine(row);
            }
            sb.AppendLine();
        }

        foreach (OperatAttachment a in doc.Attachments.OrderBy(x => x.Number))
        {
            string blob = (a.FileName + " " + a.Caption).ToLowerInvariant();
            if (blob.Contains(item.Code, StringComparison.OrdinalIgnoreCase) ||
                blob.Contains(item.Title.Split(' ')[0], StringComparison.OrdinalIgnoreCase))
            {
                sb.AppendLine($"Załącznik {a.Number}: {a.FileName} — {a.Caption}");
            }
        }

        if (sb.Length < 80)
            sb.AppendLine("(Element oznaczony jako obecny w operacie — szczegóły w 00_OPERAT_PELNY.txt)");

        return sb.ToString();
    }

    private static string BuildCsvForItem(OperatDocument doc, OperatRequiredItem item)
    {
        foreach (OperatSection s in doc.Sections)
        {
            if (s.TableRows.Count == 0) continue;
            if (SectionLikelyMatches(s, item.Code) ||
                item.Code is "WYKAZ" or "DZIALKI")
            {
                return string.Join("\r\n", s.TableRows) + "\r\n";
            }
        }
        return "Info;Wartosc\r\nBrakTabeli;1\r\n";
    }

    private static bool SectionLikelyMatches(OperatSection s, string code)
    {
        string t = (s.Title ?? "").ToLowerInvariant();
        return code.ToUpperInvariant() switch
        {
            "META" => t.Contains("przedmiot") || t.Contains("karta") || t.Contains("wstęp"),
            "CRS" => t.Contains("układ") || t.Contains("crs") || t.Contains("skala"),
            "G7" => t.Contains("g-7") || t.Contains("protokół"),
            "WYKAZ" => t.Contains("wykaz") || t.Contains("punkt"),
            "SZKIC" => t.Contains("szkic"),
            "SPIS" => t.Contains("spis"),
            "PODPIS" => t.Contains("podpis") || t.Contains("wniosk"),
            "KOMPOZYCJA" => t.Contains("kompozyc") || t.Contains("skala"),
            "WYWIAD" => t.Contains("wywiad"),
            "DZIALKI" => t.Contains("dział") || t.Contains("poligon"),
            "ZAKRES" => t.Contains("zakres"),
            "WYNIKI" => t.Contains("wynik") || t.Contains("tabel"),
            "POROWNANIE" => t.Contains("porówn") || t.Contains("projekt"),
            "MAPA" => t.Contains("mapa"),
            _ => t.Contains(code, StringComparison.OrdinalIgnoreCase)
        };
    }

    private static string? FindAttachmentPath(OperatDocument doc, string code, string ext)
    {
        foreach (OperatAttachment a in doc.Attachments)
        {
            string blob = (a.FileName + " " + a.Caption).ToLowerInvariant();
            bool codeOk = blob.Contains(code, StringComparison.OrdinalIgnoreCase) ||
                          (code == "SZKIC" && blob.Contains("szkic")) ||
                          (code == "WYWIAD" && blob.Contains("wywiad"));
            if (!codeOk) continue;
            if (!string.IsNullOrWhiteSpace(a.RelativePath) &&
                a.RelativePath.EndsWith(ext, StringComparison.OrdinalIgnoreCase) &&
                File.Exists(a.RelativePath))
                return a.RelativePath;
        }
        return null;
    }

    private static void Write(string folder, string name, string content, ExportResult result)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, content, Encoding.UTF8);
        result.WrittenFiles.Add(path);
        result.FileCount++;
    }

    private static string SanitizeFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "operat";
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder();
        foreach (char c in name.Trim())
            sb.Append(invalid.Contains(c) || c == ' ' ? '_' : c);
        string s = sb.ToString();
        return s.Length > 60 ? s[..60] : s;
    }
}
