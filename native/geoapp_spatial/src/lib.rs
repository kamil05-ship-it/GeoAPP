//! Shared spatial primitives: voxel hash grids, nearest-neighbour, PCA normals / eigen.

use rayon::prelude::*;
use rustc_hash::FxHashMap;
use std::f64::consts::PI;

#[inline]
fn voxel_key(x: f64, y: f64, z: f64, inv: f64) -> (i32, i32, i32) {
    (
        (x * inv).floor() as i32,
        (y * inv).floor() as i32,
        (z * inv).floor() as i32,
    )
}

/// First-hit voxel downsample matching C# `PointCloudIcp.VoxelDownsample` semantics.
/// Writes selected source indices into `out_indices` (capacity `out_cap`), returns count.
pub fn voxel_downsample(
    x: &[f32],
    y: &[f32],
    z: &[f32],
    voxel: f64,
    max_points: i32,
    out_indices: &mut [i32],
) -> i32 {
    let n = x.len().min(y.len()).min(z.len());
    if n == 0 || max_points <= 0 || out_indices.is_empty() {
        return 0;
    }
    let inv = 1.0 / voxel.max(1e-6);
    let cap = (max_points as usize).min(out_indices.len());
    let mut map: FxHashMap<(i32, i32, i32), i32> =
        FxHashMap::with_capacity_and_hasher(cap.min(n), Default::default());
    let mut written = 0usize;
    for i in 0..n {
        let key = voxel_key(x[i] as f64, y[i] as f64, z[i] as f64, inv);
        if map.contains_key(&key) {
            continue;
        }
        map.insert(key, i as i32);
        out_indices[written] = i as i32;
        written += 1;
        if written >= cap {
            break;
        }
    }
    written as i32
}

/// World-space voxel grid: cell → list of point indices.
pub fn build_grid(
    x: &[f32],
    y: &[f32],
    z: &[f32],
    ox: f64,
    oy: f64,
    oz: f64,
    cell: f64,
) -> FxHashMap<(i32, i32, i32), Vec<i32>> {
    let n = x.len().min(y.len()).min(z.len());
    let inv = 1.0 / cell.max(1e-6);
    let mut grid: FxHashMap<(i32, i32, i32), Vec<i32>> =
        FxHashMap::with_capacity_and_hasher(n / 4 + 16, Default::default());
    for i in 0..n {
        let key = voxel_key(ox + x[i] as f64, oy + y[i] as f64, oz + z[i] as f64, inv);
        grid.entry(key).or_insert_with(|| Vec::with_capacity(8)).push(i as i32);
    }
    grid
}

/// 3×3 neighbourhood nearest neighbour (world query). Returns (index, dist²) or None.
pub fn find_nearest(
    grid: &FxHashMap<(i32, i32, i32), Vec<i32>>,
    x: &[f32],
    y: &[f32],
    z: &[f32],
    ox: f64,
    oy: f64,
    oz: f64,
    cell: f64,
    qx: f64,
    qy: f64,
    qz: f64,
) -> Option<(i32, f64)> {
    let cell = cell.max(1e-6);
    let cx = (qx / cell).floor() as i32;
    let cy = (qy / cell).floor() as i32;
    let cz = (qz / cell).floor() as i32;
    let mut best = -1i32;
    let mut best_d2 = f64::INFINITY;
    for dx in -1..=1 {
        for dy in -1..=1 {
            for dz in -1..=1 {
                let Some(list) = grid.get(&(cx + dx, cy + dy, cz + dz)) else {
                    continue;
                };
                for &i in list {
                    let ii = i as usize;
                    let px = ox + x[ii] as f64;
                    let py = oy + y[ii] as f64;
                    let pz = oz + z[ii] as f64;
                    let ddx = px - qx;
                    let ddy = py - qy;
                    let ddz = pz - qz;
                    let d2 = ddx * ddx + ddy * ddy + ddz * ddz;
                    if d2 < best_d2 {
                        best_d2 = d2;
                        best = i;
                    }
                }
            }
        }
    }
    if best >= 0 {
        Some((best, best_d2))
    } else {
        None
    }
}

