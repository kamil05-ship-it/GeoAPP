//! GeoAPP native kernels — FFI surface for P/Invoke (`geoapp_kernels` / `libgeoapp_kernels`).

mod brief_pattern;

use brief_pattern::BRIEF_PATTERN;
use geoapp_spatial;
use std::slice;

pub const ABI_VERSION: i32 = 1;

#[no_mangle]
pub extern "C" fn geoapp_kernels_abi_version() -> i32 {
    ABI_VERSION
}

#[inline]
unsafe fn f32_slice<'a>(ptr: *const f32, n: i32) -> &'a [f32] {
    if ptr.is_null() || n <= 0 {
        &[]
    } else {
        slice::from_raw_parts(ptr, n as usize)
    }
}

#[inline]
unsafe fn f32_slice_mut<'a>(ptr: *mut f32, n: i32) -> &'a mut [f32] {
    if ptr.is_null() || n <= 0 {
        &mut []
    } else {
        slice::from_raw_parts_mut(ptr, n as usize)
    }
}

#[inline]
unsafe fn f64_slice<'a>(ptr: *const f64, n: i32) -> &'a [f64] {
    if ptr.is_null() || n <= 0 {
        &[]
    } else {
        slice::from_raw_parts(ptr, n as usize)
    }
}

#[inline]
unsafe fn f64_slice_mut<'a>(ptr: *mut f64, n: i32) -> &'a mut [f64] {
    if ptr.is_null() || n <= 0 {
        &mut []
    } else {
        slice::from_raw_parts_mut(ptr, n as usize)
    }
}

#[inline]
unsafe fn i32_slice_mut<'a>(ptr: *mut i32, n: i32) -> &'a mut [i32] {
    if ptr.is_null() || n <= 0 {
        &mut []
    } else {
        slice::from_raw_parts_mut(ptr, n as usize)
    }
}

/// Voxel downsample → selected indices (first point per voxel).
#[no_mangle]
pub unsafe extern "C" fn geoapp_voxel_downsample(
    x: *const f32,
    y: *const f32,
    z: *const f32,
    count: i32,
    voxel: f64,
    max_points: i32,
    out_indices: *mut i32,
    out_cap: i32,
) -> i32 {
    let xs = f32_slice(x, count);
    let ys = f32_slice(y, count);
    let zs = f32_slice(z, count);
    let out = i32_slice_mut(out_indices, out_cap);
    geoapp_spatial::voxel_downsample(xs, ys, zs, voxel, max_points, out)
}

/// Estimate normals for all points (world = origin + local SoA).
#[no_mangle]
pub unsafe extern "C" fn geoapp_estimate_normals(
    x: *const f32,
    y: *const f32,
    z: *const f32,
    ox: f64,
    oy: f64,
    oz: f64,
    count: i32,
    cell: f64,
    out_nx: *mut f64,
    out_ny: *mut f64,
    out_nz: *mut f64,
) -> i32 {
    let xs = f32_slice(x, count);
    let ys = f32_slice(y, count);
    let zs = f32_slice(z, count);
    let nx = f64_slice_mut(out_nx, count);
    let ny = f64_slice_mut(out_ny, count);
    let nz = f64_slice_mut(out_nz, count);
    geoapp_spatial::estimate_normals(xs, ys, zs, ox, oy, oz, cell, nx, ny, nz)
}

/// Batch nearest neighbour for world-space queries against a cloud.
#[no_mangle]
pub unsafe extern "C" fn geoapp_find_nearest_batch(
    cloud_x: *const f32,
    cloud_y: *const f32,
    cloud_z: *const f32,
    ox: f64,
    oy: f64,
    oz: f64,
    cloud_count: i32,
    cell: f64,
    qx: *const f64,
    qy: *const f64,
    qz: *const f64,
    query_count: i32,
    out_idx: *mut i32,
    out_dist2: *mut f64,
) -> i32 {
    let xs = f32_slice(cloud_x, cloud_count);
    let ys = f32_slice(cloud_y, cloud_count);
    let zs = f32_slice(cloud_z, cloud_count);
    let qxs = f64_slice(qx, query_count);
    let qys = f64_slice(qy, query_count);
    let qzs = f64_slice(qz, query_count);
    let oi = i32_slice_mut(out_idx, query_count);
    let od = f64_slice_mut(out_dist2, query_count);
    geoapp_spatial::find_nearest_batch(xs, ys, zs, ox, oy, oz, cell, qxs, qys, qzs, oi, od)
}

