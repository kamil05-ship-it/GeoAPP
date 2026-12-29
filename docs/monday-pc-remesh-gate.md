# Monday PC remesh gate (measurement hooks)

Europe/Warsaw. PC is off until Monday. **No Phase1 PC gate before then.** GEO-246 stays open. Do **not** claim 0193 PASS from this playbook or from a remesh log line.

Host: `DESKTOP-N1QIVS3`. PreferRawMrpRemesh stays **ON**. Product cloud is raw lidar × MRP, not `scan_lio` compose.

This file is the Monday run list for the PC-measurement PR. Deskew formula, intensity filter, and spray stay unchanged until stamps and one primary are measured.

## 1. Power PC

1. Power on `DESKTOP-N1QIVS3` and wait for the self-hosted worker / desktop session.
2. Confirm `F:` is mounted.
3. Check out the measurement-hooks branch (or `main` after it lands). Expect GeoAPP **0.8.75+** hooks on top of 0.8.74 remesh.
4. Do not start 0194/0195 yet.

## 2. Inventory remaining [PC / prawdziwy skan] datasets

```text
dotnet run --project tools/Phase1Cycles -c Release -- --pc-scan-inventory
```

Items without data stay `NEED_PC_OR_DATA`. Do not treat 0193 handheld as proof for vehicle, rail, boat, TLS, ALS, or photogrammetry.

## 3. Finish MRP soft extract on F: (read-only)

Finish the unfinished extract of algorithms/params only (no pirate-copy of binaries into the repo). Folders:

| Soft / pubs | Primary | Duplicate |
|-------------|---------|-----------|
| **0100** | `F:\New folder (2)\Magister\PRACA MAGISTERSKA\0100` | `F:\New folder (2)\PRACA MAGISTERSKA\0100` |
| **0.43** | `F:\New folder (2)\Magister\PRACA MAGISTERSKA\0.43` | `F:\New folder (2)\PRACA MAGISTERSKA\0.43` |
| **bedkowski artykuły** | `F:\New folder (2)\Magister\PRACA MAGISTERSKA\bedkowski artykuły` | `F:\New folder (2)\PRACA MAGISTERSKA\bedkowski artykuły` |

Capture UI/param strings that affect undistort: `use_uniform_point_timestamps`, IMU preintegration, XY 0.3–70.

## 4. Measure 0193 stamps (do not change the formula)

Gold scan:

`F:\New folder (2)\Skany poskladane\11.12.2025\13.20-14.20\continousScanning_0193`

```text
dotnet run --project tools/Phase1Cycles -c Release -- --extract-stamps --folder "F:\New folder (2)\Skany poskladane\11.12.2025\13.20-14.20\continousScanning_0193" --out internal/hdm-soft-deskew-stamps.md
```

Record, for a few paired `lidarNNNN.laz` + `imuNNNN.csv`:

- lidar `gps_time` min / max / median Δt (expect **seconds**, LiDAR clock)
- IMU `timestamp` min / max / median Δt (expect **nanoseconds**)
- IMU `/1e9` vs lidar seconds: overlap? constant offset?
- epoch: boot-relative vs Unix (`timestampUnix` if present)
- whether any raw `gps_time` looks like nanoseconds
- gold sesja `lio_result` version (`HDMapping_params_*.toml` from [HDMapping](https://github.com/MapsHD/HDMapping)) and whether gold looks like step1 or step2
- `scan_lio` `gps_time` units (expect nanoseconds)

If the measurement disagrees with the 0.8.72–0.8.74 assumption (lidar seconds, IMU ns), change **only** unit/overlap conversion after that extract. Do not rewrite the deskew formula in the same pass.

## 5. One primary: native `|Δt|≤0.01` then A/B uniform

```text
dotnet run --project tools/Phase1Cycles -c Release -- --measure-0193-primary --folder "F:\New folder (2)\Skany poskladane\11.12.2025\13.20-14.20\continousScanning_0193"
```

- Report native hit/drop **without** treating uniform times as a clock repair.
- A/B native vs uniform on the wall vs local `scan_lio`, not on the `deskew=` counter.
- NN-RMSE is not sharpness.

Intensity filter 0.02 and spray stay on until one primary matches `scan_lio`. That decision is a later PC step; this PR does not flip those filters.

## 6. Gate **0193 only**, remesh before global refine

```text
dotnet run --project tools/Phase1Cycles -c Release -- --gate-0193-remesh --folder "F:\New folder (2)\Skany poskladane\11.12.2025\13.20-14.20\continousScanning_0193" --out %TEMP%\geoapp-gate-0193
```

1. Command refuses `continousScanning_0194` / `0195` unless `--0193-verdict` points at a file with `status=PASS`.
2. Remesh uses PreferRawMrpRemesh ON. Pose-graph / Hybrid is not the sharpness path.
3. Verdict file is written as `status=PENDING_VISUAL` and `claim=NOT_PASS`.
4. Judge overlay + whole-cloud sharpness vs referencja `scan_lio` (parking-wings, wing-wall, mid-wing, fullsite). Same bar as prior PC gates.
5. Optional second algorithm on the same raw folder:

```text
dotnet run --project tools/Phase1Cycles -c Release -- --compare-0193-algos --folder "F:\New folder (2)\Skany poskladane\11.12.2025\13.20-14.20\continousScanning_0193"
```

Judge sharpness separately from trajectory error.

Keep GEO-246 open unless 0193 actually PASSes after visual review.

## 7. 0194 / 0195 only after 0193 PASS

If 0193 FAIL: stop. Do not run 0194/0195. Do not show SBS to Kamil.

If 0193 PASS: run 0194 then 0195 with the same remesh path.

## 8. Other checklist PC items (need their own data)

Run only when that dataset exists. None of these is 0193 PASS.

- Vehicle raw drive; photo–cloud 2D–3D after lidar–camera calibration
- UAS-LiDAR with GCP; joint photo+lidar block before fusion (after sharp lidar cloud, or a separate photo flight)
- ALS RTK campaign: error per strip and cover; ALS vs aerotriangulation
- Rail scan vs TLS ballast; span TLS+photos residuals
- Boat scan + TLS/drone fill; echosounder pose/sound speed if present
- TLS check on a known object; two TLS epochs (motion vs noise)
- Real TLS station metric A/B
- Photogrammetry flight GCP residuals; SfM vs TLS only with coverage and GCP
- DSM RMSE per cover; DSM photo vs DSM lidar on forest and road (no silent fusion)

## 9. SBS and PC off

Show Kamil side-by-side crops **only on PASS**. On FAIL, keep SBS internal.

After a true sharpness PASS (0193, then 0194/0195): wipe temp assemble outputs, Phase1Cycles scratch, and large LAZ/crops from the gate; keep the tiny verdict. Then shut down `DESKTOP-N1QIVS3`.

On FAIL: wipe temps the same way. Do not treat a log line as PASS.