/// Batch nearest-neighbour for world-space queries.
pub fn find_nearest_batch(
    x: &[f32],
    y: &[f32],
    z: &[f32],
    ox: f64,
    oy: f64,
    oz: f64,
    cell: f64,
    qx: &[f64],
    qy: &[f64],
    qz: &[f64],
    out_idx: &mut [i32],
    out_dist2: &mut [f64],
) -> i32 {
    let qn = qx.len().min(qy.len()).min(qz.len()).min(out_idx.len()).min(out_dist2.len());
    if qn == 0 {
        return 0;
    }
    let grid = build_grid(x, y, z, ox, oy, oz, cell);
    out_idx[..qn]
        .par_iter_mut()
        .zip(out_dist2[..qn].par_iter_mut())
        .enumerate()
        .for_each(|(i, (oi, od))| {
            match find_nearest(&grid, x, y, z, ox, oy, oz, cell, qx[i], qy[i], qz[i]) {
                Some((idx, d2)) => {
                    *oi = idx;
                    *od = d2;
                }
                None => {
                    *oi = -1;
                    *od = f64::INFINITY;
                }
            }
        });
    qn as i32
}

fn estimate_normal_one(
    grid: &FxHashMap<(i32, i32, i32), Vec<i32>>,
    x: &[f32],
    y: &[f32],
    z: &[f32],
    ox: f64,
    oy: f64,
    oz: f64,
    cell: f64,
    index: usize,
) -> (f64, f64, f64) {
    let wx = ox + x[index] as f64;
    let wy = oy + y[index] as f64;
    let wz = oz + z[index] as f64;
    let mut nx = 0.0;
    let mut ny = 0.0;
    let mut nz = 1.0;
    let mut pts: Vec<(f64, f64, f64)> = Vec::with_capacity(24);
    pts.push((wx, wy, wz));
    let cell = cell.max(1e-6);
    let cx = (wx / cell).floor() as i32;
    let cy = (wy / cell).floor() as i32;
    let cz = (wz / cell).floor() as i32;
    'outer: for dx in -1..=1 {
        for dy in -1..=1 {
            for dz in -1..=1 {
                let Some(list) = grid.get(&(cx + dx, cy + dy, cz + dz)) else {
                    continue;
                };
                for &i in list {
                    let ii = i as usize;
                    pts.push((
                        ox + x[ii] as f64,
                        oy + y[ii] as f64,
                        oz + z[ii] as f64,
                    ));
                    if pts.len() >= 24 {
                        break 'outer;
                    }
                }
            }
        }
    }
    if pts.len() < 4 {
        return (nx, ny, nz);
    }
    let inv_n = 1.0 / pts.len() as f64;
    let mut mx = 0.0;
    let mut my = 0.0;
    let mut mz = 0.0;
    for &(px, py, pz) in &pts {
        mx += px;
        my += py;
        mz += pz;
    }
    mx *= inv_n;
    my *= inv_n;
    mz *= inv_n;
    let mut cxx = 0.0;
    let mut cxy = 0.0;
    let mut cxz = 0.0;
    let mut cyy = 0.0;
    let mut cyz = 0.0;
    let mut czz = 0.0;
    for &(px, py, pz) in &pts {
        let dx = px - mx;
        let dy = py - my;
        let dz = pz - mz;
        cxx += dx * dx;
        cxy += dx * dy;
        cxz += dx * dz;
        cyy += dy * dy;
        cyz += dy * dz;
        czz += dz * dz;
    }
    let eps = 1e-6 * (cxx + cyy + czz + 1e-9);
    let a00 = cxx + eps;
    let a01 = cxy;
    let a02 = cxz;
    let a11 = cyy + eps;
    let a12 = cyz;
    let a22 = czz + eps;
    nx = 0.0;
    ny = 0.0;
    nz = 1.0;
    for _ in 0..10 {
        let l00 = a00.max(1e-18).sqrt();
        let l10 = a01 / l00;
        let l20 = a02 / l00;
        let l11 = (a11 - l10 * l10).max(1e-18).sqrt();
        let l21 = (a12 - l10 * l20) / l11;
        let l22 = (a22 - l20 * l20 - l21 * l21).max(1e-18).sqrt();
        let y0 = nx / l00;
        let y1 = (ny - l10 * y0) / l11;
        let y2 = (nz - l20 * y0 - l21 * y1) / l22;
        let v2 = y2 / l22;
        let v1 = (y1 - l21 * v2) / l11;
        let v0 = (y0 - l10 * v1 - l20 * v2) / l00;
        let nlen = (v0 * v0 + v1 * v1 + v2 * v2).sqrt() + 1e-12;
        nx = v0 / nlen;
        ny = v1 / nlen;
        nz = v2 / nlen;
    }
    if nz < 0.0 {
        nx = -nx;
        ny = -ny;
        nz = -nz;
    }
    (nx, ny, nz)
}

