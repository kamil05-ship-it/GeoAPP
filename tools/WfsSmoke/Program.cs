using System.Text;
using GeoAPP.Services.Drawing;

static void Log(string m) => Console.WriteLine(m);

Log($"GeoAPP WFS 0.5.1 smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

// 1) Catalog
if (NetworkServiceCatalog.BuiltIn.Count < 4)
    throw new Exception("Catalog too small");
if (NetworkServiceCatalog.OfKind(NetworkServiceKind.Wfs).Count() < 2)
    throw new Exception("Expected ≥2 WFS entries");
Log($"Catalog: {NetworkServiceCatalog.BuiltIn.Count} services");

// 2) Mock GetCapabilities
const string capsXml = """
<?xml version="1.0"?>
<WFS_Capabilities version="2.0.0" xmlns="http://www.opengis.net/wfs/2.0">
  <ServiceIdentification><Title>Mock Geoportal WFS</Title></ServiceIdentification>
  <FeatureTypeList>
    <FeatureType><Name>ms:Fundamentalna_pozioma</Name><Title>Osnowa</Title></FeatureType>
    <FeatureType><Name>dzialki</Name><Title>EGiB</Title></FeatureType>
  </FeatureTypeList>
</WFS_Capabilities>
""";
WfsCapabilitiesInfo caps = DrawingWfsService.ParseCapabilities(capsXml);
Log($"Capabilities: {caps.Message} types={string.Join(",", caps.TypeNames)}");
if (caps.TypeNames.Count != 2)
    throw new Exception("Capabilities type count mismatch");

// 3) Mock GetFeature GML → drawing
const string gml = """
<?xml version="1.0"?>
<wfs:FeatureCollection xmlns:wfs="http://www.opengis.net/wfs/2.0" xmlns:gml="http://www.opengis.net/gml/3.2" xmlns:ms="http://mapserver.gis.umn.edu/mapserver">
  <wfs:member>
    <ms:Fundamentalna_pozioma gml:id="P1" xmlns:gml="http://www.opengis.net/gml/3.2">
      <ms:numerPunktu>1</ms:numerPunktu>
      <ms:geom><gml:Point><gml:pos>500000 650000</gml:pos></gml:Point></ms:geom>
    </ms:Fundamentalna_pozioma>
  </wfs:member>
  <wfs:member>
    <ms:dzialka gml:id="D1" xmlns:gml="http://www.opengis.net/gml/3.2">
      <ms:idDzialki>123/4</ms:idDzialki>
      <ms:geom>
        <gml:Polygon>
          <gml:exterior>
            <gml:LinearRing>
              <gml:posList>500000 650000 500050 650000 500050 650040 500000 650040 500000 650000</gml:posList>
            </gml:LinearRing>
          </gml:exterior>
        </gml:Polygon>
      </ms:geom>
    </ms:dzialka>
  </wfs:member>
</wfs:FeatureCollection>
""";

var (entities, parcels) = DrawingWfsService.ParseGmlToDrawing(gml);
Log($"ParseGml: entities={entities.Count} parcels={parcels.Count}");
if (entities.Count < 1)
    throw new Exception("Expected ≥1 point entity");
if (parcels.Count < 1)
    throw new Exception("Expected ≥1 parcel");
Log($"  point text={entities[0].Text} parcel={parcels[0].Number} verts={parcels[0].Vertices.Count}");

// 4) URL builder + cache config + API key (no network)
string url = DrawingWfsService.BuildGetFeatureUrl(
    "https://example.test/wfs", "ms:Fundamentalna_pozioma", "EPSG:2180",
    1, 2, 3, 4, null, 100);
if (!url.Contains("GetFeature", StringComparison.Ordinal) || !url.Contains("BBOX="))
    throw new Exception("Bad GetFeature URL: " + url);
DrawingWfsService.Configure(maxFeatures: 200, cacheTtl: TimeSpan.FromMinutes(1), apiKey: "test-key");
DrawingWfsService.ApiKey = "test-key";
DrawingWfsService.ClearCache();
Log("URL/cache/API key OK");

// 5) Export GML
string dir = Path.Combine(Path.GetTempPath(), "geoapp_wfs_smoke_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
Directory.CreateDirectory(dir);
string outGml = Path.Combine(dir, "out.gml");
DrawingWfsService.ExportFetchedGml(outGml, gml);
if (!File.Exists(outGml) || new FileInfo(outGml).Length < 50)
    throw new Exception("Export GML failed");
Log($"Export OK: {outGml}");

Log("WFS smoke PASSED");
