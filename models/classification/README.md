# GeoAPP classification models (open weights + OSS hubs)

Katalog publicznych modeli klasyfikacji chmur punktów dla GeoAPP.

## Native GeoAPP (`.geoapp-cls.json`, MIT)

| Id | Profil | Opis |
|----|--------|------|
| `geoapp-als-hag-v1` | ALS | Warstwy HAG + intensywność |
| `geoapp-mls-urban-v1` | MLS | Nawierzchnia / grunt / fasady / roślinność |
| `geoapp-mls-urban-v2` | MLS urban F1 | Grunt, chodnik, pojazd, płot, roślinność, drzewa, budynek |
| `geoapp-tls-scene-v1` | TLS | Scena teren + obiekty |

Inference in-process (ensemble drzew).

## Publiczne huby OSS

| Id | Hub | Licencja | Adapter | Źródło |
|----|-----|----------|---------|--------|
| `hf-fkaconv-parislille3d` | Hugging Face | MIT | `onnx-runtime-bridge` | [dronc/onnx-semseg-models](https://huggingface.co/dronc/onnx-semseg-models) |
| `hf-fkaconv-semantic3d` | Hugging Face | MIT | `onnx-runtime-bridge` | j.w. |
| `hf-sphereformer-pl3d-32k` | Hugging Face | MIT | `onnx-runtime-bridge` | j.w. (~374 MB) |
| `aw-frnet-ot128` | Hugging Face | Apache-2.0 | `torch-bridge` | [AutowareFoundation/lidar_frnet](https://huggingface.co/AutowareFoundation/lidar_frnet) |

Modele ONNX/torch wymagają preprocessingu (FPS+KNN / frustum+TensorRT). GeoAPP pobiera wagi + sidecar do cache i stosuje **jasny bridge** (Hybrid★ + mapa etykiet→ASPRS) — udoskonalenie, nie port 1:1 sieci DL. Manifest `geoapp-bridge-manifest.json` w katalogu cache dokumentuje przyszły ORT wiring.

Katalog: `catalog.json` (także `raw.githubusercontent.com/.../main/models/classification/catalog.json`).

Cache aplikacji: `%LocalAppData%/GeoAPP/ClassificationModels` (+ weryfikacja SHA-256).

Regeneracja native (dev):

```bash
dotnet run --project tools/GenOpenClsModels -c Release -- models/classification
```
