# GeoAPP classification models (open weights + OSS hubs)

Katalog publicznych modeli klasyfikacji chmur punktów dla GeoAPP.

## Native GeoAPP (`.geoapp-cls.json`, MIT)

| Id | Profil | Opis |
|----|--------|------|
| `geoapp-als-hag-v1` | ALS | Warstwy HAG + intensywność |
| `geoapp-mls-urban-v1` | MLS | Nawierzchnia / grunt / fasady / roślinność |
| `geoapp-mls-urban-v2` | MLS urban F1 | Grunt, chodnik, pojazd, płot, roślinność, drzewa, budynek |
| `geoapp-tls-scene-v1` | TLS | Scena teren + obiekty |

### One-class specialists (`specialists/`, MIT)

Każdy model = ekspert **jednej** klasy (binary: klasa vs rest) z progiem soft-score. Cel: **F1+ ≥ 90%** na syntetycznym urban GT.

| Id | Klasa ASPRS |
|----|-------------|
| `geoapp-spec-ground-v1` | Ground (2) |
| `geoapp-spec-vehicle-v1` | Vehicle (19) |
| `geoapp-spec-lowveg-v1` | LowVegetation (3) |
| `geoapp-spec-trees-v1` | HighVegetation / Tree (5) |
| `geoapp-spec-building-v1` | Building (6) |
| `geoapp-spec-sidewalk-v1` | Sidewalk (64) |
| `geoapp-spec-fence-v1` | Fence (13) |

API: `SpecialistClassification.ClassifyOne` / `ClassifyEnsemble` · UI: metoda „Specjaliści one-class” · smoke: `FDriveSmoke --specialist-cls-f1`.

Inference in-process (ensemble drzew). Hybrid★ / Eigen* urban (reguły + fence reclaim; Eigen bez fałszywego WireConductor) mierzony w `FDriveSmoke --urban-cls-f1` — hillclimb 0.8.6: macroF1 ≈92% na synth GT.

## Publiczne huby OSS

| Id | Hub | Licencja | Adapter | Źródło |
|----|-----|----------|---------|--------|
| `hf-fkaconv-parislille3d` | Hugging Face | MIT | `onnx-runtime-bridge` | [dronc/onnx-semseg-models](https://huggingface.co/dronc/onnx-semseg-models) |
| `hf-fkaconv-semantic3d` | Hugging Face | MIT | `onnx-runtime-bridge` | j.w. |
| `hf-sphereformer-pl3d-32k` | Hugging Face | MIT | `onnx-runtime-bridge` | j.w. (~374 MB) |
| `aw-frnet-ot128` | Hugging Face | Apache-2.0 | `torch-bridge` | [lidar_frnet](https://huggingface.co/AutowareFoundation/lidar_frnet); FOSS: [Autoware](https://github.com/autowarefoundation/autoware) |

Modele ONNX/torch wymagają preprocessingu (FPS+KNN / frustum+GPU). GeoAPP pobiera wagi + sidecar do cache i stosuje **jasny bridge** (Hybrid★ + mapa etykiet→ASPRS) — udoskonalenie, nie port 1:1 sieci DL. Manifest `geoapp-bridge-manifest.json` w katalogu cache dokumentuje przyszły ORT wiring.

Katalog: `catalog.json` (także `raw.githubusercontent.com/.../main/models/classification/catalog.json`).

Cache aplikacji: `%LocalAppData%/GeoAPP/ClassificationModels` (+ weryfikacja SHA-256).

Regeneracja native (dev):

```bash
dotnet run --project tools/GenOpenClsModels -c Release -- models/classification
dotnet run --project tools/GenSpecialistModels -c Release -- models/classification/specialists
```
