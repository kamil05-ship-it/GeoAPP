# GeoAPP
Aplikacja geodezyjna do Obliczeń, Rysowania, Analiz GIS, pracy ze skanerami i dronami oraz generowania operatów

Wątpię że wcześniejsze wersje działają lepiej bo dopiero łatam ten AI slop.

contact: kamil.gniazdowski05@gmail.com

Licencja: [MIT](LICENSE). Zgłaszanie luk: [SECURITY.md](SECURITY.md). Wkład: [CONTRIBUTING.md](CONTRIBUTING.md).

## Źródła FOSS

GeoAPP korzysta z tych projektów open-source albo wzoruje na nich wybrane workflow. Implementacja jest własna C#.

- [HDMapping](https://github.com/MapsHD/HDMapping) — MLS / LIO, `continuousScanning`, pliki `HDMapping_params_*.toml` i `HDMapping_results_*.json`
- [QGIS](https://github.com/qgis/QGIS) — analizy przestrzenne, warstwy WMS/WFS, TIN
- [ACadSharp](https://github.com/DomCR/ACadSharp) — odczyt i zapis DXF/DWG
- [Avalonia](https://github.com/AvaloniaUI/Avalonia) — UI desktop
- [GDAL](https://github.com/OSGeo/gdal) — SHP / OGR / raster
- [PROJ](https://github.com/OSGeo/PROJ) — transformacje układów
- [OpenSfM](https://github.com/mapillary/OpenSfM), [COLMAP](https://github.com/colmap/colmap), [ODM](https://github.com/OpenDroneMap/ODM), [OpenMVS](https://github.com/cdcseacave/openMVS) — fotogrametria
- [OpenCV](https://github.com/opencv/opencv) — kalibracja YAML / cechy obrazu
- [ONNX Runtime](https://github.com/microsoft/onnxruntime) — modele scene-ai
- [Autoware](https://github.com/autowarefoundation/autoware) — model lidar_frnet
- [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) — MVVM

## Pobieranie
Gotowe buildy są na stronie [Releases](https://github.com/kamil05-ship-it/GeoAPP/releases):

- **Windows x64** — `GeoAPP-win-x64.zip` → rozpakuj i uruchom `GeoAPP.exe` (launcher; pełny [GDAL](https://github.com/OSGeo/gdal) w `bin/`)
- **Windows ARM64 (Snapdragon)** — `GeoAPP-win-arm64.zip` → natywny ARM64; iGPU przez OpenCL (Adreno) / DX12; funkcje [GDAL](https://github.com/OSGeo/gdal) (SHP/część GIS) wymagają paczki x64 pod Prism
- **Linux x64** — `GeoAPP-linux-x64.tar.gz` → rozpakuj i uruchom `./GeoAPP` (launcher; runtime w `bin/`)

W korzeniu ZIP/TAR: launcher + krótki `README-URUCHOM.txt`; biblioteki i pliki native w `bin/` (ścieżki aplikacji bez zmian). Pakiety są self-contained (nie trzeba instalować .NET). Instalator MSIX / setup poza ZIP jest kandydatem na późniejszy tor dystrybucji.

### GPU (Windows)

Ustawienia → **Tryb GPU compute**: **Natywny (OpenCL)** (domyślny) lub **Emulacja (DX12 / WARP)**. Na Snapdragon OpenCL wybiera Adreno, gdy dostępne; DX12 działa na tej samej iGPU. Viewport mapy/3D używa [Avalonia](https://github.com/AvaloniaUI/Avalonia) ANGLE → iGPU.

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

## CAD (DXF / DWG) i mapa (0.8.7–0.8.9)

Moduł **Rysowanie → Wymiana** obsługuje import/eksport DXF/DWG oraz **konwersję** DWG↔DXF i DWG/DXF → GeoJSON/SHP.
Używamy biblioteki [ACadSharp](https://github.com/DomCR/ACadSharp) (cross-platform) do odczytu i zapisu DXF/DWG.

Przy eksporcie / konwersji DXF/DWG wybierz wersję DXF/DWG (panel boczny lub dialog eksportu punktów): m.in. **2015** (AC1027), **2018** / **2020** (AC1032). Zapis DWG w wersji 2007 (AC1021) nie jest wspierany przez [ACadSharp](https://github.com/DomCR/ACadSharp) — wtedy wybierz DXF albo inną wersję.

Od **0.8.7**: **szafury** (kreskowanie poligonów — rysuj / zmień wzór / uchwyty kształtu) oraz **automatyczna mapa z projektu** (DXF + paczka ośrodka GML/CSV/manifest + GeoJSON/SHP/SVG).

Od **0.8.8 / 0.8.9**: **CAD→GML (ośrodek)** — jeden DWG/DXF → propozycje kodów GML po **fragmentach nazw warstw** (DROG, KRAW, CHOD, BUD, …) + fuzzy, ręczny review i preset; konfigurowalny katalog `%LocalAppData%/GeoAPP/cad-gml-keywords.json`. Import **HATCH** → szafury; eksport szafur → prawdziwy HATCH (lepsze krawędzie łuk/elipsa/spline).

## Analizy przestrzenne (0.2.x)

Moduł **Analizy przestrzenne** (od `0.2.0`) korzysta z rysunku projektu i punktów Obliczeń: pomiary długości/powierzchni/obwodu, **raport działek**, zapytania (najbliższy punkt, obiekty w poligonie / w zasięgu), tabela wyników z eksportem CSV/XLSX oraz zapis warstwy wynikowej na mapę. Od **0.8.10**: crash UI (notacja naukowa w `NumericUpDown`). Od **0.8.11**: layout wstążki Overnight nie zasłania mapy.
Od **0.2.1 / 0.2.2**: geoprocessing — **bufor**, **przecięcie**, **clip**, **suma**, **różnica**.
Od **0.2.3**: **statystyki warstw**, **warstwice**, **DEM/H** (IDW) oraz **zonal statistics**.
Od **0.2.4**: **objętość / nasyp-wykop**, **powierzchnia 3D**, **profil H**, eksport/import DEM (GeoTIFF/ASC/XYZ), **hillshade**.
Od **0.2.5**: **TIN** / **natural neighbor**, **isolines z rastra**, **contour polygons**, **simplify** warstwic.
Od **0.2.6**: **dissolve**, **bufor+dissolve**, **centroidy**, **Voronoi/Delaunay**, densify/simplify, multipart, **select by location**.
Od **0.2.7–0.2.9**: **field calculator**, **select by expression**, **join by location**, **zonal++**, **raster calc/reclass/clip**, **DEM QA** (histogram/hypsometry/protokół).
Od **0.8.88**: wyświetlanie warstw (opacity, kategorie, klasy, etykiety, legenda), histogram na panelu, podkład DEM, **mapa 3D** terenu oraz brakujące algorytmy rastra/wektora (slope, fill sinks, viewshed, proximity, DBSCAN, zonal histogram i pokrewne).

## Skanery 3D / chmury punktów (0.3.x)

Moduł **Skanery** (oraz podgląd w **Modelowanie 3D**) obsługuje duże chmury z naciskiem na płynność: oktree LOD, culling widoku, soft-Z, progressive stream i budżet punktów na klatkę. Opcjonalne przerzedzanie wyświetlania (co *n*-ty punkt, bazowo `n=1000`) jest dostępne dopiero jako dodatkowy filtr.

Import: **LAZ**/LAS, PLY, XYZ/PTS/TXT/CSV. Pipeline MLS / ALS / TLS (inspiracja workflow [HDMapping](https://github.com/MapsHD/HDMapping), implementacja własna) buduje trajektorię i chmurę w wspólnym układzie. Od `0.3.4`: klasyfikacja (auto/ręczna/model użytkownika) oraz składanie `continuousScanning` (IMU+LIO, porównanie z chmurą referencyjną). Od `0.3.6`/`0.3.7`: katalog modeli open-weights + **publiczne huby OSS** (Hugging Face ONNX/FRNet) — download, cache, wybór, inference native lub jasny bridge ONNX/torch. Od `0.3.8`: pełny trening modelu użytkownika (parametry, progress, biblioteka lokalna, export/import, RF + cechy PCA). Od `0.3.9`: zapis chmury wynikowej do archiwum `.prj` oraz podgląd trajektorii jako polilinii 3D. Od `0.7.14`: spektra koloru + RGB ALS/TLS/MLS + eksperymentalne video→chmura. Od `0.7.15`: **AI video→chmura** — wybieralne presety scene/surroundings (classical + publiczne ONNX depth/semantic, cache lokalny, ścieżka własnego modelu, trening `.geoapp-v2c`); [ONNX Runtime](https://github.com/microsoft/onnxruntime) (`Microsoft.ML.OnnxRuntime`); smoke `--scene-ai`.

## Drony / fotogrametria (0.4.x)

Moduł **Drony** (`0.4.0`): import zdjęć JPG/TIFF/PNG z **EXIF** i **GNSS** (GPS EXIF + opcjonalnie CSV/MRK), lista statusów, zapis sesji w projekcie (`drone-flight.json`), oraz **wyrównanie** ★ Hybrid (GNSS ENU + ORB-lite features → sparse cloud + kamery w viewportcie 3D). Inspiracja workflow [OpenSfM](https://github.com/mapillary/OpenSfM) / [COLMAP](https://github.com/colmap/colmap) / [ODM](https://github.com/OpenDroneMap/ODM) — implementacja własna C#. GCP, dense/orto/DSM/DTM i QA → późniejsze `0.4.x`.

## Operaty techniczne (0.5.x)

Moduł **Operaty** (`0.5.0`): składanie dokumentacji technicznej z wyników Obliczeń / Rysowania / Analiz — szablony (osnowa, mapa, inwentaryzacja, fotogrametria), spis treści, wstawki protokołów G-7, tabele działek, załączniki, status obiegu i historia wersji w archiwum `.prj`. Eksport **PDF / DOCX / RTF**.

Ośrodki **PODGiK**: katalog lokalny (listy dokumentów, zakresy 1/2/4, paczka ZIP). Od **0.8.9**: opcjonalne **live pobieranie** materiałów z WWW ośrodka (publiczne linki / bezpłatne pozycje katalogu — bez omijania e-usług i paywalli).

## Usługi sieciowe GUGiK / WFS (0.5.1+)

W **Rysowaniu**: katalog wbudowanych usług Geoportal (WMS/WMTS/WFS), klient **WFS** (GetCapabilities / GetFeature → warstwy wektorowe), cache i limit zapytań, opcjonalny klucz API w ustawieniach, kontrola schematów/endpointów, eksport GML/GeoJSON. Inspiracja przeglądarki warstw [QGIS](https://github.com/qgis/QGIS).

## Modelowanie 3D (0.6.x)

Moduł **Modelowanie 3D**: budowa **TIN** z chmury / punktów Obliczeń / DEM, opcjonalne breaklines z mapy, decimate, przekroje, objętości między powierzchniami, eksport OBJ/PLY oraz CSV/DXF przekrojów, zapis w archiwum `.prj`. TIN z chmury, punktów albo DEM. Inspiracja TIN: [QGIS](https://github.com/qgis/QGIS) / [ODM](https://github.com/OpenDroneMap/ODM).

Od **0.6.1**: **Monitoring epok** — rejestr pomiarów w czasie, wyrównanie chmur, mapa ΔH, raport PK, przekrój różnicowy, protokół i CSV (`tools/MonitoringSmoke`).

## Wymiana branżowa (0.7.0)

**Rysowanie → Wymiana branżowa**: **LandXML** lite (punkty, działki, osie, TIN), **IFC-lite** (IfcSite/Building/CartesianPoint), **CityJSON** LOD0-1, **TMX** (`.tmx` + pikiety TXT; detekcja `.kcd`). Subsety zgodne z workflow drogowym/kolejowym/budowlanym. Smoke: `tools/ExchangeSmoke`.

## Automatyzacja workflow (0.7.1)

**Operaty → Automatyzacja**: szablony kroków na whiteliście (import punktów, TIN, przekrój, PDF operatu, tabela działek, demo epok MLS). Eksport/import JSON. CLI: `dotnet run --project tools/WorkflowSmoke -- --workflow=plik.json`.

## Historia wydań

Poniżej historia od pierwszego publicznego wydania GitHub **v0.0.11** do bieżącej linii (**0.8.37**). Pełne wpisy techniczne: [`Changelog.txt`](Changelog.txt). Artefakty: [Releases](https://github.com/kamil05-ship-it/GeoAPP/releases) — najnowsze: [v0.8.12](https://github.com/kamil05-ship-it/GeoAPP/releases/tag/v0.8.12).

**★ Release** = osobny tag i paczki na GitHub Releases. Wersje bez artefaktu też są opisane (z Changelogu). Seria overnight Analizy/CAD `0.7.26`–`0.7.76` oraz polish overnight `0.8.3`–`0.8.6` są skondensowane — szczegóły fal w Changelogu.

### 0.8.84
- Livox Mid-360 / Mandeye sensor profile: 200 000 pts/s, 10 Hz frames, IMU 200 Hz (5 ms); synthetic Mandeye IMU uses that step; XY 0.3–70 m filter unchanged; other Livox heads later; not Mandeye PASS
### 0.8.83
- Hybrid LIO: densify halves keep the same-frame pose; a new frame is seeded with the previous frame step; when a corridor slide does not change map overlap, the prediction stays; dense room ★+PoseGraphBatch stays near 36 m; deskew stamps unchanged; not Mandeye PASS
### 0.8.82
- Hybrid LIO: IMU predicts the world pose, scan-to-map matching updates that pose, unmatched points are dropped; CV copy, slide clamp and 4 m step clamp are off the IMU walk; loop close stays after odometry on a real return; deskew stamps unchanged; not 0193 PASS
### 0.8.81
- Hybrid LIO: one world frame for prediction, ICP and the map; weak-|T| translation comes from the map match; ★ close and polish only on a real return; deskew stamps unchanged; not 0193 PASS
### 0.8.80
- Hybrid LIO: scan-to-map uses the absolute predicted pose; weak-IMU gyro yaw is kept through corners; a pitch/roll mismatch no longer keeps a corridor slide, so path length and XY follow the walk indoors and outdoors; IMU pitch/roll lock unchanged; deskew stamps unchanged; not 0193 PASS
### 0.8.79
- Hybrid LIO: IMU accel pitch/roll indoor and outdoor (not a flat-floor / PlanarMotionIcp freeze); reject ICP attitude that disagrees with IMU; deskew stamps unchanged; not 0193 PASS
### 0.8.78
- Hybrid ICP: fix 6-DOF point-to-plane pitch Jacobian; reject refine that reverses the IMU step; HillclimbSmoke B3 poseRMSE below B2h; not 0193 PASS
### 0.8.77
- RAW×MRP remesh: IMU-dense translation from accel (MRP-anchored ends); pose-time log uniform vs CSV; intensity cut off after deskew; drop gps_time==0; synthetic CI; not 0193 PASS
### 0.8.76
- Publication checklist [kod+syntetyka]: MLS/SLAM/LIO/vehicle/UAS/ALS/rail/hydro/TLS/photogrammetry QA, synthetic CI; not 0193 PASS
### 0.8.75
- PC measurement hooks: `--extract-stamps`, `--measure-0193-primary`, `--gate-0193-remesh` (PENDING_VISUAL, never auto PASS); PreferRawMrpRemesh ON
### 0.8.74
- RAW×MRP remesh: cut primaries by point time onto consecutive MRP pose intervals (not half a file); PreferRawMrpRemesh ON
### 0.8.73
- RAW×MRP remesh: Madgwick 6DoF AHRS IMU-dense deskew, hard |Δt|≤0.01 drop unmatched, SLERP First→Next fallback, A/B with IMU; PreferRawMrpRemesh ON
### 0.8.72
- RAW×MRP remesh: stempel sesji sync (lidar seconds + IMU ns/1e9, clip IMU to primary); native |Δt|≤0.01; PreferRawMrpRemesh ON
### 0.8.71
- RAW×MRP remesh: czas sesji sync (IMU remap + uniform point timestamps) so |Δt|≤0.01 deskew fires; PreferRawMrpRemesh ON
### 0.8.70
- RAW×MRP remesh: IMU sesji-dense intermediate traj + |Δt|≤0.01s point→pose (rigid submap); PreferRawMrpRemesh ON
### 0.8.69
- RAW×MRP remesh: First→Next dense-CT (T_ref⁻¹·T(u)·p, no mid-halfScale / no ×motion grid); PreferRawMrpRemesh ON
### 0.8.68
- RAW×MRP remesh: force valid forward dense-CT over rigid on A/B (fix 0193 rigidThin deskew 0); PreferRawMrpRemesh ON
### 0.8.67
- RAW×MRP remesh: prefer dense-CT over rigid on near-tie A/B + soft locked apply + rigidThin clean; PreferRawMrpRemesh ON
### 0.8.66
- RAW×MRP remesh: fix A/B scan_lio matching (world-frame overlap + shift + reject invalid inverse/rigid); PreferRawMrpRemesh ON
### 0.8.65
- RAW×MRP remesh: A/B lock deskew vs referencja scan_lio (time/SE(3)/scale); no blind ×motion; PreferRawMrpRemesh ON
### 0.8.64
- RAW×MRP remesh: dense-CT×1.25 under-deskew fix + no IMU mix + radial ghost collapse; PreferRawMrpRemesh ON
### 0.8.63
- RAW×MRP remesh: dense-CT deskew ON (drop XY-RMS veto) + mid-fuse ghosts + arc-guard |Δp| + stronger dedupe; PreferRawMrpRemesh ON
### 0.8.62
- RAW×MRP remesh batch: dense-CT deskew + polarity A/B + rigid/IMU fallback + full-file stride + spray-after; PreferRawMrpRemesh ON
### 0.8.61
- RAW×MRP remesh: mid-centered half-step deskew (fix 0.8.60 uncentered mid→next arcs) + SE(3); polarity Mid^{-1}·T(u)·p; PreferRawMrpRemesh ON
### 0.8.60
- RAW×MRP remesh: one-step deskew mid→next + SE(3) lerp (fix 0.8.59 mid±N sweep arcs); PreferRawMrpRemesh ON
### 0.8.59
- RAW×MRP remesh: reliable deskew→mid (jump≤45, ensure time, densify→1:1); PreferRawMrpRemesh ON
### 0.8.58
- RAW×MRP remesh: 1:1 MRP coalesce + deskew→mid (no CT smear / no shared mid ghosts); spray+sparseXY; PreferRawMrpRemesh ON
### 0.8.57
- RAW×MRP remesh: same raw×MRP → rigid-first exact mid stack (buildings on themselves) + sparse-XY crisp; MaxPts 200k / N-split ≤4; PreferRawMrpRemesh ON
### 0.8.56
- RAW×MRP remesh: per-primary spray clean + always coarse dedupe; stronger short-arc CT; MaxPts 180k / N-split ≤5; PreferRawMrpRemesh ON
### 0.8.55
- RAW×MRP remesh: CT-first own-arc (drop approx yaw deskew smear); keep MaxPts 120k / N-split ≤6 / fast clean; PreferRawMrpRemesh ON
### 0.8.54
- RAW×MRP remesh: PC-gateable — MaxPts 120k/frame, N-split ≤6, fast clean (no radiusOR hang); PreferRawMrpRemesh ON; whole cloud
### 0.8.53
- RAW×MRP remesh: per-primary hybrid (short-arc deskew+rigid / long-arc CT); N-split ceil; global clean; PreferRawMrpRemesh ON
### 0.8.52
- RAW×MRP remesh: dense-rigid+deskew when nPri≈nMrp (korytarz), else CT; N-split ≤32; global clean; PreferRawMrpRemesh ON
### 0.8.51
- RAW×MRP remesh: global sharpness (whole cloud) — denser N-split (≤16) + short-arc rigid + global SOR/OR/dedupe; PreferRawMrpRemesh ON
### 0.8.50
- RAW×MRP remesh: MRP-matched N-split + full-density load + wall-band thin; no soft-stitch; PreferRawMrpRemesh ON; traj=MRP
### 0.8.49
- RAW×MRP remesh sharpness: CT own-arc MRP deskew (no p−1→p+1 smear) + EveryNth→1 / MaxPts≥200k + tighter SOR/OR; PreferRawMrpRemesh default ON; traj=MRP
### 0.8.48
- RAW×MRP remesh: CT-unified cloud (neighbour pose-span + stitch/SOR) — continuous product, not mid-pose islands; traj=MRP; denser load; no scan_lio compose
### 0.8.47
- GEO-241: Składaj UI — LIO/SLAM katalog + ★ RAW×MRP (default ON = 0.8.46 remesh); OFF / survey·LI0 / Probe→best → wybrany LIO+SLAM
### 0.8.46
- Składaj RAW: gdy `session_poses.mrp` — remesh lidar×MRP (CT deskew; traj=MRP); Hybrid LIO gdy brak MRP; bez auto scan_lio compose
- Dense pose-lock 0.8.45 OFF (PC site-XY collapse); PC re-gate after merge
### 0.8.37
- Składaj RAW (lidar+IMU) → Hybrid LIO ≈ sesja lio_result shape; bez auto compose scan_lio×MRP (sesja button = explicit)
- Hybrid★ CT-split + denser windows; XY 0.3–70; deskew mid-frame; AI traj-contacts on raw
### 0.8.36
- sesja assemble: exact R|t (no Euler loss), AI traj-contacts/near-miss + „AI wszystko”, parallel LAZ; kernels ≠ LAZ decode
### 0.8.35
- Składaj: sesja `session_poses.mrp`+`scan_lio_*` (explicit); Intensywność szarość→biały; Widok Bud+auta

### 0.8.34
- Survey close pre-merge (MRP pull+★) → remesh LAZ na tych pozach; bez cross-track

### 0.8.33
- Cloud↔traj bound: eksportowana traj = pozy merge LAZ; MRP = exact `session_poses.mrp` (nie `Nsession_poses`)

### 0.8.32
- Traj gap/Y po rigid sesja: survey close tylko po merge LAZ (sesja arc-pull + ★ pin); chmura bez morph (1 poza/klatka)

### 0.8.31
- Składaj: unified cloud — 1 poza / plik lidar (densify tylko odometria); MRP soft-align = rigid Umeyama + scale (bez cross-track morph / per-pose pull)

### 0.8.30
- Składaj MLS anti-blob: LC return-to-start tylko w ostatniej ćwiartce; szerszy LooksFolded; CV seed + IMU maxT 12 m; weak-IMU nie frezuje ICP (SoftImuFallback / ICP→CV)

### 0.8.29
- MLS Manual A/B: podgląd dwóch pozycji lidar + translate/yaw (4-DOF) / 6-DOF + Snap ICP → T_AB hard edge przy Składaj

### 0.8.28
- Import continuousScanning: surowe LAZ bez auto-LIO (Przetwórz/Składaj na żądanie); kolejność klatek numeryczna; IMU↔lidar tylko po indeksie; filtr drgań |ω|

### 0.8.27
- Składaj: MaxFrames=0 (wszystkie) — stary cap 200 ucinał trasę; ★ pin Off gdy ucięte; IMU seed sanitize + anti-fold LC

### 0.8.26
- Natywne kernelle przestrzenne (Rust `geoapp_kernels`) za `GEOAPP_NATIVE_KERNELS`

### 0.8.25
- IMU CSV auto-detect sesja `gx gy gz ax ay az` vs ax-first (col6≈g jako gz → zwijanie)

### 0.8.24
- MLS closed-loop: ICP first↔last + rozkład luki + pin; LC nie odrzuca residuali ~0.5 m; ICP̄odom ≠ first↔last
- Znane XYH = Georef po składaniu (nie seed odometrii/IMU)

### 0.8.23
- ETA na wszystkie joby: `JobEtaManual` (parametry) + blend wall-clock; składanie/SLAM bez capu 85% bez ETA (global refine co pozę)
- Drony + Modelowanie 3D: pasek z ETA (align/dense/TIN…)

### 0.8.22
- Skanery Przetwórz po Składaj: Ponów z lidar+IMU (nie MLS world-refine → FAIL→Składaj); Probe→best na klatkach continuous
- MLS Closed-loop Off/Auto/★ CharacteristicPoint (domyślnie ON): zamknięcie na pkt charakterystycznym / osnowie

### 0.8.21
- Skanery Przetwórz (Hybrid★ / sesja* / Survey*): RMSE Inf nie w UI; zepsuty refine nie warpuje mapy; po Składaj FAIL → zostaw assemble

### 0.8.20
- Paczki Release: w korzeniu tylko launcher `GeoAPP(.exe)` + `README-URUCHOM.txt`; runtime w `bin/` (`packaging/GeoAPP.Launcher` + `arrange-release-layout.sh`)

### 0.8.19
- Export LAZ czyści temp (`geoapp_assemble`, traj CSV); ICP bez matchy → Inf RMSE (koniec fałszywych LC); continuousScanning → ★ Hybrid
- IMU angle gate auto ON @ **20°** (odrzut ICP gdy kąt vs seed IMU > N); guzik **Ponów** na ostatni folder; clamp kroku + LC jump reject

### 0.8.18
- Skanery: `imu*.csv` continuousScanning nie jest importowane jako chmura XYZ (timestamp → bbox ~1e12 m → pusty Fit)
- Zaznaczenie lidar+IMU → (wówczas) auto Składaj raw — od **0.8.28** import jest surowy, LIO dopiero Przetwórz/Składaj; Fit/SetCloud z robust bounds; Assemble czyści IsBusy

### 0.8.17
- Rysowanie GML: **kategorie → przyciski obiektów** (bez ComboBox); Enter/PPM → zapis + atrybuty; edycja = modyfikacja GML (U)

### 0.8.16 ★ Release
- Panele statusu: **CollapsibleSidePanel** (scroll + zwijanie); wstążki modułów w kategoriach (ToggleButton)

### 0.8.15
- Skanery: auto-detekcja skanera 3D + dobór LIO/SLAM; opcjonalnie **Probe→best** (podzbiór → mean ICP RMSE → pełne skany); makro E2E opt-in (+ klasyfikacja osobnym checkboxem)

### 0.8.14
- Skanery: metoda **Tylko pojazdy** (ASPRS 19) + trening `--vehicle-only-train` na CAR_*

### 0.8.13 ★ Release

- **TreesOnly lokalny GT**: `FDriveSmoke --tree-only-train` (bobcat + CAR) → `%LocalAppData%/GeoAPP/UserClassificationModels/trees-only-v1`
- Class-biased LAS load (ASPRS 4/5), checkerboard holdout; UI auto-wczytuje `trees-only-v1`

### 0.8.12 ★ Release

- Skanery: TreesOnly, denoise×3, widoczność klas, progress+ETA, reclaim pojazd↔zieleń
- Trening: `--train-trees-only --labeled-dir`; smoke `--trees-only-smoke` / `--denoise-smoke`

### 0.8.11

- **Analizy przestrzenne UI**: wstążka Overnight nie zjada już mapy (MaxHeight + scroll parametrów); canvas z powrotem widoczny
- Smoke: `AnalizyUiSmoke` sprawdza wysokość `MapCanvas`

### 0.8.10 ★ Release

- **Analizy przestrzenne**: naprawa crashu przy otwarciu modułu / projektu — [Avalonia](https://github.com/AvaloniaUI/Avalonia) nie parsuje `1e6` w `NumericUpDown` (`FormatException`)
- Smoke: `AnalysisSmoke` regresja AXAML + `tools/AnalizyUiSmoke` (headless)
- Wydanie GitHub v0.8.10 (win-x64 / win-arm64 / linux-x64)

### 0.8.9 ★ Release

- CAD→GML: konfigurowalne **fragmenty/keywords** nazw warstw (DROG, KRAW, CHOD, BUD, …) + fuzzy; plik `cad-gml-keywords.json`
- UI Rysowanie: **Keywords…** + nadal ręczny review / preset mapowania
- Export DXF: szafury → prawdziwy **HATCH**; import HATCH z gęstszym samplingiem łuk/elipsa/spline
- Operaty: **live PODGiK** (GET WWW ośrodka, publiczne linki / bezpłatne pozycje katalogu)
- Wydanie GitHub v0.8.9 (win-x64 / win-arm64 / linux-x64)

### 0.8.8 ★ Release

- CAD→GML (ośrodek): DWG/DXF → heurystyki warstw + UI review + presety
- Paczka ośrodka po zatwierdzeniu: import do Rysowania z tagami GML + DXF/GML/CSV/manifest
- Import **HATCH** z CAD jako szafury („Import tylko szafur”)
- Wydanie GitHub v0.8.8

### 0.8.7 ★ Release

- **Szafury** (kreskowanie): rysuj / wzór / kształt (uchwyty); canvas + SVG + GeoJSON
- **Automatyczna mapa z projektu**: DXF + paczka ośrodka + GeoJSON/SHP/SVG; wybór ośrodka PODGiK
- Wydanie GitHub v0.8.7

### 0.8.6 ★ Release

- Klasyfikacja urban hillclimb: Hybrid★ / Eigen* macroF1 ~92% na synth GT (bez regresji RF)
- Specjaliści one-class: F1+ ≥ 90%; LinearFencePass / thinFenceNearFacade
- Serial overnight po 0.8.3 (scan) / 0.8.4 (drony) / 0.8.5 (makra)
- Wydanie GitHub v0.8.6

### 0.8.5 ★ Release

- Makra 1-klik (whitelist) w Operaty / Modelowanie / Drony / Skanery + Shared smoke
- ObjectLib detect v3 + szachownica / Zhang-lite; ~21 built-in macros
- Wydanie GitHub v0.8.5

### 0.8.4 ★ Release

- Drony polish: ortofoto z reprojekcją zdjęć, RANSAC/cross-strip align, Brown–Conrady, dense/QA/plan lotu
- Wydanie GitHub v0.8.4

### 0.8.3 ★ Release

- Skanery / rejestracja polish: trimmed ICP + Huber, piramida, loop closure, georef GCP/GPS, TLS/ALS/MLS
- HillclimbSmoke rozszerzony (traj / GCP / GPS / loop / epoki)
- Wydanie GitHub v0.8.3

### 0.8.2

- README GitHub: sekcja **Historia wydań** — czytelne opisy PL od pierwszego publicznego release **v0.0.11**
- Źródła: `Changelog.txt` + tagi/releases GitHub; ★ Release = artefakt na Releases; overnight 0.7.26–0.7.76 skondensowane
- Uzupełnienie opisu 0.7.89 (ObjectLib 76 / tory–stal–podesty) pod dokumentację publiczną
- Tag `v0.8.2` (workflow `release.yml`); O programie czyta Changelog

### 0.8.1 ★ Release

- O programie / Changelog: rozbudowane opisy użytkowe (PL) dla każdego publicznego wydania GitHub — od v0.0.11 do v0.8.0
- Uzupełniono linię 0.6.x (Modelowanie 3D, Monitoring epok) oraz wczesne 0.7.0–0.7.2 (wymiana branżowa, workflow, GPU/audyt)
- Oznaczone numery pominięte w bumpach (0.7.4, 0.7.21, 0.7.24, 0.7.86); historia ułożona malejąco semver
- About czyta pełny Changelog (nagłówki wszystkich wersji) + wersja z assembly; 0.0.1–0.0.10 opisane jako pre-release przed v0.0.11
- Wersja 0.8.1

### 0.8.0 ★ Release

- Pierwsza linia polish/platforma (tor 0.8): natywne Windows ARM64 (Snapdragon X Elite / Plus i pokrewne) obok win-x64 i linux-x64
- Wydanie GitHub: paczka `GeoAPP-win-arm64.zip` razem z win-x64 oraz linux-x64 (cross-publish z runners Windows)
- GPU: tryb Natywny (OpenCL) preferuje Adreno / Qualcomm na Snapdragon; Emulacja DX12/WARP bez zmiany układu ustawień
- Viewport 2D/3D: [Avalonia](https://github.com/AvaloniaUI/Avalonia) ANGLE/EGL na iGPU Adreno; przy braku sterownika — soft-fallback z czytelnym komunikatem
- [GDAL](https://github.com/OSGeo/gdal) na win-arm64: soft-fallback (native MaxRev jest win-x64); GIS ciężki na Prism / x64 — opis w About i Ustawieniach
- About / Ustawienia: opis platformy Snapdragon ARM64 + iGPU; `PlatformCapabilities` + `GdalRuntime`
- Dla użytkownika: instalacja na laptopach ARM64 bez emulacji x64; ten sam workflow mapy/chmury z limitem [GDAL](https://github.com/OSGeo/gdal) native

### 0.7.95 ★ Release

- Obliczenia → Niwelacja: pełny zestaw metod z realnymi kalkulacjami (nie tylko opisy / placeholdery)
- Geometryczna: ciąg BS/FS, w przód, ze środka, techniczna (f_dop), precyzyjna tam–powrót, powierzchniowa — protokół i domknięcie
- Pozostałe metody w ribbonie „Metody niwelacji”: trygonometryczna, hydrostatyczna, barometryczna, satelitarna/GNSS (EVRF/KRON), laserowa, fotogrametryczna/DSM–DTM, wzajemna / przez przeszkodę / rzekę, różnicowa
- Osnowa: sieć niwelacyjna MNW bez zmiany wejścia + diagnostyka błędów (grube na czerwono, systematyczne na żółto)
- Diagnostyka: domknięcie, skoki ΔH, Baarda/3σ, m₀, nierównowaga ramion, dryf poprawek — heurystyki w protokole
- Smoke CalcSmoke pokrywa metody i diagnostykę; wydanie GitHub v0.7.95

### 0.7.94 ★ Release

- Geoportale / ewidencja: e-KW przy wydrukach działek (workflow GML obszaru zgłoszenia → lista działek z KW)
- Wydruk listy działek: ciągły lub stronami (PDF) z kolumną KW i stanem prawnym
- Przycisk e-KW obok numeru KW tylko gdy jest podstawa/KW; ukryty przy nieuregulowanym stanie prawnym
- Oficjalne widoki e-KW: stan aktualny, stan zupełny, „aktualny — dotychczasowa postać”
- Otwarcie oficjalnej przeglądarki e-KW (CAPTCHA użytkownika); karta sesji + zapis PDF — bez scrapingu treści KW
- Rysowanie: skróty wydruk działek / e-KW przy polu nr działki; GML/WFS mapuje `numerKW` → DrawingParcel
- Wydanie GitHub v0.7.94; GeoportalSmoke: GML KW, unreg, PDF ciągły/strony, sesja e-KW

### 0.7.93

- Specjaliści one-class (klasa vs rest) dla urban: grunt, pojazd, niska roślinność, drzewa, budynek, chodnik, płot
- Każdy ekspert RF binarny + próg soft-score; F1+ ≥ 90% na syntetycznym urban GT (holdout seed=99)
- API: SpecialistClassification.ClassifyOne / ClassifyEnsemble; metoda UI „Specjaliści one-class”
- Open-weights: models/classification/specialists/geoapp-spec-*-v1; GenSpecialistModels; FDriveSmoke --specialist-cls-f1
- Bez regresji multi-class (Hybrid★ / urban-v2 / TrainedModel); izolacja od CRS/ObjectLib/rejestracji
- Wersja 0.7.93

### 0.7.92

- Hillclimb 2×3 (klasyfikacja / auto-rejestracja / GCP): zmierz→dźwignia→ponowny pomiar
- A) RF: balanced bootstrap + soft voting (macroF1 ↑, F1 vehicle 0→≈37% na synth imbalanced)
- B) Trajektoria: multi-scale ICP + gęstsze okna ½ (poseRMSE ↓, |ΔL| ↓)
- C) GCP: Huber IRLS + RANSAC (checkRMSE z ≈1.28 m → ≈0 na noisy GCP)
- tools/HillclimbSmoke + HillclimbBenchmarks; MacroF1 w eval; Umeyama FitRobust; AssembleFromFrames
- Wersja 0.7.92 (po 0.7.89–0.7.91 równoległych workerów CRS/classify/ObjectLib)

### 0.7.91

- Klasyfikacja urban F1: Hybrid★/Eigen* — grunt, chodnik, pojazd, płot, roślinność, drzewa, budynek (+ ASPRS Sidewalk/Fence w palecie)
- EvaluateAgainstLabels + scena syntetyczna; open-weights `geoapp-mls-urban-v2`; FDriveSmoke `--urban-cls-f1`
- Georef: mean/max residua + quality note + raport transform; udokumentowane luki CRS/EPSG i GPS→GCP
- UI Skanery: podpisy urban F1 / Georef residua; izolacja od torów CRS / modelowanie / rejestracja
- Wersja 0.7.91 (uniknięcie kolizji z #145=0.7.89 / #146=0.7.90)

### 0.7.90

- Obliczenia: autowykrycie CRS / strefy PL-2000 (PUWG) z X/Y; ostrzeżenie przy złej strefie + „Zastosuj sugerowaną strefę”
- UI: zmiana strefy/układu z przeliczeniem X/Y (istniejący dialog CRS dopracowany) + przeliczanie wysokości H (EVRF2007 ↔ KRON86 ↔ elipsoidalna)
- Import punktów: Wykryj układ, źródłowy/docelowy układ wysokości, checkbox „Przelicz H”; podpowiedzi strefy 2000
- Serwisy: CrsAutoDetectService, HeightSystemConversionService ([PROJ](https://github.com/OSGeo/PROJ) gdy dostępny, inaczej aproksymacja PL); CalcSmoke 6b

### 0.7.89

- ObjectLib: przeuczenie/ulepszenie autowykrywania (PCA płaszczyzn, residual RMS, linearity) + detekcja/automodel **torów** (gauge ~1435 mm / ASPRS Rail), **elementów stalowych** (belki/profile + intensywność) i **podestów estradowych** (deck + nogi)
- Katalog ObjectLib **76** narzędzi (70→76); szablony tor/stal/podest; batch typów obejmuje nowe kategorie
- ModelingSmoke 76/76 + sceny syntetyczne track/steel/platform; bez regresji wcześniejszego ObjectLib 70
- Dla BIM-lite: szybsze rozpoznanie torów/stali/podestów z chmury; wydanie w linii 0.7.x (bez osobnego GitHub Release)

### 0.7.88 ★ Release

- Skanery: toolkit chmury 30 narzędzi — SOR/radius/voxel/crop, RANSAC grunt+fasada, normals→RGB, pose-graph lite, IMU LIO lite, denoise×4 (okna/Z max/Z min/obiekt-NMPT-buffer), raporty gęstości/PCA
- Klasyfikacja: widoczność klas, progress+ETA, TreesOnly (tylko drzewa), reclaim pojazd↔zieleń
- Drony: toolkit fotogrametrii 24 narzędzi — GSD/photo, hull footprintów, scale-bar 2×GCP, eksport kamer, ΔDSM 2 naloty, cutlines, MS batch, wykresy kalibracji
- UI PL: Combo + ▶ Toolkit / Smoke w Skanery i Drony; checklisty Etap L (scan) oraz Etap L (drony)
- Domknięcie kandydatów: globalny pose-graph lite + IMU prior LIO lite (nie pełny pose-graph / LI0)
- Dla użytkownika: jeden katalog narzędzi „na co dzień” w chmurze i nalocie; wydanie GitHub v0.7.88

### 0.7.87

- Modelowanie 3D: **ObjectLib 70** — biblioteki obiektów (szablony ścian/dachów/rur/terenu/słupów…), BIM semantyczny + IFC-lite import/export, autowykrywanie z chmury/TIN, automatyczne modelowanie wg rodzaju obiektu
- Archiwum `modeling/object-lib.json`; UI panel + smoke 70/70 w ModelingSmoke
- ElementAutoDetector (płaszczyzny/cylindry/ASPRS/breaklines) + commit→BIM + raport provenance

### 0.7.86

- Numer wersji pominięty (po 0.7.85 Panel wykonawcy od razu 0.7.87 — ObjectLib 70)
- Brak osobnego tagu/release GitHub dla 0.7.86

### 0.7.85 ★ Release

- Geoportale: główna ścieżka to Panel obsługi wykonawcy robót — lokalny rejestr (lista/filtr/statusy), Portal Geodety, paczka zgłoszenia zmiany obszaru, materiały, wskazówka ΔGML
- WMS/WMTS jako podkład mapowy (sekcja drugorzędna); bez udawanego REST-u zgłoszeń
- Dane w `WykonawcaRobotyStore` (%LocalAppData% / projekt_data); etykieta menu „Geoportale · Roboty”
- Dla geodety wykonawcy: jeden panel od rejestru roboty do paczki i podkładu; wydanie GitHub v0.7.85

### 0.7.84

- Geoportale: ścieżka główna **WMS/WMTS** (GetCapabilities → lista warstw → dodaj do Rysowania); WFS tylko do GML + hook ΔGML
- **Portal Geodety** (WebEWID/iKonto/GEOPOZ): katalog realnych URL, probe, otwarcie w przeglądarce, paczka pól+WKT+checklista pod zgłoszenia — **bez fikcyjnego REST** i bez udawania, że WMS składa zgłoszenia
- Operaty/materiały: instrukcja + Portal Geodety (nie stub „API”); rzadkie własne API zostawione jako pole zaawansowane
- DrawingWmsService / DrawingWmtsService: ParseCapabilities; GeoportalSmoke 0.7.84; dokumentacja luk auth/sesji

### 0.7.83

- Nowy moduł **Geoportale** — katalog geoportali powiatowych (wbudowany + użytkownika), Połącz/Discover (WFS/WMS)
- **Tryb chroniony** per powiat: sesja + poświadczenia lokalne (login/API key w appsettings, bez hardcode)
- Akcje: pobranie **GML** (WFS live / stub) z hookiem pod GML różnicowy; **operaty** i **zgłoszenie zmiany obszaru** (LIVE gdy API, inaczej jasny STUB)
- UI PL w stylu Operaty/Usługi; GeoportalSmoke; indeks modułu projektu 0–7

### 0.7.82

- Wymiana branżowa: Import / Eksport TMX — paczka `.tmx` (punkty, warstwy, obiekty, działki) + pikiety TXT/CSV (Nr X Y H Kod; przecinek PL)
- Detekcja natywnego `.kcd` (bez parsowania — format zamknięty) z komunikatem o eksporcie TXT/DXF/TMX z TMX
- UI: przyciski TMX na wstążce Wymiana branżowa + panel boczny; smoke tools/ExchangeSmoke

### 0.7.81 ★ Release

- Rysowanie: GML różnicowe (BDOT/GESUT/EGiB) — import scalający nowe/zmienione/usunięte/konflikty oraz eksport I/U/D
- Cykl życia GUGiK: startObiekt / startWersjaObiekt / koniecObiekt / koniecWersjaObiekt; śledzenie przy rysowaniu, przesuwaniu i usuwaniu
- UI: ΔGML↓ / ΔGML↑ obok zwykłego GML; panel „GML różnicowe” (status, konflikt lokalny, ustaw bazę)
- Zwykły pełny import/eksport GML bez zmiany zachowania; DrawingSmoke: round-trip pełny + różnicowy oraz ODGiK-like XML
- Dla ODGiK/PODGiK: różnicówka zamiast ciągłego „cała baza”; wydanie GitHub v0.7.81

### 0.7.80

- Obliczenia → Osnowa: **Analiza dokładnościowa** — elipsy/mP z Qxx (MNW), poziom ufności 68%/95%/99%, dokładność względna par punktów, wzory klasyczne + protokół
- Obliczenia → Osnowa: **Analiza statystyczna** — residua (RMS/σ/skośność/kurtoza), outliery 3σ / τ Pope / Baarda, χ² jednostki wagowej, test F modeli, Jarque–Bera
- MNW: diagnostyka Qvv (data snooping) bez zmiany rdzenia Adjust; CalcSmoke: syntetyczne znane odpowiedzi

### 0.7.79

- Obliczenia → Wcięcia: **Wcięcie przestrzenne** (3D) — punkt X/Y/H z kierunków + zenitów ± skośnych; MNW m₀/residua; tryb stanowisko 3D
- Obliczenia → Wcięcia: **Fotogrametryczne wcięcie przestrzenne** — przecięcie ≥2 wiązek EO/IO (ωφκ, f, PP; opc. Brown–Conrady); RMS⊥ / m₀
- CalcSmoke: syntetyczne exact + nadliczbowe z szumem dla obu modułów

### 0.7.78

- Klasyfikacja: RF z głębokimi drzewami (MaxDepth, domyślnie 6) zamiast samych stumpów — wyższa accuracy
- Auto keepCreated: CAR referencja klas (klasa 0 tło + 19 pojazd) nie traci tła przy „Pomiń 0/1”
- Trening multi-chmura + metryki F1 per klasa; ASPRS Vehicle(19) w palecie
- FDriveSmoke --overnight-train na F: Politechnika → biblioteka %LocalAppData%/GeoAPP/UserClassificationModels
- UI Skanery: suwak Głęb. drzew; zapis modeli użytkownika z depth w podsumowaniu

### 0.7.77

- SLAM Pose-graph + GNSS-aware: soft-pull do żywego śladu GPS (NMEA/GPX/CSV z 0.7.17) — ENU → Umeyama → LIO
- Wiring: Skanery „Przetwórz” + continuous assemble przekazują ślad gdy wybrano PG+GNSS* (≥3 próbki)
- Fallback etykiet gps/gnss/rtk bez zmian; inspiracja hd_mapper (źródło FOSS)
- Smoke: Phase1Cycles --deskew-stamp-tests (syntetyczne pozy + znaczniki czasu, bez F:); --pc-measure-hooks-tests (syntetyczne stemple + bramka 0193, bez F:); --lio-slam-catalog sprawdza konsumpcję syntetycznego GPS

### 0.7.76 → 0.7.26 — overnight Analizy + Modelowanie CAD

Seria nocnych fal narzędzi analizy (Analizy) oraz CAD (Modelowanie 3D): „Fale” A→BA z UI PL i smoke (`AnalysisSmoke` OVERNIGHT, `ModelingSmoke` CAD). Katalog CAD rósł od ~28 do **224** narzędzi. Pełne bullet’y per patch: `Changelog.txt`.

- **0.7.76** — Analizy overnight Fala BA: BBox inset ring, Filter text equals, Contract to max corner, Last-char labels
- **0.7.50** — Analizy overnight Fala AA: Arrow heads, Filter ObjectCode, Flip Y, Bounding circles
- **0.7.40** — Analizy overnight Fala Q: Filter empty, Edge length labels, Translate vertices along, Pairwise distances
- **0.7.26** — Analizy overnight Fala C (analizy): Densify by count, Rectangularize (AABB), Delete holes, Keep N largest, Sample raster batch
- …oraz pozostałe patche `0.7.26`…`0.7.76` (patrz Changelog)

### 0.7.25

- Modelowanie CAD overnight (20 narzędzi ≠ AsBuilt/ExtraCad): Fence CLIP/COPY, Fillet/Chamfer, BREAK, ARRAY polar/path
- Konstrukcja ⊥/∥, BOX/CYLINDER/CONE, rura z osi, stacje alignment, przekrój z osi, Spot N/E/H, ACS, DROP, symbologia level, STRETCH
- UI Modelowanie 3D (PL): CAD · Smoke MS + combo katalogu; archiwum modeling/cad-ms.json
- Smoke: ModelingSmoke CAD 20/20

### 0.7.24

- Numer wersji pominięty (po 0.7.23 Operaty PODGiK od razu 0.7.25 — CAD overnight)
- Brak osobnego tagu/release GitHub dla 0.7.24

### 0.7.23

- Operaty: wybór ośrodka PODGiK (powiat/miejski) + listy dokumentów do pobrania/zamówienia
- Helpery ewidencji PL: obręby, numery działek, powiat/gmina/jednostka, placeholdery KW/miejscowości
- Sprawozdanie: strona tytułowa + spis treści + miejsca pieczątek (SVG)
- Szkic tyczenia; mapa powykonawcza z szafurami (mapa-like lite w Rysowaniu)
- UI Operaty: Ośrodek · Ewidencja · Tytuł/TOC · Tyczenie · Powykon.+sz.; smoke rozszerzony

### 0.7.22

- Analizy overnight analizy: siatka heksagonalna, TRI (ruggedness), linie hub, podział liniami
- Affine (przesuń/obróć/skala), otoczka wypukła, min. okrąg opisany, poligon↔linie, skrzyżowania, granica, odwróć linie
- UI Analizy (PL): sekcja Overnight — Hex · TRI · Hub · SplitL · Aff · Conv · MCirc · P→L · L→P · L∩ · Bnd · Rev
- Smoke: AnalysisSmoke OVERNIGHT ANALIZY

### 0.7.21

- Numer wersji pominięty (po 0.7.20 fotogrametria gaps od razu 0.7.22 — overnight GIS)
- Brak osobnego tagu/release GitHub dla 0.7.21

### 0.7.20

- Drony — luki fotogrametria / fotogrametria (poza post-flight): depth maps quality report
- Ortho seamline / feather polish; scale bars + marker accuracy (RMSE)
- Gradual selection (reproj/track); filtr tie-pointów po track length
- Image quality filter (blur Laplacian + ekspozycja) z sugestią odrzuceń
- Survey report własny: TXT + PDF wielostronicowy
- UI Drony: Depth QA · Seam · Scale · Gradual · Img QA · Survey · Gaps; smoke PHOTO GAPS

### 0.7.19

- UI Skanery LIO/SLAM: szersze combo z ShortLabel, tooltip opisu, pasek z aktywnym zestawem + licznik katalogu
- Preset LI0* (+ Multi-session) obok ★ Zalecane i ◎ Survey; panel hint z IMU blend/damping/voxel + cytowanie FOSS
- Smoke: Phase1Cycles --lio-slam-catalog (bez zmian zachowania)

### 0.7.18

- MLS LIO/SLAM: dodatkowe algorytmy (katalog + continuousScanning) wg źródło FOSS
- LIO: Dense LIO*, Adaptive LIO*, coarse voxel LIO/voxel map*, P2P adaptive*, LI0*, Survey MLS (survey ≠ ★ Hybrid)
- SLAM: Multi-session sesja*, Survey pairwise refine, Pose-graph + GNSS-aware
- Profile: ImuBlend + MotionDamping; continuous assemble respektuje wybrany LIO/SLAM
- UI Skanery: preset ◎ Survey (obok ★ Zalecane); default nadal ★ Hybrid + Pose-graph+
- Źródła: https://github.com/MapsHD/HDMapping (LI0, pose-graph, multi_session, hd_mapper); benchmark LIO / SoftwareX 35 (2026) 102822
- Smoke: Phase1Cycles --lio-slam-catalog (syntetyczny corridor, bez F:)

### 0.7.17 ★ Release

- Trajektoria ↔ GPS: import śladu NMEA (RMC/GGA), GPX oraz CSV (czas + lat/lon/alt)
- Wyrównanie chmury MLS / skanera / drona do śladu GPS — auto lub ręczny Δt, skala czasu, pary czasowe albo po łuku
- Tryby Similarity (Umeyama) oraz Snap GPS; wynik wraca do trajektorii projektu / „Do mapy”
- UI Skanery + Drony (PL): GPS ślad · GPS align · Demo GPS · Auto Δt / Snap
- Typowy case: dojazd MLS/dron z NMEA/GPX i dociągnięcie trajektorii do GNSS; wydanie GitHub v0.7.17

### 0.7.16 ★ Release

- Wrap-up analiz P1: clash solid↔solid / cloud↔solid, kreator hałdy (stockpile), building pad cut–fill
- Contours z DSM + etykiety, atlas map z poligonów, mesh LOD, filtr gęstości; ortho color-balance lite; eksport sparse model lite
- Po złożeniu nalotu: pakiet produktów 1-klik — dense LOD, DSM, DTM/NMT, NMPT/CHM, TIN, mesh, orto, kontury, hillshade, slope/aspect, density, volume + manifest JSON
- Szachownica: detekcja auto + ręczne + Zhang-lite (f/cx/cy/k1); panel kalibracji kamery (EXIF/preset + JSON/YAML/XML/sidecar)
- UI: Analizy Stock/Pad/DSM↦C/Atlas; Drony Produkty · Cam.calib · Calib file; wydanie GitHub v0.7.16

### 0.7.15 ★ Release

- EKSPERYMENTALNE AI video→chmura: cue'y scene/surroundings (depth + semantic) do zagęszczania i stabilizacji kolorowej chmury z MP4/360
- Katalog publicznych presetów ONNX: Classical builtin · Depth Anything V2 Small · FCN-ResNet50 · DeepLabV3-MobileNetV2
- Pobieranie wag do cache lokalnego albo własny .onnx / .geoapp-v2c.json; OnnxRuntime in-process z fallbackiem classical
- Trening własnego modelu scene AI z oznaczonej chmury / klatek+masek; import wag ONNX
- UI Skanery obok Video→chmura (flaga eksperymentalna); wydanie GitHub v0.7.15

### 0.7.14

- Viewport Skanery / Modelowanie 3D: spektra koloru z polskimi etykietami — elewacja, intensywność, RGB, klasyfikacja, stanowisko, epoka, czas GPS, numer powrotu, kąt skanowania, gęstość lokalna, jednolity
- SoA: kanały station / epoch / return / scanAngle + gęstość (hash); LAS/LAZ ingest point source, return, scan angle; TLS/MLS tagują stanowisko/epokę przy składaniu
- RGB auto: ALS z orto/zdjęć nadir, TLS z panoramy 360°, MLS z 360/MP4 wzdłuż trajektorii (czas/poza); ręczne yaw/pitch/roll + filtr stacji
- EKSPERYMENTALNE: video/360 → kolorowa chmura (ray/depth-from-pose + OrbLite lite; jakość ≈ jakość poz)
- Smoke: FDriveSmoke --color-rgb

### 0.7.13

- Drony: detekcja kanałów multispektralnych (filename/preset) + indeksy NDVI/NDRE/GNDVI/SAVI/OSAVI/EVI/SR
- Drony: pipeline produktów LiDAR z payloadu (L1/L2/YellowScan/…) → DSM/DTM/TIN/mesh — osobno od TLS/MLS, reuse ALS/classify/TIN
- Drony: analizy strumieni lux / jakości powietrza (CSV/JSON: PM2.5/PM10/NO2/CO2, exceedance, hotspoty)
- Drony: kalibracja radiometryczna kamery vs sensor światła + panel refleksyjny (workflow łączony → gainy na stos MS)
- UI Drony: MS Indeksy · LiDAR→3D · AQ/Lux · Rad.calib; smoke DroneSmoke rozszerzony
- Katalog payloadów LiDAR ≠ katalog kalibracji kamery (bez przecieku „lidar” do presetów kamery)

### 0.7.12

- Drony: czyszczenie trajektorii z miniaturami zdjęć na ścieżce (hover/klik, Ctrl+klik = odrzuć)
- Podgląd 2D trajektorii + polilinia w viewportcie 3D (współdzielone dane projektu mapa/chmura/drony)
- Operaty: podgląd wyniku eksportu PDF (strony A4 jak po „Eksport PDF”) obok tekstu+współrzędnych — nie edytor
- Eksport PDF operatu: wielostronicowy (ten sam układ co podgląd)
- Smoke: DroneSmoke trajektoria+thumbnail; OperatSmoke PDF preview ↔ BuildPdfBytes

### 0.7.11

- Drony: rozszerzenie presetów kalibracji kamery DJI Enterprise / Matrice (kamera only — nie skaner)
- Zenmuse: H20/H20T/H20N (wide RGB + IR H20T), H30/H30T wide, P1 24/35/50 mm (EXIF ZenmuseP1 + f), L1 RGB (EP800), L2 RGB mapping
- Enterprise built-in: Mavic 2E/Dual/Advanced, M3T, Matrice 30/30T, Matrice 3D/3TD, Matrice 4E/4T; X4S (FC6510)
- Detekcja płatowca z XMP drone-dji:DroneModel — Matrice 300 RTK / 350 RTK / 400 (+ warianty Enterprise)
- Match tokenów z granicami słów (M300 ≠ M30) + rozróżnienie obiektywów P1 po ogniskowej
- Multispectral bez zmian modelu (M3M / MicaSense na Matrice); L1/L2 = tylko RGB mapping, skaner poza zakresem
- Smoke: ZenmuseP1/ZH20T/EP800/H30/M30T + aircraft Matrice 300/400

### 0.7.10

- Drony: detekcja presetu kalibracji kamery z EXIF/XMP/Make·Model (ogniskowa, sensor, pixel pitch, principal point, stuby Brown–Conrady, rolling shutter / GSD)
- Katalog kamer RGB: DJI (P4P/RTK, Mavic 2/3, Air 2S, Mini, Zenmuse P1/X7…), Autel, Skydio, Parrot Anafi, senseFly S.O.D.A./Aeria X, Wingtra
- Multispectral: MicaSense RedEdge/Altum, Parrot Sequoia+, DJI P4M / Mavic 3M, Sentera 6X, SlantRange
- Detekcja air-quality z EXIF/XMP + sidecar/mission (Sniffer4D / Scentroid / PM / gazy) — osobno od skanerów LiDAR
- UI Drony: wykryty preset przy imporcie/wyrównaniu, lista znanych presetów, ręczne nadpisanie kalibracji
- Smoke tools/DroneSmoke: katalog + match FC6310/RedEdge/Sequoia/Wingtra + AQ sidecar
- Uwaga: preset skanera LiDAR = osobny model — poza tym PR

### 0.7.9 ★ Release (Faza 5 — Modelowanie AI + as-built CAD)

- Modelowanie 3D pogłębione: DEM→TIN, tekstura orto UV (OBJ+MTL), pipeline chmura/DEM→TIN→przekrój→objętości
- AI-lite: propozycje footprint/bryła/breakline/poziom/klasa (reuse Hybrid★); accept/reject/pin + raport provenance
- BIM-lite / as-built: katalog 30 narzędzi wzorowanych na BIM/CAD (poziomy, bryły, siatka, bloki, snap TIN, warstwy, MOVE/COPY/ROTATE/MIRROR/JOIN/TRIM…)
- Archiwum modeling/ai-proposals.json + modeling/bim-lite.json; UI w Modelowanie 3D; smoke ModelingSmoke (30/30)

### 0.7.8

- Faza 8 — wymiana branżowa + BIM-lite deepen (IFC-lite / LandXML / DXF↔model)
- Poziomy (IfcBuildingStorey), bryły extrude/wall/slab, rooms z poligonu, quantity schedule
- Kotwy CRS: Survey Point + Project Base Point (IFC + LandXML CoordinateSystem)
- IFC re-link/refresh (zachowanie Id po GlobalId), eksport modelu ze storey/wall/slab
- DXF↔model: TIN/bryły jako 3DFACE ASCII; paczka as-built (IFC+LandXML+DXF+CSV+raport)
- Archiwum exchange/bim-lite.json; UI Relink/DXF 3D/As-built + Level/Extrude/Schedule
- Smoke tools/ExchangeSmoke rozszerzony

### 0.7.7

- Faza 7 — photogrammetry/mesh deepen (własny, własny C# [Avalonia](https://github.com/AvaloniaUI/Avalonia))
- Dense quality tiers: Preview / Medium / High (komórka, max siatka, minViews, confidence)
- Mesh cleanup: degenerate / spike / tiny components; texture atlas orto→OBJ/MTL/PNG
- Raport residuali GCP: RMSE XYZ, CE90/LE90-lite, histogram, TXT/CSV
- Multi-chunk merge-lite: podział XY 2×2 + Umeyama overlap kamer/sparse
- UI Drony: Combo jakości, Mesh+, Residua, Chunki; smoke DroneSmoke rozszerzony

### 0.7.6 (Faza 6 — GIS deep tools; historyczny kolizyjny numer z Extra CAD)

- Topologia: TopologyChecker (valid / overlap / gaps / dangles / endpoints covered)
- Network-lite: shortest path (Dijkstra) + service area z linii rysunku
- Advanced vector: buffer-by-attr, split-by-field, snap batch, stats-by-cat, aggregate,
- Raster deep: merge/mosaic, clip by extent, pixels→points, algebra abs/sqrt/A^n/min/max/A±*/B
- Interpolacja: contours→DEM (reverse) + warstwice z atrybutem H
- UI wstążka „Faza 6 — GIS deep”; smoke AnalysisSmoke PHASE6 GIS DEEP
- Świadomie poza #58/#60 (P0 GIS / wrap-up P0)

### 0.7.6 (Extra CAD / as-built toolkit)

- Krok 10: dodatkowe 30 narzędzi CAD/BIM as-built (poza pulą fazy 5) — ExtraCadToolkit / ExtraCadToolCatalog
- Snap END/MID/INT/PERP/CEN/NEA, wymiary ALIGNED/LINEAR/ANGULAR/ORDINATE/CONTINUE + DIMSTYLE
- Bryły REVOLVE/SWEEP/UNION/SUBTRACT/SLICE, OFFSET/SCALE/HATCH, LAYERSTATE/MATCHPROP/OFF-by-attr
- Bloki redefine/ATTEDIT/BCOUNT, shared coords, floor plan, elevation, quantity takeoff lite
- Archiwum modeling/extra-cad.json; UI Extra CAD w Modelowanie 3D; smoke ModelingSmoke 30/30

### 0.7.5 (Wrap-up krok 9 — P0 z backlog-wrapup-50)

- Analizy: multi-ring buffer, symmetrical difference, distance matrix, create grid, extract vertices, points along, join by nearest, heatmap KDE, TPI/Roughness
- Obliczenia: domiar łańcuchowy przyrostowy (Δl, obliczenia); LandXML lite wypełnia Parcels z rysunku projektu
- Rysowanie: klient WMTS GetTile (+ fallback WMS) dla endpointów Geoportal /WMTS/
- Smoke: AnalysisSmoke WRAP-UP P0; backlog docs/backlog-wrapup-50.md (store)
- GPU retest deferred

### 0.7.4

- Numer wersji pominięty w historii wydań (po 0.7.3 od razu 0.7.5 — wrap-up P0 / backlog)
- Brak osobnego tagu/release GitHub dla 0.7.4

### 0.7.3 (Faza 2 — luki GIS/fotogrametria/BIM P0)

- Analizy: Merge layers, Fix geometries, Join by field, Count points in polygon, Reproject layer
- Raster: Aspect (0–360°), Warp EPSG, Rasterize, Polygonize (bbox regions), DEM hole fill
- Modelowanie BIM-lite: Extrude footprint → bryła (OBJ/TIN), przycisk Extrude
- Workflow: kroki CountPointsInPolygon, BuildAspectFromDem, ExtrudeFootprintSolid + szablon „Faza2 Analizy/BIM-lite”
- Smoke: AnalysisSmoke (PHASE2 P0), ModelingSmoke (extrude), WorkflowSmoke (Faza2)
- Backlog list luk (docs store): backlog-analizy / fotogrametria / BIM-lite

### 0.7.2

- Faza 3 audyt: Obliczenia↔obliczenia oraz Rysowanie↔mapa (macierze luk w store projektu)
- P0 Obliczenia: krzywizna + refrakcja k w redukcji odległości (protokół + pole UI)
- P0 Rysowanie: wymiar kątowy (∠), SVG z geometrią warstw/działek, podkład GeoTIFF ([GDAL](https://github.com/OSGeo/gdal))
- Operaty PODGiK: profile zakresów 1/2/4, walidacja kompletności, paczka folder+ZIP, auto szkic polowy + mapa wywiadu
- GPU: dwa tryby w Ustawieniach — Natywny (OpenCL) i Emulacja (DX12); limity CPU/RAM/GPU; podpowiedź HIP SDK wg generacji karty
- ContinuousScan: równoległy LAZ + FilterRange; ICP normals cache; klasyfikacja Parallel DEM/Hybrid/HAG
- Harness Phase1Cycles (--resource-ab / --gpu-ab); CalcSmoke + DrawingSmoke + OperatSmoke

### 0.7.1

- Automatyzacja batch / workflow (0.7.1): szablony z whitelistą kroków, katalog, runner (progress/cancel/log)
- Kroki m.in.: ImportPointsCsv, BuildTinFromPoints, ComputeSection, ExportOperatPdf, RunParcelTable, AlignEpochsDemo
- Panel Workflow w Operatach; eksport/import szablonu JSON; WorkflowSmoke (`--workflow=`)

### 0.7.0

- Start wymiany branżowej (0.7): LandXML lite (punkty, działki, osie, TIN), IFC-lite, CityJSON LOD0–1
- Słownik atrybutów `ExchangeAttributeMap` + raport strat `ExchangeLossReport`
- Wstążka Wymiana branżowa w Rysowaniu (profil road/rail/building); ExchangeSmoke

### 0.6.1

- Monitoring epok (0.6.1+): rejestr w projekcie (`monitoring/epochs.json`), wyrównanie MLS (MlsEpochAligner)
- Mapa ΔH, raport punktów kontrolnych (ΔE/ΔN/ΔH, RMS), porównanie powierzchni działek, przekrój różnicowy A−B
- Protokół TXT + eksport CSV; panel Monitoring w Modelowanie 3D; MonitoringSmoke
- Typowy case: dwie epoki skanu / nalotu i szybki raport zmian wysokości oraz PK

### 0.6.0

- Start toru Modelowanie 3D (0.6): TIN z chmury / punktów / DEM, breaklines, decymacja, podgląd w viewportcie
- Przekroje wzdłuż osi (tabela + wykres ASCII), objętości powierzchni A↔B
- Eksport OBJ/PLY/CSV/DXF; zapis powierzchni w archiwum projektu (`modeling/`)
- UI jobów z progress/cancel; ModelingSmoke — baza pod późniejsze BIM/ObjectLib (0.7.x)

### 0.5.1

- Katalog usług Geoportal (WMS/WMTS/WFS) w Rysowaniu + klient WFS GetCapabilities/GetFeature
- Warstwy wektorowe z bbox widoku / EGiB działki; cache, limit COUNT, klucz API w ustawieniach
- Kontrola schematów GUGiK + probe endpointów katalogu; eksport GML/GeoJSON
- Smoke offline tools/WfsSmoke (mock capabilities + GML)

### 0.5.0

- Moduł Operaty: kreator (osnowa / mapa / inwentaryzacja / fotogrametria), metadane, spis treści
- Archiwum operatów w .prj (operaty/index.json + docs), status szkic/do podpisu/archiwum, historia wersji
- Wstawki z Obliczeń (G-7 / wykaz), Rysowania (kompozycja, działki) i Analiz; załączniki z numeracją
- Szablony wbudowane + zapis własnego; eksport PDF / DOCX / RTF
- Smoke CLI tools/OperatSmoke
- CONTRIBUTING.md + .github/CODEOWNERS; README: LICENSE/SECURITY, dane sieciowe vs lokalne, brak telemetrii
- LICENSE, SECURITY.md, Dependabot, CodeQL i pin actions w release.yml
- Publiczne artefakty: GitHub Releases (win-x64, linux-x64, od 0.8.0 także win-arm64)

### 0.4.3 ★ Release

- QA nalotu: mapa pokrycia / GSD / overlap, residua GCP+check, DSM↔osnowa, protokół TXT/CSV
- Footprinty zdjęć + trajektoria → warstwy Rysowania; ortofoto jako raster podkładu (PNG+world)
- Eksport GeoTIFF DSM/DTM ([GDAL](https://github.com/OSGeo/gdal)) obok PNG+TFW/ASC; kamery CSV + QA + mesh OBJ + plan WP
- Planowanie lotu (siatka WP, overlap/GSD); mesh lite z DSM; maski orto (woda/ciemne)
- Multi-nalot / epoki (Umeyama kamer); bogatszy parser DJI MRK (hemisfera + H elipsoidalna)
- UI Drony: QA / Do mapy / Planuj lot / Mesh; wydanie GitHub v0.4.3 — domknięcie toru fotogrametrii 0.4.x

### 0.4.2

- Produkty gęste z nalotu: dense MVS-lite (siatka IDW + multi-view kolor) → chmura w viewportcie
- DSM (max Z / komórkę) oraz DTM (klasyfikacja Hybrid★ ASPRS ground + morfologiczne min)
- Ortofoto z mozaiki RGB dense; eksport LAZ + DSM/DTM (PNG+TFW/ASC) + orto PNG+world + cameras.csv
- UI: Dense / Eksport; zapis LastDense w drone-flight.json; demo + smoke dense

### 0.4.1

- GCP / georeferencja nalotu: import CSV (id,X,Y,Z[,check]) oraz pomiary na zdjęciach (gcp_id,photo,u,v)
- Wskazanie GCP na zdjęciach z UI (Id + u/v + zaznaczone zdjęcie) oraz przełącznik CHECK/CTRL
- Bundle: triangulacja multi-view → Umeyama 3D (reuse Skanery) → kamery/sparse w układzie projektu
- Check points (nieużyte w dopasowaniu) → raport ΔX/ΔY/ΔZ/Δ3D + RMSE; zapis GCP w drone-flight.json
- Demo syntetyczne: 3 CTRL + 2 CHECK z automatycznymi pomiarami; smoke DroneSmoke rozszerzony o GCP

### 0.4.0

- Moduł Drony — start toru fotogrametrii (wersja 0.4; skanowanie pozostaje 0.3.x)
- Import katalogu / listy zdjęć JPG·TIFF·PNG z odczytem EXIF (ogniskowa, rozmiar, data, orientacja)
- GNSS z EXIF GPS (+ XMP DJI AbsoluteAltitude) oraz zewnętrzny CSV / DJI MRK (lite)
- Lista zdjęć w UI: status EXIF/GNSS, braki, ręczne odrzucenie outlierów przed wyrównaniem
- ★ Hybrid wyrównanie: kamery z GNSS ENU + yaw z trajektorii + ORB-lite matching → sparse + raport
- Fallback Relative SfM bez GNSS (łańcuch disparity); podgląd sparse/kamer we wspólnym viewportcie 3D
- Zapis sesji nalotu w archiwum projektu (drone-flight.json); demo syntetyczne 3×4
- Poza P0 (później): GCP, dense/orto/DSM/DTM, QA, plan lotu

### 0.3.9 ★ Release

- Zapis wynikowej chmury do archiwum projektu (.prj): LAZ + opcjonalna trajektoria CSV w `scanning/`
- Indeks `scanning/index.json` (historia zapisów, flaga IsLatest); UI Skanery: Do projektu / Z projektu
- Podgląd trajektorii jako polilinii 3D (żółta linia + markery poz; przełącznik Trajektoria 3D)
- Fix zapisu LAZ: poprawny `number_of_point_records` + bezpieczny odczyt do EOF
- Round-trip LAZ/trajektoria przez archiwum; wydanie GitHub v0.3.9

### 0.3.8 ★ Release

- Pełny panel treningu własnego modelu klasyfikacji chmury: źródło (aktywna chmura / LAZ), nazwa, drzewa, max próbek, holdout %, seed
- Opcje: cechy PCA (planarity/linearity/scattering), stratyfikacja klas, pomijanie etykiet 0/1
- Pipeline Random Forest z progiem Gini + walidacja holdout; progress % + cancel; zapis do biblioteki lokalnej
- Biblioteka użytkownika (`%LocalAppData%/GeoAPP/UserClassificationModels`): lista, użyj, inferencja, zapisz, usuń
- Export/import `.geoapp-cls.json` v2 — kompatybilne z v1; wydanie GitHub v0.3.8

### 0.3.7 ★ Release

- Publiczne huby OSS modeli klasyfikacji: Hugging Face oraz [Autoware](https://github.com/autowarefoundation/autoware) lidar_frnet — metadane licencji i SHA-256
- Katalog v2: hub, licencja, homepage, URL, sidecar, mapa etykiet→ASPRS, adapter mostkujący
- Download multi-plik (wagi + sidecar) + cache lokalny; weryfikacja integralności
- Adapter onnx-runtime-bridge / torch-bridge → Hybrid★ + ASPRS (własna ścieżka GeoAPP)
- Zachowane 3 natywne modele GeoAPP in-process; UI: badge hub/bridge; wydanie GitHub v0.3.7

### 0.3.6 ★ Release

- Gotowe modele klasyfikacji open-weights: katalog publiczny, pobieranie, cache, wybór i inference
- 3 modele MIT (ALS HAG / MLS Urban / TLS Scene) w `.geoapp-cls.json` — profile GeoAPP, nie port sieci DL
- UI Skanery: lista modeli, Odśwież katalog, Pobierz, Użyj, Inferencja; fallback bundled offline
- Cache `%LocalAppData%/GeoAPP/ClassificationModels` (+ SHA-256); wydanie GitHub v0.3.6

### 0.3.5

- Więcej algorytmów klasyfikacji chmur w Skanery (combo z opisami + ★ zalecane)
- ★ GeoAPP Hybrid: CSF grunt + cechy własne PCA (planarity/scattering) + intensywność + morfologia
- PMF* (Progressive Morphological Filter, Zhang) — rosnące okno + HAG/intensywność (nie port 1:1)
- SMRF* (Simple Morphological Filter, Pingel) — próg od nachylenia + strata ASPRS
- PTD* (Progressive TIN densify lite, Axelsson-style) — nasiona + zagęszczanie powierzchni
- Eigen* — cechy geometryczne PCA w sąsiedztwie (Weinmann/Hackel-style) + HAG
- Zachowane: CSF-lite, warstwy HAG, intensywność+HAG, model użytkownika

### 0.3.4

- Import/eksport LAZ (LASzip) z kanałem klasyfikacji ASPRS; kolorowanie widoku wg klasy
- Klasyfikacja automatyczna: CSF-lite + HAG + intensywność, warstwy wysokości, intensywność+HAG
- Narzędzia ręczne: malowanie klasy (cylinder / niski HAG) z paletą ASPRS
- Trening własnego modelu użytkownika (ensemble drzew) na oznaczonym LAZ + zapis/odczyt .geoapp-cls.json
- Składanie continuousScanning: lidar*.laz + IMU → okna + LIO GeoAPP (IMU prior + scan-to-map); porównanie z chmurą referencyjną poses.reg / lio_result_1
- Referencyjne składanie scan_lio wg poses.reg (sesja FOSS) do weryfikacji

### 0.3.3

- Pasek postępu jobów chmury (status + %): import, pipeline MLS/ALS/TLS, georef, dema, fine-tune; Stop anuluje przez CancellationToken
- Compute: Parallel.For na warpach/ICP correspondence (CPU Parallel) — GPU (ComputeSharp/Silk.NET/OpenCL) odłożone z uzasadnieniem (Windows-only / natywne runtime / duży rewrite viewportu)
- Podgląd: HUD z FPS + etykietą backendu; headless eksport PNG demo (ten sam LOD/frustum/soft-Z)

### 0.3.2 ★ Release

- Wyrównanie epok MLS (centroid+PCA → ICP) z raportem Δ; po auto — ręczne doprecyzowanie
- TLS na tarcze/sfery (wspólne ID → Umeyama rigid + opcjonalny ICP); tryby ICP / Tarcze / Tarcze+ICP
- Georeferencja GCP (Umeyama 3D) osobno dla MLS, TLS i ALS — skale/wagi per typ; kotwice GNSS-RTK
- Import CSV: GCP oraz tarcze TLS; dema w module Skanery
- Ręczne fine-tune: overlay ref/ruchoma, LMB obrót, Shift/MMB przesuw, Alt+LPM kamera; wydanie GitHub v0.3.2

### 0.3.1

- Wybór wielu metod LIO (Hybrid★, Scan→Map, Scan→Scan, Voxel ICP*, Dense LIO*, CT ICP*, NDT-lite, GICP) oraz SLAM (Pose-graph+★, brak, soft loops, global ICP, hierarchiczny, session sesja*)
- Domyślnie ★ GeoAPP Hybrid LIO + Pose-graph batch (jasno oznaczone jako zalecane); przycisk „Zalecane” przywraca zestaw
- Opisy metod w panelu bocznym; pipeline MLS używa wybranego profilu; TLS/ALS korzystają z wybranego back-endu SLAM

### 0.3.0

- Moduł Skanery 3D / chmury punktów — nowy tor funkcjonalny (wersja 0.3; rysowanie pozostaje 0.1.x, analizy 0.2.x)
- Wydajny viewport: SoA, oktree z LOD, culling stożkiem FOV, soft-Z, progressive stream, budżet punktów/klatkę, limit FPS z ustawień
- Import progresywny LAS (nieskompresowany) / PLY / XYZ / PTS / TXT / CSV; demo syntetyczne 1.2M punktów
- Przerzedzanie wyświetlania (co n-ty punkt, bazowo n=1000) — opcjonalne, po wyczerpaniu LOD/culling/budżetu
- Pipeline przetwarzania własny pipeline MLS (nie port 1:1): MLS LIO-lite (scan-to-map ICP + loop closure), TLS multi-view, ALS strip matching → trajektoria CSV
- Modelowanie 3D współdzieli ten sam udoskonalony silnik podglądu chmury

### 0.2.10 (Analizy / Rysowanie — domknięcie kandydatów 0.1–0.3)

- Bufor jednostronny / dwustronny dla linii (Lewa / Prawa / Dwustronny — wzorzec GIS Buffer side)
- Bufor+dissolve respektuje stronę; dissolve overlaps już wcześniej (0.2.6) — checklista domknięta
- Pole niedostępności (siatka + doprecyzowanie; wzorzec GIS/pole niedostępności, nie port 1:1)
- Topologia działek: wspólne wierzchołki w tolerancji snap + walidacja samoprzecięć/powierzchni
- Rysowanie → „Raport działek → Analizy” (bez duplikacji silnika raportu)
- Smoke: sided buffer, poles, snap topologii
- Kandydaci kosztowni Skanowania (pełne LIO+IMU, pose-graph pose-graph) pozostają otwarte

### 0.2.9 (Analizy — DEM QA / raporty)

- Raport pokrycia DEM / GSD / dziury NoData
- Histogram H + krzywa hipsometryczna
- Pakiet protokołu analizy (CSV + PDF + XYZ)

### 0.2.8 (Analizy — raster / zonal++)

- Zonal statistics advanced: stdev / percentile / majority / variety
- Zonal na rastrze wartości (HeightGrid)
- Reclassify oraz clip raster to mask
- Raster calculator lite (A±*/const)

### 0.2.7 (Analizy — expression / join / field calc)

- Select by expression (area_m2 / length_m / $x / $y)
- Join attributes by location
- Field calculator (P, L, $x, $y → atrybuty)

### 0.2.6 (Analizy — vector toolbox + select by location)

- Dissolve / aggregate poligonów; bufor + dissolve overlaps
- Centroidy; Voronoi / Delaunay z punktów
- Densify / simplify geometrii warstwy; multipart ↔ singleparts
- Select by location: intersect / within / touches / within distance
- Smoke: dissolve/centroids/voronoi/delaunay/select

### 0.2.5 (Analizy — TIN / contour polygons / isolines)

- DEM z TIN (Delaunay + barycentric) oraz natural neighbor lite
- Isolines z rastra DEM (nie tylko z punktów)
- Contour polygons — strefy między poziomami warstwic
- Simplify / smooth warstwic (Douglas–Peucker) + densify geometrii
- Smoke: TIN/NN + isolines + strefy + simplify

### 0.2.4 (Analizy — volume / profil / DEM I/O)

- Objętość / nasyp-wykop z DEM względem H₀ (jak objętość rastra)
- Powierzchnia 3D / skośna z DEM (√(1+(∂z/∂x)²+(∂z/∂y)²)×ΔA)
- Profil podłużny H wzdłuż linii / polilinii warstwy (krok próbkowania)
- Eksport DEM: GeoTIFF / ESRI ASC / XYZ; import rastra H jako DEM projektu
- Hillshade / cieniowanie DEM (Horn, az 315° / alt 45°)
- Smoke: volume + profile + ASC/XYZ/GeoTIFF round-trip

### 0.2.3 (Analizy — analizy start: stats / warstwice / DEM / zonal)

- Statystyki warstwy wektorowej (liczebność, sumy/średnie długości i powierzchni, BBox, H min/max/śr.)
- Statystyki wszystkich warstw zbiorczo
- Warstwice / izoliny z punktów z H (IDW + marching squares), interwał wysokości
- DEM/DSM lite z punktów (siatka IDW): summary H, sampling w punktach, nachylenie %
- Zonal statistics — min/mean/max/count H w poligonach/działkach (jak statystyki strefowe)
- Warstwa „Warstwice” + tabela wyników + smoke

### 0.2.2 (Analizy — overlay)

- Przecięcie warstw (intersection), clip do poligonu/zasięgu
- Suma (union) i różnica (difference / erase) — Vector → Geoprocessing 
- Warstwa wynikowa w grupie „Wyniki analiz” + wyróżnienie na mapie
- Smoke: przecięcie/clip/suma/różnica na poligonach testowych

### 0.2.1 (Analizy — bufory)

- Bufory wokół punktu / linii / poligonu — jedna odległość (bufor)
- Wejście: warstwy rysunku lub punkty projektu z Obliczeń; CRS z drawing.json
- Panel Geoprocessing w Analizach (warstwa wejściowa / overlay, odległość)
- Zapis warstwy wynikowej do projektu; tabela wyników + eksport CSV/XLSX (reuse 0.2.0)

### 0.2.0 ★ Release

- Start toru Analizy przestrzenne (0.2): szkielet modułu + pomiary + zapytania MVP
- Podpięcie rysunku projektu i punktów z Obliczeń; wspólny CRS / jednostki; odświeżanie z archiwum `.prj`
- Pomiary: długość linii/polilinii, powierzchnia i obwód poligonów (klik lub zbiorczo)
- Raport działek (nr, P [m²], obwód, ha) → tabela + eksport CSV/XLSX
- Zapytania: najbliższy punkt; selektor „w poligonie” / „w zasięgu”; podgląd mapy z wyróżnieniem
- Warstwa „Wyniki analiz” zapisana z powrotem do rysunku projektu; wydanie GitHub v0.2.0

### 0.1.2 ★ Release

- Konwersja CAD w Rysowaniu (Wymiana → Konwersja): DWG↔DXF oraz DWG/DXF → GeoJSON/SHP
- [ACadSharp](https://github.com/DomCR/ACadSharp) cross-platform — bez zewnętrznego konwertera CAD
- Wybór wersji DXF/DWG przy eksporcie/konwersji: 2000, 2004, 2007 (DXF), 2010, 2015, 2018, 2020
- Eksport rysunku do DWG; ten sam wybór wersji przy eksporcie punktów DXF/DWG w Obliczeniach
- Ograniczenie: zapis DWG AC1021 (2007) niewspierany przez [ACadSharp](https://github.com/DomCR/ACadSharp) — użyj DXF lub innej wersji; wydanie GitHub v0.1.2

### 0.1.1

- Integracja GML w module Rysowanie — import do warstw BDOT / GESUT / EGiB / działki
- Eksport GML bazy obiektów (FeatureCollection, przestrzenie nazw GUGiK)
- Przy rysowaniu: natychmiastowe obiekty z atrybutami i kodami z rozporządzeń BDOT/GESUT/EGiB
- Przy otwarciu Rysowania: sprawdzenie aktualizacji schematów aplikacyjnych GUGiK (fingerprint)
- Warstwy własne (szkic): linie i tekst bez obiektów bazy
- Wstawianie symboli kodem (np. NORTH — strzałka północy) na warstwę docelową lub dowolną
- Katalog kodów obiektów (v1) + warstwy systemowe BDOT/GESUT/EGiB/Działki/Szkic/Symbole

### 0.1.0

- Moduł Rysowanie / mapa CAD (tor 0.1) — widok 2D z pan/zoom/fit, osiami, siatką, skalą i podziałką
- Tryb MVP „tylko punkty projektu” oraz pełna edycja CAD; punkty zsynchronizowane z Obliczeniami
- Warstwy punktowe/liniowe/powierzchniowe: lista, widoczność, kolejność, style, grupy/foldery
- Snap: punkt, koniec, środek, przecięcie, prostopadle, równolegle + tolerancja i wskaźnik
- Wybór (klik / prostokąt / multi), przesuwanie, usuwanie, kopiowanie, offset CAD, undo/redo
- Geometria: linia, polilinia, łuk (3P / środek), okrąg, prostokąt, wielokąt, tekst, wymiarowanie
- Działki z numeracją, powiązanie wierzchołków z punktami projektu, kontrola samoprzecięć
- Import/eksport DXF; import SHP/GeoJSON; eksport SHP/GeoJSON; mapowanie warstw przy imporcie
- Podkład WMS/WMTS (URL+warstwy, opacity, cache, limity skali) oraz raster lokalny (PNG/JPG + world file)
- Plot: kompozycja A4/A3 (ramka, legenda, skala, north arrow); eksport PDF / PNG / SVG
- Rysunek zapisany w archiwum projektu (drawing.json); zapis projektu utrwala też mapę

### 0.0.22

- Trasowanie: miary bieżące / pikietaż, skrzyżowania osi (prosta–prosta, prosta–łuk), parametry łuku (R,T,L,α), profil podłużny
- Porównanie zbiorów współrzędnych: ΔX/ΔY/ΔH, RMS, outliers; match po nazwie / odległości; kontrola zgodności z osnową
- Uśrednianie wieloepokowe z odrzuceniem grubych błędów (3σ)
- Raporty i operaty: protokół G-7, szablony stanowiska / ciągu; eksport TXT/RTF/DOCX/PDF; zestawienie CSV/XLSX
- Eksport/import: GeoLab-like, LandXML lite, TXT/CSV konfigurowalny, wyniki MNW (Qxx/elipsy/poprawki)
- Transformacje między układami EPSG (poza Helmertem lokalnym)
- Obliczenia działek z numeracją graniczników
- Wyrównanie sieci niwelacyjnej (MNW ΔH)
- Kalkulator geodezyjny: zadanie odwrotne/wprost, azymut, długość, zasłona/offset

### 0.0.21 ★ Release

- Wolne stanowisko / resekcja: warianty kątowa, liniowa i mieszana z nadliczbowymi (zakładka Wcięcia)
- Wyrównanie lokalne stanowiska: m₀, elipsa błędów, residua, protokół tekstowy
- Workflow polowy: po stanowisku — polary do punktów nowych (kierunek limbusa lub azymut)
- Redukcje odległości (zakładka Pomiary): nachylenie → horyzontalna → poziom odniesienia
- Korekty: atmosfera (ppm), skala elipsoidy/odwzorowania, stała pryzmatu i addytywna/offset
- Protokół redukcji ze śladem kroków; wydanie GitHub v0.0.21

### 0.0.20

- Kontrola kątów osnowy — nowy moduł (zakładka Osnowa → Kontrola kątów)
- Wykrywanie zamiany kąta lewego/prawego o ~200ᵍ (L↔P) względem współrzędnych przybliżonych; żółte ostrzeżenie w dzienniku obserwacji
- Flagi L↔P w protokole raportów klasycznych MNW (residua kątowe bliskie ±200ᵍ)
- Kontrola sumy kątów zamkniętych ((n±2)·200ᵍ) z dopuszczalną odchyłką
- Domknięcie ciągu kątowe/liniowe względem limitów klas dokładności (I–III / pomiarowa)
- Porównanie kątów między epokami (stary vs nowy pomiar na stanowisku osnowy)
- Redukcja kierunków na stanowisku do zera (orientacja / kontrola grubych)
- Protokół tekstowy kontroli kątów osnowy
- Domiar biegunowy: warianty pełny / skrócony / z wysokością (kąt zenitalny, i/t)
- Domiar ortogonalny — łańcuch (wiele par l;d;L|P w jednym przebiegu)

### 0.0.19 ★ Release

- Domiar liniowy/ortogonalny (l, d); wcięcie wstecz Pothenot/Hansen; przecięcia prostych i łuków
- Transformacje Helmerta 2D i afiniczna 2D (pary łączne); objętości/powierzchnie z punktów
- Niwelacja geometryczna BS/FS z domknięciem i wyrównaniem; tachymetria z krzywizną/refrakcją
- Domiar wysokościowy; kalibracja lokalna GNSS↔osnowa; raporty klasyczne m₀ / elipsy / protokół MNW
- Okna przesuwalne, nieblokujące; wyniki można zapisać do projektu; wydanie GitHub v0.0.19

### 0.0.18 ★ Release

- Obserwacje: współrzędne z pomiarów polarnych każdego stanowiska (odległość + kąt/kierunek)
- Punkty stałe przed MNW — zaznaczanie w Obserwacjach/Wyrównaniu; stałe nie wchodzą do niewiadomych
- Kategoria Statyka: import RINEX (lokalny / ASG-EUPOS), wektory bazowe CSV, lokalne wyrównanie MNW
- Udokumentowane formaty wejścia (RINEX 2/3 Observation, CSV From;To;dX;dY;σX;σY); wydanie GitHub v0.0.18

### 0.0.17

- Przy imporcie punktów: wybór układu źródłowego, opcjonalne przeliczenie do układu docelowego oraz wybór geoidy / układu wysokości
- Dla zaznaczonych punktów: zmiana CRS i geoidy (z opcjonalnym przeliczeniem X/Y jak w Geoportalu)
- Punkty przechowują CrsCode i HeightSystem w points.csv (kompatybilność wsteczna ze starymi projektami)
- Geoportal: wybór układu wysokości (PL-EVRF2007-NH / PL-KRON86-NH) przy zapisie i imporcie WFS

### 0.0.16

- Import / przegląd punktów osnowy z oficjalnych WMS Geoportalu GUGiK (pozioma, wysokościowa, szczegółowa KISOG)
- Okno „Osnowa z Geoportalu”: mapa ORTO + warstwy osnowy, pan/zoom, dopasowanie do punktów projektu
- Kliknięcie punktu na WMS → GetFeatureInfo: X/Y/H, nazwy układów (PL-1992, PL-EVRF2007-NH / PL-KRON86-NH), szkic/opis topograficzny
- Szybkie przeliczenie współrzędnych do wybranego CRS (PL-2000, WGS84, Web Mercator) — podgląd, kopiowanie lub zapis do projektu
- Masowy import punktów podstawowej osnowy z bieżącego widoku przez WFS (te same endpointy GUGiK)

### 0.0.15 ★ Release

- Osnowa etap 1: dziennik Obserwacje (odległości, kąty poziome, kierunki) na stanowiskach ciągu
- Import pomiarów z ciągu do dziennika + walidacja stanowisko/cel/odniesienie
- Osnowa etap 2: wyrównanie MNW tylko przy nadliczbowych (r > 0)
- Wynik: współrzędne, ΔX/ΔY, residua v, m₀; zapis punktów do projektu; wydanie GitHub v0.0.15

### 0.0.14 ★ Release

- Zakładka Osnowa: ciąg poligonowy (traverse) — bez nawiązania, jedno-/dwustronnie nawiązany, wiszący
- Wiersze: numer punktu, kąt na następny, odległość; sekcje nawiązania początkowego i końcowego
- Okno przesuwalne, nieblokujące; wynik można dodać do listy punktów; wydanie GitHub v0.0.14

### 0.0.13

- Przy opcjach wcięć (liniowe, kątowe, liniowo-kątowe) dodano schematy pokazujące punkty A, B i punkt wcinany P
- Schematy to podmienialne pliki PNG w Assets/IntersectionSchemes (łatwa wymiana na docelowe rysunki)
- Okna wcięć są osobne, przesuwalne i nieblokujące (bez przyciemniania aplikacji), jak Lista punktów

### 0.0.12 ★ Release

- Wcięcia w Obliczeniach: liniowe (2 odległości), kątowe (kąty przy A/B w gonach lub stopniach), liniowo-kątowe (odległość+kąt, wybór źródła i strony)
- Wynik wcięcia od razu można dodać do listy punktów projektu
- Pierwszy pakiet klasycznych wcięć po bazie listy punktów; wydanie GitHub v0.0.12

### 0.0.11 ★ Release

- Pierwsze publiczne wydanie GitHub (Windows x64 + Linux x64, self-contained)
- Moduł Obliczenia: lista punktów — dodawanie, edycja, usuwanie, przenumerowanie, przekodowanie, uśrednianie
- Import: TXT, CSV, ODS, DXF/DWG, DGN, GI2000, G-86, TANGO, CGO, ASCII mapy, rejestratory, inny projekt
- Eksport: TXT, CSV, DXF/DWG, GI2000, MIF, DGN, WMF, ASCII mapy, GSI, SHP
- Porównanie współrzędnych i wybór warstw przy imporcie DXF/DWG; lokalizacja PL/EN + separator dziesiętny
- Historia operacji w archiwum projektu (`operation-history.json`)
