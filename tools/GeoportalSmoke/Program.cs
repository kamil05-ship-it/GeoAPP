using System.Text;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Ekw;
using GeoAPP.Models.Geoportale;
using GeoAPP.Services.Drawing;
using GeoAPP.Services.Ekw;
using GeoAPP.Services.Geoportale;

static void Log(string m) => Console.WriteLine(m);

Log($"GeoAPP Geoportale Panel wykonawcy robót 0.7.94 smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

// 1) Catalog
var all = PowiatGeoportalCatalog.All();
if (all.Count < 10)
    throw new Exception("Catalog too small: " + all.Count);
if (PowiatGeoportalCatalog.Find("gugik-krajowy") is null)
    throw new Exception("Missing gugik-krajowy");
if (PowiatGeoportalCatalog.Find("pow-demo") is null)
    throw new Exception("Missing pow-demo");
var kosz = PowiatGeoportalCatalog.Find("pow-koszalinski");
if (kosz is null || string.IsNullOrWhiteSpace(kosz.PortalGeodetyUrl)
    || !kosz.PortalGeodetyUrl.Contains("portal-geodety", StringComparison.OrdinalIgnoreCase))
    throw new Exception("Missing WebEWID Portal Geodety for koszalinski");
Log($"Catalog: {all.Count} portals; koszalinski PG={kosz.PortalGeodetyUrl}");

// 2) User catalog
string uid = "smoke-user-" + Guid.NewGuid().ToString("N")[..8];
PowiatGeoportalCatalog.SaveUserEntry(new PowiatGeoportalEntry
{
    Id = uid,
    Name = "Smoke User Portal",
    TerytPowiat = "9999",
    Wojewodztwo = "demo",
    City = "Smoke",
    WmsEndpoint = "https://example.local/wms",
    WmtsEndpoint = "https://example.local/wmts",
    PortalGeodetyUrl = "https://example.local/e-uslugi/portal-geodety",
    AuthMode = PowiatAuthMode.ApiKey,
    RequiresProtectedMode = true,
    Notes = "smoke"
});
if (PowiatGeoportalCatalog.Find(uid) is null)
    throw new Exception("User entry not found after save");
if (!PowiatGeoportalCatalog.RemoveUserEntry(uid))
    throw new Exception("Remove user entry failed");
Log("User catalog save/remove OK");

// 3) WMS/WMTS capabilities parse (offline)
const string wmsCaps = """
<WMS_Capabilities version="1.3.0">
  <Service><Title>Mock WMS</Title></Service>
  <Capability>
    <Layer><Title>Root</Title>
      <Layer><Name>dzialki</Name><Title>Działki</Title></Layer>
      <Layer><Name>budynki</Name><Title>Budynki</Title></Layer>
    </Layer>
  </Capability>
</WMS_Capabilities>
""";
WmsCapabilitiesInfo wmsInfo = DrawingWmsService.ParseCapabilities(wmsCaps);
if (wmsInfo.Layers.Count < 2)
    throw new Exception("WMS parse expected ≥2 layers: " + wmsInfo.Message);
Log($"WMS parse OK: {wmsInfo.Message}");

const string wmtsCaps = """
<Capabilities>
  <Contents>
    <Layer>
      <ows:Title xmlns:ows="http://www.opengis.net/ows/1.1">Orto</ows:Title>
      <ows:Identifier xmlns:ows="http://www.opengis.net/ows/1.1">ORTOFOTOMAPA</ows:Identifier>
    </Layer>
  </Contents>
</Capabilities>
""";
WmtsCapabilitiesInfo wmtsInfo = DrawingWmtsService.ParseCapabilities(wmtsCaps);
if (wmtsInfo.Layers.Count < 1)
    throw new Exception("WMTS parse expected ≥1 layer: " + wmtsInfo.Message);
Log($"WMTS parse OK: {wmtsInfo.Message}");

// 4) Portal Geodety helpers
var vendor = PortalGeodetyService.DetectVendor("https://koszalinski.webewid.pl/e-uslugi/portal-geodety");
if (vendor != PortalGeodetyVendor.WebEwid)
    throw new Exception("Expected WebEwid vendor, got " + vendor);
string built = PortalGeodetyService.BuildWebEwidPortalGeodetyUrl("gliwicki.webewid.pl");
if (!built.EndsWith("/e-uslugi/portal-geodety", StringComparison.OrdinalIgnoreCase))
    throw new Exception("Bad WebEWID URL build: " + built);
Log($"Portal Geodety detect/build OK: {built}");

// 5) Connect demo
var demo = PowiatGeoportalCatalog.Find("pow-demo")!;
PowiatConnectResult connect = await PowiatGeoportalClient.ConnectAndDiscoverAsync(demo);
if (!connect.Success || connect.Status != PowiatDiscoverStatus.StubOnly)
    throw new Exception("Demo connect expected StubOnly success: " + connect.Message);
if (connect.MapLayers.Count < 1)
    throw new Exception("Demo discover map layers empty");
if (connect.WfsTypeNames.Count < 1)
    throw new Exception("Demo discover WFS types empty");
Log($"Connect DEMO: {connect.Message} · layers={connect.MapLayers.Count}");

// 6) Protected session
PowiatProtectedSessionService.End();
PowiatGeoportalCredentialStore.Save(new PowiatPortalCredential
{
    PortalId = demo.Id,
    ApiKey = "smoke-test-key"
});
var session = PowiatProtectedSessionService.Start(demo);
if (!session.IsActive)
    throw new Exception("Protected session should start with API key: " + session.StatusMessage);
Log($"Protected session: {session.StatusMessage}");

// 7) GML stub + differential hook
string dir = Path.Combine(Path.GetTempPath(), "geoapp_geoportal_smoke_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
Directory.CreateDirectory(dir);
PowiatActionResult gml = await PowiatGeoportalClient.DownloadGmlAsync(
    demo, 0, 0, 10, 10, "dzialki", dir);
if (!gml.Success || !gml.IsStub || string.IsNullOrWhiteSpace(gml.OutputPath) || !File.Exists(gml.OutputPath))
    throw new Exception("GML stub failed: " + gml.Message);
if (string.IsNullOrWhiteSpace(gml.DifferentialGmlHookHint) ||
    !gml.DifferentialGmlHookHint.Contains("differential-gml:v1", StringComparison.Ordinal))
    throw new Exception("Missing differential GML hook hint");
Log($"GML STUB OK: {gml.OutputPath}");

// 8) Operaty → Portal Geodety guide (not fake REST success)
PowiatActionResult operaty = await PowiatGeoportalClient.DownloadOperatPackageAsync(demo, "ZG/2026/1", dir);
if (!operaty.Success || !File.Exists(operaty.OutputPath!))
    throw new Exception("Operaty guide failed: " + operaty.Message);
if (operaty.Channel is not (ZgloszenieChannel.PortalGeodetyBrowser or ZgloszenieChannel.FormPackageOnly))
    throw new Exception("Operaty should use Portal Geodety channel, got " + operaty.Channel);
string operatyTxt = await File.ReadAllTextAsync(operaty.OutputPath!);
if (!operatyTxt.Contains("Portal Geodety", StringComparison.OrdinalIgnoreCase))
    throw new Exception("Operaty guide missing Portal Geodety");
Log($"Operaty Portal Geodety guide OK: {operaty.OutputPath}");

// 9) Zgłoszenie → form package (not fake REST)
PowiatActionResult zgl = await PowiatGeoportalClient.SubmitZgloszenieZmianyObszaruAsync(
    demo,
    new ZgloszenieZmianyObszaruDraft
    {
        NumerZgloszenia = "ZG/2026/1",
        Obiekt = "Działka smoke",
        ZakresPrac = "Zmiana obszaru",
        Wykonawca = "GeoAPP Smoke",
        BboxOrPolygonWkt = "POLYGON((0 0,10 0,10 10,0 10,0 0))"
    },
    dir,
    openPortalGeodety: false);
if (!zgl.Success || string.IsNullOrWhiteSpace(zgl.OutputPath) || !Directory.Exists(zgl.OutputPath))
    throw new Exception("Zgłoszenie package failed: " + zgl.Message);
if (zgl.Channel != ZgloszenieChannel.PortalGeodetyBrowser
    && zgl.Channel != ZgloszenieChannel.FormPackageOnly)
    throw new Exception("Expected Portal Geodety / form package channel");
string manifest = await File.ReadAllTextAsync(Path.Combine(zgl.OutputPath!, "manifest.json"));
if (!manifest.Contains("portal-geodety.package", StringComparison.OrdinalIgnoreCase))
    throw new Exception("manifest missing schema");
if (!File.Exists(Path.Combine(zgl.OutputPath!, "obszar.wkt")))
    throw new Exception("missing obszar.wkt");
if (!File.Exists(Path.Combine(zgl.OutputPath!, "checklist.txt")))
    throw new Exception("missing checklist.txt");
if (!File.Exists(Path.Combine(zgl.OutputPath!, "README.md")))
    throw new Exception("missing README.md");
Log($"Zgłoszenie Portal Geodety package OK: {zgl.OutputPath}");

// 10) Open Portal Geodety DEMO (no browser)
var open = PortalGeodetyService.OpenInBrowser(demo);
if (!open.Success)
    throw new Exception("Demo open should succeed: " + open.Message);
Log($"Open DEMO: {open.Message}");

// 11) GUGiK gate
var gugik = PowiatGeoportalCatalog.Find("gugik-krajowy")!;
if (string.IsNullOrWhiteSpace(gugik.WmsEndpoint) || string.IsNullOrWhiteSpace(gugik.WmtsEndpoint))
    throw new Exception("GUGiK WMS/WMTS empty");
if (gugik.RequiresProtectedMode)
    throw new Exception("GUGiK should not require protected mode");
PowiatProtectedSessionService.End();
string? gate = PowiatProtectedSessionService.GateMessage(gugik);
if (!string.IsNullOrEmpty(gate))
    throw new Exception("GUGiK should pass gate without session: " + gate);
Log("GUGiK WMS/WMTS + gate OK");

// 12) Gaps doc present
if (!PortalGeodetyService.GapsDocument().Contains("WMS/WMTS", StringComparison.Ordinal))
    throw new Exception("Gaps doc incomplete");
Log("Gaps document OK");

// 13) Panel wykonawcy robót — lokalny rejestr (bez fake REST)
string robotyPath = Path.Combine(dir, "wykonawca-roboty.json");
// wymuś store w katalogu smoke: zapisz przez ResolvePath=null → LocalAppData; izolujemy ID unikalnym
string robId = "smoke-rob-" + Guid.NewGuid().ToString("N")[..8];
var robota = WykonawcaRobotyStore.Upsert(new WykonawcaRobota
{
    Id = robId,
    Tytul = "Smoke robota",
    NumerZgloszenia = "ZG/2026/SMOKE",
    PortalId = demo.Id,
    PortalName = demo.Name,
    TerytPowiat = demo.TerytPowiat,
    Status = RobotyStatus.Szkic,
    Obiekt = "Działka smoke",
    ZakresPrac = "Zmiana obszaru",
    Wykonawca = "GeoAPP Smoke",
    BboxOrPolygonWkt = "POLYGON((0 0,10 0,10 10,0 10,0 0))"
});
if (robota.Id != robId)
    throw new Exception("Upsert id mismatch");
if (WykonawcaRobotyStore.Find(robId) is null)
    throw new Exception("Robota not found after upsert");
var filtered = WykonawcaRobotyStore.Search("SMOKE", RobotyStatus.Szkic);
if (filtered.All(r => r.Id != robId))
    throw new Exception("Search/filter missed smoke robota");
robota = WykonawcaRobotyStore.SetStatus(robId, RobotyStatus.PaczkaPrzygotowana);
if (robota.Status != RobotyStatus.PaczkaPrzygotowana
    || robota.StatusLabel != "Paczka przygotowana")
    throw new Exception("SetStatus failed: " + robota.StatusLabel);
robota.LastPackagePath = zgl.OutputPath;
robota.LastGmlPath = gml.OutputPath;
robota.DifferentialGmlHookHint = gml.DifferentialGmlHookHint;
robota.Status = RobotyStatus.GmlWToku;
WykonawcaRobotyStore.Upsert(robota);
var again = WykonawcaRobotyStore.Find(robId)!;
if (again.Status != RobotyStatus.GmlWToku
    || string.IsNullOrWhiteSpace(again.DifferentialGmlHookHint)
    || !again.DifferentialGmlHookHint.Contains("differential-gml:v1", StringComparison.Ordinal))
    throw new Exception("Robota GML/ΔGML fields not persisted");
if (WykonawcaRobota.StatusToPolish(RobotyStatus.OczekujacaWPortalu) != "Oczekująca w Portalu")
    throw new Exception("Polish status label mismatch");
if (!WykonawcaRobotyStore.Remove(robId))
    throw new Exception("Remove robota failed");
if (WykonawcaRobotyStore.Find(robId) is not null)
    throw new Exception("Robota still present after remove");
Log($"Wykonawca roboty store OK (path hint {robotyPath})");

// 14) e-KW + wydruk działek (GML z KW / nieuregulowany)
const string ekwGml = """
<?xml version="1.0"?>
<wfs:FeatureCollection xmlns:wfs="http://www.opengis.net/wfs/2.0" xmlns:gml="http://www.opengis.net/gml/3.2" xmlns:egb="urn:gugik:specyfikacje:gmlas:ewidencjaGruntowIBudynkow:1.0">
  <wfs:member>
    <egb:EGB_DzialkaEwidencyjna gml:id="D1">
      <egb:idDzialki>123/4</egb:idDzialki>
      <egb:numerKW>WA1P/00012345/6</egb:numerKW>
      <egb:geometria>
        <gml:Polygon srsName="EPSG:2180">
          <gml:exterior><gml:LinearRing>
            <gml:posList>500000 200000 500020 200000 500020 200015 500000 200015 500000 200000</gml:posList>
          </gml:LinearRing></gml:exterior>
        </gml:Polygon>
      </egb:geometria>
    </egb:EGB_DzialkaEwidencyjna>
  </wfs:member>
  <wfs:member>
    <egb:EGB_DzialkaEwidencyjna gml:id="D2">
      <egb:idDzialki>99/1</egb:idDzialki>
      <egb:stanPrawny>nieuregulowany stan prawny</egb:stanPrawny>
      <egb:geometria>
        <gml:Polygon srsName="EPSG:2180">
          <gml:exterior><gml:LinearRing>
            <gml:posList>500030 200000 500050 200000 500050 200015 500030 200015 500030 200000</gml:posList>
          </gml:LinearRing></gml:exterior>
        </gml:Polygon>
      </egb:geometria>
    </egb:EGB_DzialkaEwidencyjna>
  </wfs:member>
</wfs:FeatureCollection>
""";

string ekwGmlPath = Path.Combine(dir, "dzialki_ekw.gml");
File.WriteAllText(ekwGmlPath, ekwGml);
var ekwParcels = ParcelEkwHelpers.LoadParcelsFromGml(ekwGmlPath);
if (ekwParcels.Count != 2)
    throw new Exception("e-KW GML parcel count: " + ekwParcels.Count);
var withKw = ekwParcels.First(p => p.Number == "123/4");
var unreg = ekwParcels.First(p => p.Number == "99/1");
if (!EkwBrowseService.CanBrowse(withKw))
    throw new Exception("Expected CanBrowse for KW parcel; KW=" + withKw.KwNumber + " status=" + withKw.LegalStatus);
if (EkwBrowseService.CanBrowse(unreg))
    throw new Exception("Unregulated parcel must not expose e-KW button");
if (unreg.LegalStatus != ParcelLegalStatus.Unregulated)
    throw new Exception("Expected Unregulated status, got " + unreg.LegalStatus);
if (EkwBrowseService.AvailableViewOptions.Count < 3)
    throw new Exception("Expected ≥3 e-KW view options");
if (!EkwBrowseService.TryParseKw("WA1P/00012345/6", out string court, out string num, out string chk)
    || court != "WA1P" || num != "00012345" || chk != "6")
    throw new Exception("KW parse failed");

var rows = ParcelEkwHelpers.BuildPrintRows(ekwParcels);
string continuousPdf = Path.Combine(dir, "wydruk_ciagly.pdf");
string pagesPdf = Path.Combine(dir, "wydruk_strony.pdf");
ParcelPrintService.ExportPdf(continuousPdf, rows, ParcelPrintLayout.Continuous, "Smoke ciągły");
ParcelPrintService.ExportPdf(pagesPdf, rows, ParcelPrintLayout.SinglePages, "Smoke strony");
if (!File.Exists(continuousPdf) || new FileInfo(continuousPdf).Length < 64)
    throw new Exception("Continuous parcel PDF missing/empty");
if (!File.Exists(pagesPdf) || new FileInfo(pagesPdf).Length < 64)
    throw new Exception("Single-pages parcel PDF missing/empty");

EkwBrowseResult ekwSession = EkwBrowseService.OpenInBrowser(
    withKw.KwNumber, EkwViewMode.StanAktualny, withKw.Number, openBrowser: false);
if (!ekwSession.Success || string.IsNullOrWhiteSpace(ekwSession.SessionSheetText))
    throw new Exception("e-KW session sheet failed: " + ekwSession.Message);
string ekwPdf = Path.Combine(dir, "ekw_sesja.pdf");
EkwBrowseService.SaveSessionPdf(ekwPdf, ekwSession, "Smoke notatka użytkownika");
if (!File.Exists(ekwPdf) || new FileInfo(ekwPdf).Length < 64)
    throw new Exception("e-KW session PDF missing/empty");
EkwBrowseResult zup = EkwBrowseService.OpenInBrowser(
    withKw.KwNumber, EkwViewMode.StanZupelny, withKw.Number, openBrowser: false);
if (!zup.SessionSheetText.Contains("zupełn", StringComparison.OrdinalIgnoreCase))
    throw new Exception("Stan zupełny sheet missing label");
Log($"e-KW + wydruk działek OK (KW={withKw.KwNumber}; unreg hidden; PDFs ok)");

PowiatProtectedSessionService.End();
Log("Geoportale smoke PASSED");
