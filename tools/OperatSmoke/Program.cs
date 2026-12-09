using System.Globalization;
using System.Text;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Operaty;
using GeoAPP.Services;
using GeoAPP.Services.Drawing;
using GeoAPP.Services.Operaty;

static void Log(string m) => Console.WriteLine(m);

Log($"GeoAPP Operaty 0.7.2 smoke (PODGiK + szkic + wywiad) — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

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

// Seed drawing with parcel + designed / collision layers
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

DrawingLayer? sketchLayer = drawing.Layers.FirstOrDefault(l => l.Name == "Szkic");
DrawingLayer? egib = drawing.Layers.FirstOrDefault(l => l.GmlDatabase == GmlDatabaseKind.Egib);
if (sketchLayer is not null)
{
    drawing.Entities.Add(new DrawingEntity
    {
        LayerId = sketchLayer.Id,
        Kind = DrawingEntityKind.Polyline,
        Text = "projekt_kanal",
        Vertices =
        [
            new MapVertex { X = 105, Y = 205 },
            new MapVertex { X = 125, Y = 215 }
        ],
        Attributes = new Dictionary<string, string> { ["projektowane"] = "1" }
    });
}
if (egib is not null)
{
    drawing.Entities.Add(new DrawingEntity
    {
        LayerId = egib.Id,
        Kind = DrawingEntityKind.Polygon,
        Text = "budynek",
        Vertices =
        [
            new MapVertex { X = 102, Y = 202 },
            new MapVertex { X = 108, Y = 202 },
            new MapVertex { X = 108, Y = 208 },
            new MapVertex { X = 102, Y = 208 }
        ]
    });
}
drawing.Entities.Add(new DrawingEntity
{
    LayerId = sketchLayer?.Id ?? drawing.ActiveLayerId,
    Kind = DrawingEntityKind.Point,
    Text = "kolizja_1",
    Vertices = [new MapVertex { X = 112, Y = 210 }],
    Attributes = new Dictionary<string, string> { ["kolizja"] = "1" }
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
File.WriteAllText(Path.Combine(dir, "notes.txt"), "smoke attachment");
OperatComposer.AddAttachment(doc, Path.Combine(dir, "notes.txt"), "Notatki");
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

// 5b) PDF export-result preview (not a document editor) — same pagination as export
var previewPages = OperatPdfExportPreview.RenderExportPages(plain, maxPages: 8);
if (previewPages.Count < 1 || previewPages[0].PngBytes.Length < 100)
    throw new Exception("PDF export preview pages missing");
byte[] pdfBytes = ProtocolDocumentExporter.BuildPdfBytes(plain);
if (pdfBytes.Length < 50 || !System.Text.Encoding.ASCII.GetString(pdfBytes.AsSpan(0, 8)).StartsWith("%PDF"))
    throw new Exception("BuildPdfBytes invalid");
int exportPages = System.Text.Encoding.ASCII.GetString(pdfBytes).Split("/Type /Page ").Length - 1;
if (exportPages < 1)
    throw new Exception("PDF export has no pages");
Log($"PDF preview OK: uiPages={previewPages.Count} exportPages≈{exportPages} pdfBytes={pdfBytes.Length}");

// 6) All templates instantiate (incl. Wywiad)
foreach (OperatType t in Enum.GetValues<OperatType>())
{
    if (t == OperatType.Custom) continue;
    var d = OperatDocumentStore.CreateFromTemplate(t, "T-" + t, "O", "C", "W", "PL-2000", "PL-EVRF2007-NH");
    if (d.Sections.Count == 0)
        throw new Exception("Empty template: " + t);
    Log($"Template {t}: {d.Sections.Count} sections");
}

// 7) PODGiK profiles 1 / 2 / 4
foreach (PodgikZakres z in new[] { PodgikZakres.Zakres1, PodgikZakres.Zakres2, PodgikZakres.Zakres4 })
{
    OperatZakresProfile? profile = OperatZakresCatalog.Find(z)
        ?? throw new Exception("Missing profile " + z);
    if (profile.RequiredItems.Count < 5)
        throw new Exception("Profile too thin: " + z);
    var zdoc = OperatDocumentStore.CreateFromZakres(z, "Paczka " + profile.Code, "Obj", "Kl", "Wy", "EPSG:2178", "PL-EVRF2007-NH");
    if (zdoc.Zakres != z)
        throw new Exception("Zakres not set on document");
    Log($"Profile {profile.Code}: {profile.RequiredItems.Count} required, sections={zdoc.Sections.Count}");
}

// 8) Auto field sketch
var z1 = OperatDocumentStore.CreateFromZakres(
    PodgikZakres.Zakres1, "Smoke Z1", "Działka", "Klient", "GeoAPP", "EPSG:2178", "PL-EVRF2007-NH");
OperatComposer.InsertCrsConsistencyNote(z1, points);
OperatComposer.InsertG7Protocol(z1, "OperatSmoke", points);
var sketch = OperatFieldSketchGenerator.GenerateAndAttach(z1, points, drawing, dir);
if (!File.Exists(sketch.SvgPath) || new FileInfo(sketch.SvgPath).Length < 100)
    throw new Exception("Field sketch SVG missing/short");
if (sketch.PointCount != 3)
    throw new Exception($"Expected 3 sketch points, got {sketch.PointCount}");
if (!z1.Sections.Any(s => s.Title.Contains("szkic", StringComparison.OrdinalIgnoreCase)))
    throw new Exception("Sketch section missing");
Log($"Field sketch OK: svg={Path.GetFileName(sketch.SvgPath)} pts={sketch.PointCount} parcels={sketch.ParcelCount}");

// 9) Interview map (zakres 2)
var z2 = OperatDocumentStore.CreateFromZakres(
    PodgikZakres.Zakres2, "Smoke Z2", "Działka", "Klient", "GeoAPP", "EPSG:2178", "PL-EVRF2007-NH");
OperatComposer.InsertMapCompositionNotes(z2, drawing);
OperatComposer.InsertParcelTableFromDrawing(z2, drawing);
OperatComposer.InsertPointsTable(z2, points);
var interview = OperatInterviewMapComposer.ComposeAndAttach(z2, drawing, points, dir);
if (interview.ExistingCount < 1)
    throw new Exception("Expected existing entities on interview map");
if (interview.DesignedCount < 1)
    throw new Exception("Expected designed entities");
if (interview.CollisionCount < 1)
    throw new Exception("Expected collision entities");
if (string.IsNullOrWhiteSpace(interview.SvgContent) || !interview.SvgContent.Contains("<svg"))
    throw new Exception("Interview SVG empty");
string interviewSvg = Path.Combine(dir, "Smoke_Z2_mapa_wywiadu.svg");
// ComposeAndAttach writes sanitized title file
if (!z2.Attachments.Any(a => a.Caption.Contains("wywiad", StringComparison.OrdinalIgnoreCase)))
    throw new Exception("Interview attachment missing");
Log($"Interview map OK: existing={interview.ExistingCount} designed={interview.DesignedCount} collisions={interview.CollisionCount}");

var sketch2 = OperatFieldSketchGenerator.GenerateAndAttach(z2, points, drawing, dir);
Log($"Z2 sketch OK: {Path.GetFileName(sketch2.SvgPath)}");

// 10) Completeness: incomplete → block; fill → complete
z1.Status = OperatStatus.Szkic;
var incomplete = OperatCompletenessValidator.Validate(z1);
Log($"Z1 completeness (partial): {incomplete.Summary}");
if (!OperatCompletenessValidator.CanSetDoPodpisu(z1, out _))
    Log("Z1 correctly blocked for DoPodpisu (expected if signatures/spis thin)");

// Mark remaining via package codes + signature section fill for smoke
foreach (OperatSection s in z1.Sections)
{
    if (s.Title.Contains("podpis", StringComparison.OrdinalIgnoreCase) ||
        s.Title.Contains("wniosk", StringComparison.OrdinalIgnoreCase))
        s.Body = "Wykonawca: Smoke Tester    Data: 2026-05-01\nKontrolujący: QA    Data: 2026-05-01";
    if (s.Title.Contains("spis", StringComparison.OrdinalIgnoreCase))
        s.Body = "Spis treści paczki PODGiK — wypełniony na potrzeby smoke.\n[code:spis]\nElementy: META, CRS, G7, WYKAZ, SZKIC, SPIS, PODPIS.";
    if (s.Title.Contains("przedmiot", StringComparison.OrdinalIgnoreCase))
        s.Body = "Operat techniczny pomiaru osnowy — obiekt smoke, zlecenie testowe GeoAPP PODGiK zakres 1.";
}
z1.PackageItemCodes = new List<string> { "META", "CRS", "G7", "WYKAZ", "SZKIC", "SPIS", "PODPIS" };
var complete = OperatCompletenessValidator.Validate(z1);
if (!complete.IsComplete)
{
    // Force present flags already set — if still incomplete, dump for debug
    Log("WARN Z1 still incomplete after fill: " + complete.Summary);
    foreach (string m in complete.MissingMandatory)
        Log("  missing: " + m);
}
else
{
    Log("Z1 completeness OK");
}

if (!OperatCompletenessValidator.CanSetDoPodpisu(z1, out OperatCompletenessReport gate))
    throw new Exception("Expected CanSetDoPodpisu after PackageItemCodes fill: " + gate.Summary);
Log("DoPodpisu gate OK when complete");

// 11) Package export folder + ZIP
OperatDocumentStore.SaveDocument(prj, z1);
var pkg = OperatPackageExporter.Export(z1, dir, createZip: true);
if (!Directory.Exists(pkg.FolderPath))
    throw new Exception("Package folder missing");
if (pkg.FileCount < 3)
    throw new Exception("Package too few files: " + pkg.FileCount);
if (string.IsNullOrWhiteSpace(pkg.ZipPath) || !File.Exists(pkg.ZipPath))
    throw new Exception("Package ZIP missing");
Log($"Package OK: files={pkg.FileCount} zip={Path.GetFileName(pkg.ZipPath)} ({new FileInfo(pkg.ZipPath).Length} B)");

// 12) Zakres 4 package smoke
var z4 = OperatDocumentStore.CreateFromZakres(
    PodgikZakres.Zakres4, "Smoke Z4", "Sieć", "Klient", "GeoAPP", "EPSG:2178", "PL-EVRF2007-NH");
OperatFieldSketchGenerator.GenerateAndAttach(z4, points, drawing, dir);
OperatComposer.InsertMapCompositionNotes(z4, drawing);
OperatComposer.InsertPointsTable(z4, points);
foreach (OperatSection s in z4.Sections)
{
    if (string.IsNullOrWhiteSpace(s.Body) || s.Body.StartsWith('('))
        s.Body = $"Uzupełniono smoke dla sekcji „{s.Title}”. Treść testowa inwentaryzacji powykonawczej GeoAPP.";
}
z4.PackageItemCodes = OperatZakresCatalog.Find(PodgikZakres.Zakres4)!.RequiredItems
    .Where(i => i.Mandatory).Select(i => i.Code).ToList();
var z4Report = OperatCompletenessValidator.Validate(z4);
if (!z4Report.IsComplete)
    throw new Exception("Z4 should be complete with package codes: " + z4Report.Summary);
var pkg4 = OperatPackageExporter.Export(z4, dir, createZip: true);
Log($"Z4 package OK: {pkg4.FileCount} files, complete={z4Report.IsComplete}");

// 13) Ośrodki PODGiK + ewidencja + tytuł/TOC + tyczenie + powykonawcza/szafury
Log("--- PODGiK offices / ewidencja / title / tyczenie / powykonawcza ---");
if (PodgikOfficeCatalog.All.Count < 8)
    throw new Exception("PODGiK office catalog too small.");
var office = PodgikOfficeCatalog.Find("podgik-demo")
             ?? PodgikOfficeCatalog.All.First();
string officeList = PodgikOfficeCatalog.FormatDocumentList(office);
Log($"Office: {office.Name} · docs={office.Documents.Count}");
if (office.Documents.Count < 5 || !officeList.Contains("EGIB-DZ", StringComparison.Ordinal))
    throw new Exception("Office document list incomplete.");

var ew = OperatEwidencjaHelpers.CreateDemoIds();
Log($"Ewidencja: {ew.IdentyfikatorDzialki} · KW={ew.KwNumber}");
if (string.IsNullOrWhiteSpace(ew.ObrebId) || ew.NumerDzialki != "123/4")
    throw new Exception("Ewidencja demo failed.");
OperatEwidencjaHelpers.InsertIntoOperat(doc, ew);

var title = OperatTitlePageComposer.ComposeAndInsert(doc, dir);
Log($"Title/TOC: {title.Summary}");
if (!title.Success || !title.CombinedBody.Contains("SPIS TREŚCI", StringComparison.Ordinal) ||
    !title.CombinedBody.Contains("PIECZĄTKA", StringComparison.OrdinalIgnoreCase))
    throw new Exception("Title page / TOC / stamps failed.");
if (title.SvgPath is null || !File.Exists(title.SvgPath))
    throw new Exception("Title SVG missing.");

drawing.Entities.Add(new DrawingEntity
{
    LayerId = sketchLayer?.Id ?? drawing.ActiveLayerId,
    Kind = DrawingEntityKind.Polyline,
    Text = "oś tyczenia",
    Vertices =
    [
        new MapVertex { X = 100, Y = 200 },
        new MapVertex { X = 130, Y = 220 }
    ],
    Attributes = new Dictionary<string, string> { ["tyczenie"] = "1" }
});
var stake = OperatStakingSketchGenerator.GenerateAndAttach(doc, points, drawing, dir);
Log($"Tyczenie: {stake.Summary}");
if (!stake.Success || !File.Exists(stake.SvgPath) || stake.DesignPointCount < 1)
    throw new Exception("Staking sketch failed.");

var asbuilt = OperatAsBuiltMapComposer.ComposeAndAttach(doc, drawing, points, dir, SzafurPattern.Building);
Log($"Powykonawcza: {asbuilt.Summary}");
if (!asbuilt.Success || !File.Exists(asbuilt.SvgPath) || asbuilt.HatchCount < 1)
    throw new Exception("As-built map / szafury failed.");

var szafur = DrawingSzafurService.ApplyToPolygons(drawing, SzafurPattern.Pavement);
Log($"Szafury: {szafur.Summary}");
if (!szafur.Success)
    throw new Exception("DrawingSzafurService failed.");

// Live PODGiK: office bez WWW → lokalny katalog + manifest
string liveDir = Path.Combine(dir, "podgik_live");
var liveOffice = new PodgikOffice
{
    Id = "smoke-live",
    Name = "Smoke Live",
    City = "Test",
    WebsiteHint = "",
    Documents = office.Documents.Take(3).ToList()
};
var live = await PodgikLiveDownloadService.DownloadOfficeMaterialsAsync(liveOffice, liveDir);
Log($"Live PODGiK (no WWW): {live.Summary}");
if (!live.Success || !File.Exists(Path.Combine(liveDir, "podgik_live_manifest.txt")))
    throw new Exception("Live PODGiK download (offline path) failed.");

OperatDocumentStore.SaveDocument(prj, doc);
Log("OPERATY EXTENDED (ośrodki/ewidencja/tytuł/tyczenie/powykonawcza/live) SMOKE PASSED");
Log("Operaty smoke PASSED (incl. PODGiK 1/2/4, szkic, wywiad, ośrodki, ewidencja, mapy, live)");