/// Estimate surface normals for every point (parallel).
pub fn estimate_normals(
    x: &[f32],
    y: &[f32],
    z: &[f32],
    ox: f64,
    oy: f64,
    oz: f64,
    cell: f64,
    out_nx: &mut [f64],
    out_ny: &mut [f64],
    out_nz: &mut [f64],
) -> i32 {
    let n = x
        .len()
        .min(y.len())
        .min(z.len())
        .min(out_nx.len())
        .min(out_ny.len())
        .min(out_nz.len());
    if n == 0 {
        return 0;
    }
    let grid = build_grid(x, y, z, ox, oy, oz, cell);
    let normals: Vec<(f64, f64, f64)> = (0..n)
        .into_par_iter()
        .map(|i| estimate_normal_one(&grid, x, y, z, ox, oy, oz, cell, i))
        .collect();
    for (i, (a, b, c)) in normals.into_iter().enumerate() {
        out_nx[i] = a;
        out_ny[i] = b;
        out_nz[i] = c;
    }
    n as i32
}

fn sort3(a: &mut f64, b: &mut f64, c: &mut f64) {
    if *a > *b {
        std::mem::swap(a, b);
    }
    if *b > *c {
        std::mem::swap(b, c);
    }
    if *a > *b {
        std::mem::swap(a, b);
    }
}

/// Analytical eigenvalues of symmetric 3×3 (ascending). Matches C# TryEigenvalues3x3.
pub fn eigenvalues_3x3(
    a00: f64,
    a01: f64,
    a02: f64,
    a11: f64,
    a12: f64,
    a22: f64,
) -> Option<(f64, f64, f64)> {
    let p1 = a01 * a01 + a02 * a02 + a12 * a12;
    if p1 < 1e-18 {
        let mut l0 = a00;
        let mut l1 = a11;
        let mut l2 = a22;
        sort3(&mut l0, &mut l1, &mut l2);
        return Some((l0, l1, l2));
    }
    let q = (a00 + a11 + a22) / 3.0;
    let a00q = a00 - q;
    let a11q = a11 - q;
    let a22q = a22 - q;
    let p2 = a00q * a00q + a11q * a11q + a22q * a22q + 2.0 * p1;
    let p = (p2 / 6.0).sqrt();
    if p < 1e-15 {
        return Some((q, q, q));
    }
    let inv_p = 1.0 / p;
    let b00 = a00q * inv_p;
    let b11 = a11q * inv_p;
    let b22 = a22q * inv_p;
    let b01 = a01 * inv_p;
    let b02 = a02 * inv_p;
    let b12 = a12 * inv_p;
    let mut r = 0.5
        * (b00 * (b11 * b22 - b12 * b12) - b01 * (b01 * b22 - b12 * b02)
            + b02 * (b01 * b12 - b11 * b02));
    r = r.clamp(-1.0, 1.0);
    let phi = r.acos() / 3.0;
    let mut l2 = q + 2.0 * p * phi.cos();
    let mut l0 = q + 2.0 * p * (phi + 2.0 * PI / 3.0).cos();
    let mut l1 = 3.0 * q - l2 - l0;
    sort3(&mut l0, &mut l1, &mut l2);
    if l0 < 0.0 {
        l0 = 0.0;
    }
    if l1 < 0.0 {
        l1 = 0.0;
    }
    if l2 < 0.0 {
        l2 = 0.0;
    }
    Some((l0, l1, l2))
}

