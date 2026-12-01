# GeoAPP scene AI models (video→chmura)

Katalog publicznych presetów **scene / surroundings recognition** dla eksperymentalnego pipeline `video/360 → kolorowa chmura`.

## Presety

| Id | Rodzaj | Licencja | Download |
|----|--------|----------|----------|
| `geoapp-classical-scene` | Classical depth+semantic cues | MIT | brak (builtin) |
| `hf-depth-anything-v2-small` | Monocular depth ONNX | Apache-2.0 | HF onnx-community (~99 MB) |
| `onnx-fcn-resnet50-coco` | Semantic FCN-ResNet50 | Apache-2.0 | ONNX Model Zoo (~135 MB) |
| `hf-deeplabv3-mobilenetv2-voc` | Semantic DeepLabV3-MN2 VOC | Apache-2.0 | Hugging Face |

## Cache

`%LocalAppData%/GeoAPP/SceneAiModels/<id>/`

Pobieranie z UI Skanery (lista presetów) lub przy pierwszym uruchomieniu AI video→chmura. Można wskazać lokalny `.onnx` / `.geoapp-v2c.json`.

## Limits

- Pełny ORT wymaga zgodnego I/O (NCHW ImageNet). Gdy graf nie pasuje — fallback classical cues; wagi zostają w cache.
- Trening NN (backprop) poza procesem; w GeoAPP: RF `.geoapp-v2c.json` z etykietowanych klatek/chmur + **import** zewnętrznego ONNX.
- Jakość chmury nadal zależy od poz trajektorii / GNSS (eksperymentalne).

Katalog: `catalog.json` (także remote `raw.githubusercontent.com/.../main/models/scene-ai/catalog.json` po merge).
