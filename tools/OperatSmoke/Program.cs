using System.Globalization;
using System.Text;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Operaty;
using GeoAPP.Services;
using GeoAPP.Services.Operaty;

static void Log(string m) => Console.WriteLine(m);

Log($"GeoAPP Operaty 0.5.0 smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

string dir = Path.Combine(Path.GetTempPath(), "geoapp_operat_smoke_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
Directory.CreateDirectory(dir);
string prj = Path.Combine(dir, "smoke.prj");
Log("Temp: " + dir);

ProjectArchiveStore.Create(prj, "OperatSmoke");

// Seed points
var points = new SurveyPoint[]
{
    new("1", "100.000", "200.000", "120.10", "OSN"),
    new("2", "110.500", "205.250", "120.25", "OSN"),
    new("3", "120.000", "198.750", "119.90", "PKT"),
};
ProjectArchiveStore.SavePoints(prj, points);

// Seed drawing with a simple parcel polygon
var drawing = DrawingDocument.CreateDefault();
drawing.CrsCode = "EPSG:2178";
drawing.Parcels.Add(new DrawingParcel
{
    Number = "123/4",
    Vertices =
    [
        new MapVertex { X = 100, Y = 200 },
        new MapVertex { X = 130, Y = 200 },
        new MapVertex { X = 130, Y = 220 },
        new MapVertex { X = 100, Y = 220 }
    ]
});
ProjectArchiveStore.SaveDrawing(prj, drawing);

// 1) Create from template
var doc = OperatDocumentStore.CreateFromTemplate(
    OperatType.Osnowa,
    "Operat osnowy smoke",
    "Działka testowa",
    "Zleceniodawca SA",
    "GeoAPP Smoke",
    "EPSG:2178",
    "PL-EVRF2007-NH");
OperatComposer.InsertCrsConsistencyNote(doc, points);
OperatComposer.InsertG7Protocol(doc, "OperatSmoke", points);
OperatComposer.InsertMapCompositionNotes(doc, drawing);
OperatComposer.InsertParcelTableFromDrawing(doc, drawing);
OperatComposer.AddAttachment(doc, Path.Combine(dir, "notes.txt"), "Notatki");
File.WriteAllText(Path.Combine(dir, "notes.txt"), "smoke attachment");
OperatDocumentStore.SaveDocument(prj, doc);
Log($"Saved operat id={doc.Id} sections={doc.Sections.Count} attachments={doc.Attachments.Count}");

// 2) Reload from archive
OperatIndex index = OperatDocumentStore.ReadIndex(prj);
if (index.Items.Count != 1)
    throw new Exception($"Expected 1 operat in index, got {index.Items.Count}");
var loaded = OperatDocumentStore.ReadDocument(prj, doc.Id)
    ?? throw new Exception("Failed to reload operat");
if (loaded.Sections.Count < 4)
    throw new Exception($"Too few sections: {loaded.Sections.Count}");
if (!loaded.Sections.Any(s => s.TableRows.Count > 0))
    throw new Exception("Expected at least one table section");
Log($"Reload OK: title={loaded.Title} v={loaded.Version} status={loaded.Status}");

// 3) Version bump + status
OperatComposer.BumpVersion(loaded, "Smoke review", OperatStatus.DoPodpisu);
OperatDocumentStore.SaveDocument(prj, loaded);
loaded = OperatDocumentStore.ReadDocument(prj, doc.Id)!;
if (loaded.Version < 2 || loaded.Status != OperatStatus.DoPodpisu)
    throw new Exception("Version/status bump failed");
Log($"Version OK: v{loaded.Version} status={loaded.Status}");

// 4) Custom template clone
var custom = OperatDocumentStore.CloneAsCustomTemplate(loaded, "Szablon firmowy smoke");
OperatDocumentStore.SaveDocument(prj, custom);
index = OperatDocumentStore.ReadIndex(prj);
if (index.Items.Count < 2)
    throw new Exception("Custom template not indexed");
Log($"Custom template OK: {custom.Title}");

// 5) Compose + export PDF/DOCX/RTF
string plain = OperatDocumentStore.ComposePlainText(loaded);
if (plain.Length < 200 || !plain.Contains("OPERAT", StringComparison.OrdinalIgnoreCase))
    throw new Exception("ComposePlainText too short / missing title");

string pdf = Path.Combine(dir, "operat.pdf");
string docx = Path.Combine(dir, "operat.docx");
string rtf = Path.Combine(dir, "operat.rtf");
ProtocolDocumentExporter.ExportText(pdf, plain, "PDF");
ProtocolDocumentExporter.ExportText(docx, plain, "DOCX");
ProtocolDocumentExporter.ExportText(rtf, plain, "RTF");
foreach (string p in new[] { pdf, docx, rtf })
{
    if (!File.Exists(p) || new FileInfo(p).Length < 50)
        throw new Exception("Export failed: " + p);
    Log($"Export OK: {Path.GetFileName(p)} ({new FileInfo(p).Length} B)");
}

// 6) All templates instantiate
foreach (OperatType t in Enum.GetValues<OperatType>())
{
    if (t == OperatType.Custom) continue;
    var d = OperatDocumentStore.CreateFromTemplate(t, "T-" + t, "O", "C", "W", "PL-2000", "PL-EVRF2007-NH");
    if (d.Sections.Count == 0)
        throw new Exception("Empty template: " + t);
    Log($"Template {t}: {d.Sections.Count} sections");
}

Log("Operaty smoke PASSED");
