# geoapp_kernels

Rust cdylib for GeoAPP spatial hot paths (voxel downsample, grid NN, normals, eigen features, OrbLite Harris/BRIEF/Hamming).

## Build

```bash
./build.sh              # host RID → out/<rid>/
./build.sh linux-x64
./build.sh win-x64      # on Windows (or CI)
```

## Enable

```bash
export GEOAPP_NATIVE_KERNELS=1
```

Without the flag, C# implementations run unchanged.

## Layout

| Crate | Role |
|---|---|
| `geoapp_spatial` | Shared voxel-hash + kNN + PCA |
| `geoapp_kernels` | `cdylib` FFI (`libgeoapp_kernels.so` / `geoapp_kernels.dll`) |

C# bridge: `Services/PointCloud/GeoAppKernelsNative.cs` (not under `Gpu/`, so Linux RID keeps it).
