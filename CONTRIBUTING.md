# Contributing to GeoAPP

Thanks for interest in improving GeoAPP. This document covers the practical workflow for changes.

## Development setup

1. Install [.NET SDK 10.0](https://dotnet.microsoft.com/download).
2. Clone the repository and restore/build:

```bash
dotnet restore
dotnet build GeoAPP.csproj -c Release
```

3. Optional smoke tools (examples):

```bash
dotnet run --project tools/AnalysisSmoke -c Release
dotnet run --project tools/DroneSmoke -c Release
```

## Scope and design

- Prefer small, reviewable PRs that match an existing checklist / version track (`0.0.x` calc, `0.1.x` drawing, `0.2.x` analyses, `0.3.x` scanning, `0.4.x` drones, …).
- Implement GIS, CAD and photogrammetry functions in GeoAPP C#. Do not port another desktop product 1:1.
- FOSS sources GeoAPP used or was inspired by are listed in [README.md](README.md) with GitHub links.
- Keep Polish UI copy consistent with neighbouring modules.
- Do not commit secrets, API keys, or personal survey datasets.

## Pull requests

1. Branch from `main`.
2. Update `Changelog.txt` for user-visible changes; bump `Version` in `GeoAPP.csproj` when the change is a functional release for a track.
3. Include a short verification note (build / smoke / manual).
4. Releases are produced from tags (`vX.Y.Z`) via `.github/workflows/release.yml` — do not invent a parallel packaging path in the PR unless asked.

## Security

Report vulnerabilities privately — see [SECURITY.md](SECURITY.md). Do not open public issues that include exploit details or sensitive project files.