/// Voxel-hash neighbourhood PCA features (planarity / linearity / scattering).
/// Matches C# `PointCloudClassifier.ComputeEigenFeatures` semantics.
pub fn eigen_features(
    x: &[f32],
    y: &[f32],
    z: &[f32],
    ox: f64,
    oy: f64,
    _oz: f64,
    min_x: f64,
    min_y: f64,
    max_x: f64,
    max_y: f64,
    neighbor_cell: f64,
    out_planarity: &mut [f32],
    out_linearity: &mut [f32],
    out_scattering: &mut [f32],
) -> i32 {
    let n = x
        .len()
        .min(y.len())
        .min(z.len())
        .min(out_planarity.len())
        .min(out_linearity.len())
        .min(out_scattering.len());
    if n == 0 {
        return 0;
    }
    out_planarity[..n].fill(0.33);
    out_linearity[..n].fill(0.33);
    out_scattering[..n].fill(0.33);
    if n < 20 {
        return n as i32;
    }

    let mut cell = neighbor_cell.max(0.75);
    let mut w = ((max_x - min_x) / cell).ceil().max(1.0) as i32 + 1;
    let mut h = ((max_y - min_y) / cell).ceil().max(1.0) as i32 + 1;
    while (w as i64) * (h as i64) > 2_500_000 {
        cell *= 1.4;
        w = ((max_x - min_x) / cell).ceil().max(1.0) as i32 + 1;
        h = ((max_y - min_y) / cell).ceil().max(1.0) as i32 + 1;
    }
    let wu = w as usize;
    let hu = h as usize;
    const CAP: usize = 48;
    let mut buckets: Vec<Option<Vec<i32>>> = (0..wu * hu).map(|_| None).collect();
    let stride = (n / 400_000).max(1);
    for i in (0..n).step_by(stride) {
        let ix = ((ox + x[i] as f64 - min_x) / cell) as i32;
        let iy = ((oy + y[i] as f64 - min_y) / cell) as i32;
        if ix < 0 || iy < 0 || ix >= w || iy >= h {
            continue;
        }
        let idx = iy as usize * wu + ix as usize;
        let bucket = buckets[idx].get_or_insert_with(|| Vec::with_capacity(CAP));
        if bucket.len() < CAP {
            bucket.push(i as i32);
        }
    }

    let mut cell_plan = vec![0.33f32; wu * hu];
    let mut cell_lin = vec![0.33f32; wu * hu];
    let mut cell_scat = vec![0.33f32; wu * hu];

    let cells: Vec<(usize, usize)> = (0..hu)
        .flat_map(|iy| (0..wu).map(move |ix| (ix, iy)))
        .collect();

    let results: Vec<(usize, f32, f32, f32)> = cells
        .into_par_iter()
        .filter_map(|(ix, iy)| {
            let cidx = iy * wu + ix;
            let mut nbr: Vec<i32> = Vec::with_capacity(CAP * 9);
            for dy in -1i32..=1 {
                for dx in -1i32..=1 {
                    let nx = ix as i32 + dx;
                    let ny = iy as i32 + dy;
                    if nx < 0 || ny < 0 || nx >= w || ny >= h {
                        continue;
                    }
                    if let Some(ref buck) = buckets[ny as usize * wu + nx as usize] {
                        nbr.extend_from_slice(buck);
                    }
                }
            }
            if nbr.len() < 8 {
                return None;
            }
            let k = nbr.len() as f64;
            let mut mx = 0.0;
            let mut my = 0.0;
            let mut mz = 0.0;
            for &pi in &nbr {
                let p = pi as usize;
                mx += x[p] as f64;
                my += y[p] as f64;
                mz += z[p] as f64;
            }
            mx /= k;
            my /= k;
            mz /= k;
            let mut cxx = 0.0;
            let mut cxy = 0.0;
            let mut cxz = 0.0;
            let mut cyy = 0.0;
            let mut cyz = 0.0;
            let mut czz = 0.0;
            for &pi in &nbr {
                let p = pi as usize;
                let dxv = x[p] as f64 - mx;
                let dyv = y[p] as f64 - my;
                let dzv = z[p] as f64 - mz;
                cxx += dxv * dxv;
                cxy += dxv * dyv;
                cxz += dxv * dzv;
                cyy += dyv * dyv;
                cyz += dyv * dzv;
                czz += dzv * dzv;
            }
            let inv = 1.0 / k;
            cxx *= inv;
            cxy *= inv;
            cxz *= inv;
            cyy *= inv;
            cyz *= inv;
            czz *= inv;
            let (l0, l1, l2) = eigenvalues_3x3(cxx, cxy, cxz, cyy, cyz, czz)?;
            let sum = l0 + l1 + l2;
            if sum < 1e-12 {
                return None;
            }
            Some((
                cidx,
                ((l1 - l0) / sum) as f32,
                ((l2 - l1) / sum) as f32,
                (l0 / sum) as f32,
            ))
        })
        .collect();

    for (cidx, p, l, s) in results {
        cell_plan[cidx] = p;
        cell_lin[cidx] = l;
        cell_scat[cidx] = s;
    }

    for i in 0..n {
        let ix = ((ox + x[i] as f64 - min_x) / cell) as i32;
        let iy = ((oy + y[i] as f64 - min_y) / cell) as i32;
        if ix < 0 || iy < 0 || ix >= w || iy >= h {
            continue;
        }
        let cidx = iy as usize * wu + ix as usize;
        out_planarity[i] = cell_plan[cidx];
        out_linearity[i] = cell_lin[cidx];
        out_scattering[i] = cell_scat[cidx];
    }
    n as i32
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn voxel_first_hit() {
        let x = [0.0f32, 0.1, 1.0];
        let y = [0.0f32, 0.1, 0.0];
        let z = [0.0f32, 0.0, 0.0];
        let mut out = [0i32; 8];
        let n = voxel_downsample(&x, &y, &z, 0.5, 10, &mut out);
        assert_eq!(n, 2);
        assert_eq!(out[0], 0);
        assert_eq!(out[1], 2);
    }
}
