# GeoAPP open-weights classification models

Publiczne wagi modeli klasyfikacji chmur punktów (format `.geoapp-cls.json`, licencja MIT).

| Id | Profil | Opis |
|----|--------|------|
| `geoapp-als-hag-v1` | ALS | Warstwy HAG + intensywność |
| `geoapp-mls-urban-v1` | MLS | Nawierzchnia / grunt / fasady / roślinność |
| `geoapp-tls-scene-v1` | TLS | Scena teren + obiekty |

Katalog: `catalog.json` (także z `raw.githubusercontent.com/.../main/models/classification/catalog.json`).

Regeneracja (dev):

```bash
dotnet run --project tools/GenOpenClsModels -c Release -- models/classification
```

Udoskonalenia GeoAPP — nie port 1:1 zewnętrznych sieci deep-learning.