/// Eigen features (planarity / linearity / scattering) for full cloud.
#[no_mangle]
pub unsafe extern "C" fn geoapp_eigen_features(
    x: *const f32,
    y: *const f32,
    z: *const f32,
    ox: f64,
    oy: f64,
    oz: f64,
    count: i32,
    min_x: f64,
    min_y: f64,
    max_x: f64,
    max_y: f64,
    neighbor_cell: f64,
    out_planarity: *mut f32,
    out_linearity: *mut f32,
    out_scattering: *mut f32,
) -> i32 {
    let xs = f32_slice(x, count);
    let ys = f32_slice(y, count);
    let zs = f32_slice(z, count);
    let op = f32_slice_mut(out_planarity, count);
    let ol = f32_slice_mut(out_linearity, count);
    let os = f32_slice_mut(out_scattering, count);
    geoapp_spatial::eigen_features(
        xs,
        ys,
        zs,
        ox,
        oy,
        oz,
        min_x,
        min_y,
        max_x,
        max_y,
        neighbor_cell,
        op,
        ol,
        os,
    )
}

// ── OrbLite: Harris + BRIEF + Hamming ──────────────────────────────────────

#[inline]
fn clamp_i(v: i32, lo: i32, hi: i32) -> i32 {
    if v < lo {
        lo
    } else if v > hi {
        hi
    } else {
        v
    }
}

/// Harris corners → out_x/y/score. Returns number of keypoints written.
#[no_mangle]
pub unsafe extern "C" fn geoapp_harris_detect(
    px: *const u8,
    w: i32,
    h: i32,
    max_features: i32,
    out_x: *mut f32,
    out_y: *mut f32,
    out_score: *mut f32,
) -> i32 {
    if px.is_null() || w < 8 || h < 8 || max_features <= 0 {
        return 0;
    }
    let w = w as usize;
    let h = h as usize;
    let max_features = max_features as usize;
    let pixels = slice::from_raw_parts(px, w * h);
    let ox = f32_slice_mut(out_x, max_features as i32);
    let oy = f32_slice_mut(out_y, max_features as i32);
    let os = f32_slice_mut(out_score, max_features as i32);

    let mut gx = vec![0f32; w * h];
    let mut gy = vec![0f32; w * h];
    for y in 1..h - 1 {
        for x in 1..w - 1 {
            let i = y * w + x;
            gx[i] = pixels[i + 1] as f32 - pixels[i - 1] as f32;
            gy[i] = pixels[i + w] as f32 - pixels[i - w] as f32;
        }
    }

    let mut resp = vec![0f32; w * h];
    const K: f32 = 0.04;
    const R: isize = 2;
    for y in R as usize..h - R as usize {
        for x in R as usize..w - R as usize {
            let mut ixx = 0f32;
            let mut iyy = 0f32;
            let mut ixy = 0f32;
            for dy in -R..=R {
                for dx in -R..=R {
                    let i = ((y as isize + dy) as usize) * w + (x as isize + dx) as usize;
                    let gxv = gx[i];
                    let gyv = gy[i];
                    ixx += gxv * gxv;
                    iyy += gyv * gyv;
                    ixy += gxv * gyv;
                }
            }
            let det = ixx * iyy - ixy * ixy;
            let trace = ixx + iyy;
            resp[y * w + x] = det - K * trace * trace;
        }
    }

    let mut candidates: Vec<(f32, f32, f32)> = Vec::with_capacity(max_features * 2);
    const NMS: isize = 5;
    const THRESHOLD: f32 = 5e3;
    for y in NMS as usize..h - NMS as usize {
        for x in NMS as usize..w - NMS as usize {
            let v = resp[y * w + x];
            if v < THRESHOLD {
                continue;
            }
            let mut is_max = true;
            'nms: for dy in -NMS..=NMS {
                for dx in -NMS..=NMS {
                    if dx == 0 && dy == 0 {
                        continue;
                    }
                    let ni = ((y as isize + dy) as usize) * w + (x as isize + dx) as usize;
                    if resp[ni] >= v {
                        is_max = false;
                        break 'nms;
                    }
                }
            }
            if is_max {
                candidates.push((x as f32, y as f32, v));
            }
        }
    }
    candidates.sort_by(|a, b| b.2.partial_cmp(&a.2).unwrap_or(std::cmp::Ordering::Equal));
    let n = candidates.len().min(max_features).min(ox.len()).min(oy.len()).min(os.len());
    for i in 0..n {
        ox[i] = candidates[i].0;
        oy[i] = candidates[i].1;
        os[i] = candidates[i].2;
    }
    n as i32
}

