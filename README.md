# GeoAPP
Aplikacja geodezyjna do Obliczeń, Rysowania, Analiz GIS, pracy ze skanerami i dronami oraz generowania operatów

## Pobieranie
Gotowe buildy są na stronie [Releases](https://github.com/kamil05-ship-it/GeoAPP/releases):

- **Windows x64** — `GeoAPP-win-x64.zip` → rozpakuj i uruchom `GeoAPP.exe`
- **Linux x64** — `GeoAPP-linux-x64.tar.gz` → rozpakuj i uruchom `./GeoAPP`

Pakiety są self-contained (nie trzeba instalować .NET).

## CAD (DXF / DWG)

Moduł **Rysowanie → Wymiana** obsługuje import/eksport DXF/DWG oraz **konwersję** DWG↔DXF i DWG/DXF → GeoJSON/SHP.
Używamy biblioteki [ACadSharp](https://github.com/DomCR/ACadSharp) (cross-platform) — **nie trzeba** instalować AutoCAD ani narzędzi ODA.

Przy eksporcie / konwersji DXF/DWG wybierz wersję AutoCAD (panel boczny lub dialog eksportu punktów): m.in. **2015** (AC1027), **2018** / **2020** (AC1032). Zapis DWG w wersji 2007 (AC1021) nie jest wspierany przez ACadSharp — wtedy wybierz DXF albo inną wersję.

Vibecoded!
