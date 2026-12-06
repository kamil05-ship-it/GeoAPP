# GeoAPP
Aplikacja geodezyjna do Obliczeń, Rysowania, Analiz GIS, pracy ze skanerami i dronami oraz generowania operatów

Licencja: [MIT](LICENSE). Zgłaszanie luk: [SECURITY.md](SECURITY.md). Wkład: [CONTRIBUTING.md](CONTRIBUTING.md).

## Pobieranie
Gotowe buildy są na stronie [Releases](https://github.com/kamil05-ship-it/GeoAPP/releases):

- **Windows x64** — `GeoAPP-win-x64.zip` → rozpakuj i uruchom `GeoAPP.exe` (pełny GDAL)
- **Windows ARM64 (Snapdragon)** — `GeoAPP-win-arm64.zip` → natywny ARM64; iGPU przez OpenCL (Adreno) / DX12; funkcje GDAL (SHP/część GIS) wymagają paczki x64 pod emulacją Prism (redist MaxRev tylko win-x64)
- **Linux x64** — `GeoAPP-linux-x64.tar.gz` → rozpakuj i uruchom `./GeoAPP`

Pakiety są self-contained (nie trzeba instalować .NET). Instalator MSIX / setup poza ZIP jest kandydatem na późniejszy tor dystrybucji.

### GPU (Windows)

Ustawienia → **Tryb GPU compute**: **Natywny (OpenCL)** (domyślny) lub **Emulacja (DX12 / WARP)**. Na Snapdragon OpenCL wybiera Adreno, gdy dostępne; DX12 działa na tej samej iGPU. Viewport mapy/3D używa Avalonia ANGLE → iGPU.

## Build from source

Do lokalnego builda potrzebny jest .NET SDK 10.0.

```bash
dotnet restore
dotnet build GeoAPP.csproj -c Release
```

Uruchomienie UI:

```bash
dotnet run --project GeoAPP.csproj -c Release
```

## Dane sieciowe i lokalne

- **Sieć (opcjonalnie):** podkład **WMS/WMTS** (np. Geoportal) oraz pobieranie katalogów modeli klasyfikacji / hubów OSS — tylko gdy użytkownik włączy funkcję lub wybierze download. Bez tych akcji aplikacja działa offline na lokalnych plikach.
- **Lokalnie:** projekty `.prj` (archiwum ZIP), rysunek, chmury, sesje dronów i cache kafelków/modeli są zapisywane w ścieżkach wskazanych przez użytkownika lub w typowych katalogach aplikacji systemu (np. `%LocalAppData%` / XDG). GeoAPP **nie wysyła telemetrii** — brak zdalnego śledzenia użycia (świadoma decyzja produktowa; opt-in dopiero po ewentualnej decyzji później).

## Bezpieczeństwo danych

GeoAPP działa jako aplikacja desktopowa i pracuje na plikach wskazanych przez użytkownika. Przed otwieraniem obcych danych projektowych warto zachować standardową ostrożność operacyjną: pracować na kopiach, weryfikować źródło plików i nie publikować danych wrażliwych w zgłoszeniach błędów.

## CAD (DXF / DWG)

Moduł **Rysowanie → Wymiana** obsługuje import/eksport DXF/DWG oraz **konwersję** DWG↔DXF i DWG/DXF → GeoJSON/SHP.
Używamy biblioteki [ACadSharp](https://github.com/DomCR/ACadSharp) (cross-platform) — **nie trzeba** instalować AutoCAD ani narzędzi ODA.

Przy eksporcie / konwersji DXF/DWG wybierz wersję AutoCAD (panel boczny lub dialog eksportu punktów): m.in. **2015** (AC1027), **2018** / **2020** (AC1032). Zapis DWG w wersji 2007 (AC1021) nie jest wspierany przez ACadSharp — wtedy wybierz DXF albo inną wersję.

## Analizy przestrzenne (0.2.x)

Moduł **Analizy przestrzenne** (od `0.2.0`) korzysta z rysunku projektu i punktów Obliczeń: pomiary długości/powierzchni/obwodu, **raport działek**, zapytania (najbliższy punkt, obiekty w poligonie / w zasięgu), tabela wyników z eksportem CSV/XLSX oraz zapis warstwy wynikowej na mapę.
Od **0.2.1 / 0.2.2**: geoprocessing jak w QGIS — **bufor**, **przecięcie**, **clip**, **suma**, **różnica**.
Od **0.2.3**: **statystyki warstw**, **warstwice**, **DEM/H** (IDW) oraz **zonal statistics**.
Od **0.2.4**: **objętość / nasyp-wykop**, **powierzchnia 3D**, **profil H**, eksport/import DEM (GeoTIFF/ASC/XYZ), **hillshade**.
Od **0.2.5**: **TIN** / **natural neighbor**, **isolines z rastra**, **contour polygons**, **simplify** warstwic.
Od **0.2.6**: **dissolve**, **bufor+dissolve**, **centroidy**, **Voronoi/Delaunay**, densify/simplify, multipart, **select by location**.
Od **0.2.7–0.2.9**: **field calculator**, **select by expression**, **join by location**, **zonal++**, **raster calc/reclass/clip**, **DEM QA** (histogram/hypsometry/protokół).

## Skanery 3D / chmury punktów (0.3.x)

Moduł **Skanery** (oraz podgląd w **Modelowanie 3D**) obsługuje duże chmury z naciskiem na płynność: oktree LOD, culling widoku, soft-Z, progressive stream i budżet punktów na klatkę. Opcjonalne przerzedzanie wyświetlania (co *n*-ty punkt, bazowo `n=1000`) jest dostępne dopiero jako dodatkowy filtr.

Import: **LAZ**/LAS, PLY, XYZ/PTS/TXT/CSV. Pipeline MLS / ALS / TLS (inspiracja workflow [HDMapping](https://github.com/MapsHD/HDMapping), implementacja własna) buduje trajektorię i chmurę w wspólnym układzie. Od `0.3.4`: klasyfikacja (auto/ręczna/model użytkownika) oraz składanie `continuousScanning` (IMU+LIO, porównanie z HDMapping). Od `0.3.6`/`0.3.7`: katalog modeli open-weights + **publiczne huby OSS** (Hugging Face ONNX/FRNet) — download, cache, wybór, inference native lub jasny bridge ONNX/torch. Od `0.3.8`: pełny trening modelu użytkownika (parametry, progress, biblioteka lokalna, export/import, RF + cechy PCA). Od `0.3.9`: zapis chmury wynikowej do archiwum `.prj` oraz podgląd trajektorii jako polilinii 3D. Od `0.7.14`: spektra koloru + RGB ALS/TLS/MLS + eksperymentalne video→chmura. Od `0.7.15`: **AI video→chmura** — wybieralne presety scene/surroundings (classical + publiczne ONNX depth/semantic, cache lokalny, ścieżka własnego modelu, trening `.geoapp-v2c`); `Microsoft.ML.OnnxRuntime`; smoke `--scene-ai`.

## Drony / fotogrametria (0.4.x)

Moduł **Drony** (`0.4.0`): import zdjęć JPG/TIFF/PNG z **EXIF** i **GNSS** (GPS EXIF + opcjonalnie CSV/MRK), lista statusów, zapis sesji w projekcie (`drone-flight.json`), oraz **wyrównanie** ★ Hybrid (GNSS ENU + ORB-lite features → sparse cloud + kamery w viewportcie 3D). Inspiracja workflow OpenSfM/COLMAP/ODM — implementacja własna C#, nie port 1:1. GCP, dense/orto/DSM/DTM i QA → późniejsze `0.4.x`.

## Operaty techniczne (0.5.x)

Moduł **Operaty** (`0.5.0`): składanie dokumentacji technicznej z wyników Obliczeń / Rysowania / Analiz — szablony (osnowa, mapa, inwentaryzacja, fotogrametria), spis treści, wstawki protokołów G-7, tabele działek, załączniki, status obiegu i historia wersji w archiwum `.prj`. Eksport **PDF / DOCX / RTF**. Inspiracja C-Geo / Geonet — nie ogólny word-processor i nie port 1:1.

## Usługi sieciowe GUGiK / WFS (0.5.1+)

W **Rysowaniu**: katalog wbudowanych usług Geoportal (WMS/WMTS/WFS), klient **WFS** (GetCapabilities / GetFeature → warstwy wektorowe), cache i limit zapytań, opcjonalny klucz API w ustawieniach, kontrola schematów/endpointów, eksport GML/GeoJSON. Inspiracja przeglądarki warstw QGIS — nie port 1:1.

## Modelowanie 3D (0.6.x)

Moduł **Modelowanie 3D**: budowa **TIN** z chmury / punktów Obliczeń / DEM, opcjonalne breaklines z mapy, decimate, przekroje, objętości między powierzchniami, eksport OBJ/PLY oraz CSV/DXF przekrojów, zapis w archiwum `.prj`. Inspiracja Metashape / ODM / QGIS TIN — nie port 1:1.

Od **0.6.1**: **Monitoring epok** — rejestr pomiarów w czasie, wyrównanie chmur, mapa ΔH, raport PK, przekrój różnicowy, protokół i CSV (`tools/MonitoringSmoke`).

## Wymiana branżowa (0.7.0)

**Rysowanie → Wymiana branżowa**: **LandXML** lite (punkty, działki, osie, TIN), **IFC-lite** (IfcSite/Building/CartesianPoint), **CityJSON** LOD0-1, **TurboMAP** (`.tmx` + pikiety TXT; detekcja `.kcd`). Subsety zgodne z workflow drogowym/kolejowym/budowlanym — inspiracja Revit/Civil3D/QGIS/TurboMAP, nie port 1:1. Smoke: `tools/ExchangeSmoke`.

## Automatyzacja workflow (0.7.1)

**Operaty → Automatyzacja**: szablony kroków na whiteliście (import punktów, TIN, przekrój, PDF operatu, tabela działek, demo epok MLS). Eksport/import JSON. CLI: `dotnet run --project tools/WorkflowSmoke -- --workflow=plik.json`.