fn compute_brief(pixels: &[u8], w: usize, h: usize, fx: f32, fy: f32, dest: &mut [u64]) {
    let cx = fx.round() as i32;
    let cy = fy.round() as i32;
    let wi = w as i32;
    let hi = h as i32;
    for word in 0..4 {
        let mut bits = 0u64;
        for b in 0..64 {
            let (dx1, dy1) = BRIEF_PATTERN[word * 64 + b];
            let (dx2, dy2) = BRIEF_PATTERN[(word * 64 + b + 37) % BRIEF_PATTERN.len()];
            let x1 = clamp_i(cx + dx1 as i32, 0, wi - 1) as usize;
            let y1 = clamp_i(cy + dy1 as i32, 0, hi - 1) as usize;
            let x2 = clamp_i(cx + dx2 as i32, 0, wi - 1) as usize;
            let y2 = clamp_i(cy + dy2 as i32, 0, hi - 1) as usize;
            if pixels[y1 * w + x1] < pixels[y2 * w + x2] {
                bits |= 1u64 << b;
            }
        }
        dest[word] = bits;
    }
}

/// BRIEF descriptors (4×u64 = 256 bit) for keypoints. out_desc length = n * 4.
#[no_mangle]
pub unsafe extern "C" fn geoapp_brief_compute(
    px: *const u8,
    w: i32,
    h: i32,
    kx: *const f32,
    ky: *const f32,
    n: i32,
    out_desc: *mut u64,
) -> i32 {
    if px.is_null() || kx.is_null() || ky.is_null() || out_desc.is_null() || w < 1 || h < 1 || n <= 0
    {
        return 0;
    }
    let w = w as usize;
    let h = h as usize;
    let n = n as usize;
    let pixels = slice::from_raw_parts(px, w * h);
    let xs = slice::from_raw_parts(kx, n);
    let ys = slice::from_raw_parts(ky, n);
    let desc = slice::from_raw_parts_mut(out_desc, n * 4);
    // Sequential is fine — BRIEF per keypoint is cheap vs Harris.
    for i in 0..n {
        compute_brief(pixels, w, h, xs[i], ys[i], &mut desc[i * 4..i * 4 + 4]);
    }
    n as i32
}

#[inline]
fn hamming_words(a: &[u64], b: &[u64], words: usize) -> i32 {
    let mut d = 0i32;
    for i in 0..words {
        d += (a[i] ^ b[i]).count_ones() as i32;
    }
    d
}

/// Mutual-exclusive greedy Hamming match (ratio test). Returns match count.
#[no_mangle]
pub unsafe extern "C" fn geoapp_hamming_match(
    a_desc: *const u64,
    a_n: i32,
    b_desc: *const u64,
    b_n: i32,
    words: i32,
    max_dist: i32,
    ratio: f64,
    out_i: *mut i32,
    out_j: *mut i32,
    out_dist: *mut i32,
    out_cap: i32,
) -> i32 {
    if a_desc.is_null()
        || b_desc.is_null()
        || words <= 0
        || a_n <= 0
        || b_n <= 0
        || out_cap <= 0
        || out_i.is_null()
    {
        return 0;
    }
    let words = words as usize;
    let a_n = a_n as usize;
    let b_n = b_n as usize;
    let a = slice::from_raw_parts(a_desc, a_n * words);
    let b = slice::from_raw_parts(b_desc, b_n * words);
    let oi = i32_slice_mut(out_i, out_cap);
    let oj = i32_slice_mut(out_j, out_cap);
    let od = i32_slice_mut(out_dist, out_cap);

    let mut used_b = vec![false; b_n];
    let mut written = 0usize;
    for i in 0..a_n {
        if written >= oi.len() {
            break;
        }
        let mut best = i32::MAX;
        let mut second = i32::MAX;
        let mut best_j = -1i32;
        let ai = &a[i * words..(i + 1) * words];
        for j in 0..b_n {
            let bj = &b[j * words..(j + 1) * words];
            let d = hamming_words(ai, bj, words);
            if d < best {
                second = best;
                best = d;
                best_j = j as i32;
            } else if d < second {
                second = d;
            }
        }
        if best_j < 0 || best > max_dist {
            continue;
        }
        if second < i32::MAX && (best as f64) > ratio * (second as f64) {
            continue;
        }
        let bj = best_j as usize;
        if used_b[bj] {
            continue;
        }
        used_b[bj] = true;
        oi[written] = i as i32;
        oj[written] = best_j;
        od[written] = best;
        written += 1;
    }
    written as i32
}
