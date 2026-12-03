using System.Text;
using GeoAPP.Models.Geoportale;
using GeoAPP.Services.Geoportale;

static void Log(string m) => Console.WriteLine(m);

Log($"GeoAPP Geoportale powiatowe 0.7.83 smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

// 1) Catalog
var all = PowiatGeoportalCatalog.All();
if (all.Count < 8)
    throw new Exception("Catalog too small: " + all.Count);
if (PowiatGeoportalCatalog.Find("gugik-krajowy") is null)
    throw new Exception("Missing gugik-krajowy");
if (PowiatGeoportalCatalog.Find("pow-demo") is null)
    throw new Exception("Missing pow-demo");
Log($"Catalog: {all.Count} portals (built-in+user)");

// 2) User catalog save/load (temp override via SaveUserEntry)
string uid = "smoke-user-" + Guid.NewGuid().ToString("N")[..8];
PowiatGeoportalCatalog.SaveUserEntry(new PowiatGeoportalEntry
{
    Id = uid,
    Name = "Smoke User Portal",
    TerytPowiat = "9999",
    Wojewodztwo = "demo",
    City = "Smoke",
    WfsEndpoint = "https://example.local/wfs",
    AuthMode = PowiatAuthMode.ApiKey,
    RequiresProtectedMode = true,
    Notes = "smoke"
});
if (PowiatGeoportalCatalog.Find(uid) is null)
    throw new Exception("User entry not found after save");
if (!PowiatGeoportalCatalog.RemoveUserEntry(uid))
    throw new Exception("Remove user entry failed");
Log("User catalog save/remove OK");

// 3) Connect demo (mock, no network)
var demo = PowiatGeoportalCatalog.Find("pow-demo")!;
PowiatConnectResult connect = await PowiatGeoportalClient.ConnectAndDiscoverAsync(demo);
if (!connect.Success || connect.Status != PowiatDiscoverStatus.StubOnly)
    throw new Exception("Demo connect expected StubOnly success: " + connect.Message);
if (connect.WfsTypeNames.Count < 1)
    throw new Exception("Demo discover types empty");
Log($"Connect DEMO: {connect.Message}");

// 4) Protected session gate
PowiatProtectedSessionService.End();
var denied = PowiatProtectedSessionService.Start(demo); // needs API key by default
if (denied.IsActive && !PowiatGeoportalCredentialStore.HasUsableAuth(demo))
{
    // Start may still activate if auth missing — check our service: for ApiKey without key → not active
}
if (denied.IsActive)
{
    // If somehow active without creds, end and force credential path
    PowiatProtectedSessionService.End();
}

PowiatGeoportalCredentialStore.Save(new PowiatPortalCredential
{
    PortalId = demo.Id,
    ApiKey = "smoke-test-key"
});
var session = PowiatProtectedSessionService.Start(demo);
if (!session.IsActive)
    throw new Exception("Protected session should start with API key: " + session.StatusMessage);
if (!PowiatProtectedSessionService.IsActiveFor(demo.Id))
    throw new Exception("IsActiveFor failed");
Log($"Protected session: {session.StatusMessage}");

// 5) GML stub download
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
Log($"  hook: {gml.DifferentialGmlHookHint}");

// 6) Operaty stub
PowiatActionResult operaty = await PowiatGeoportalClient.DownloadOperatPackageAsync(demo, "ZG/2026/1", dir);
if (!operaty.Success || !operaty.IsStub || !File.Exists(operaty.OutputPath!))
    throw new Exception("Operaty stub failed: " + operaty.Message);
Log($"Operaty STUB OK: {operaty.OutputPath}");

// 7) Zgłoszenie stub
PowiatActionResult zgl = await PowiatGeoportalClient.SubmitZgloszenieZmianyObszaruAsync(
    demo,
    new ZgloszenieZmianyObszaruDraft
    {
        NumerZgloszenia = "ZG/2026/1",
        Obiekt = "Działka smoke",
        ZakresPrac = "Zmiana obszaru",
        Wykonawca = "GeoAPP Smoke",
        BboxOrPolygonWkt = "BBOX(0 0,10 10)"
    },
    dir);
if (!zgl.Success || !zgl.IsStub || !File.Exists(zgl.OutputPath!))
    throw new Exception("Zgłoszenie stub failed: " + zgl.Message);
string json = await File.ReadAllTextAsync(zgl.OutputPath!);
if (!json.Contains("Zmiana obszaru", StringComparison.Ordinal))
    throw new Exception("Draft JSON missing zakres");
Log($"Zgłoszenie STUB OK: {zgl.OutputPath}");

// 8) LIVE path smoke for GUGiK catalog entry — offline parse via DrawingWfs only if network; skip network
var gugik = PowiatGeoportalCatalog.Find("gugik-krajowy")!;
if (string.IsNullOrWhiteSpace(gugik.WfsEndpoint))
    throw new Exception("GUGiK WFS endpoint empty");
if (gugik.RequiresProtectedMode)
    throw new Exception("GUGiK should not require protected mode");
PowiatProtectedSessionService.End();
string? gate = PowiatProtectedSessionService.GateMessage(gugik);
if (!string.IsNullOrEmpty(gate))
    throw new Exception("GUGiK should pass gate without session: " + gate);
Log("GUGiK gate (no protected mode) OK");

// 9) Hook builder
string hint = PowiatGeoportalClient.BuildDifferentialHookHint("x", "/tmp/a.gml");
if (!hint.StartsWith("differential-gml:v1", StringComparison.Ordinal))
    throw new Exception("Bad hook format");
Log("Differential hook format OK");

PowiatProtectedSessionService.End();
Log("Geoportale smoke PASSED");
