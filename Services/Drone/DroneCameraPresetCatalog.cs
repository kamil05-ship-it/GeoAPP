using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.Drone;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Katalog znanych kamer drone/photogrammetry (kalibracja).
/// Nie zawiera presetów skanerów LiDAR — te są osobnym modelem poza tym PR.
/// </summary>
public static class DroneCameraPresetCatalog
{
    private static readonly Lazy<IReadOnlyList<DroneCameraPreset>> LazyAll = new(Build);

    public static IReadOnlyList<DroneCameraPreset> All => LazyAll.Value;

    public static DroneCameraPreset? FindById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        return All.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<DroneCameraPreset> ListByVendor(string? vendor)
    {
        if (string.IsNullOrWhiteSpace(vendor)) return All;
        return All.Where(p => p.Vendor.Equals(vendor, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private static IReadOnlyList<DroneCameraPreset> Build()
    {
        // Wartości: typowe specyfikacje producentów / baza fotogrametryczna (przybliżenia fabryczne).
        // Distortion stubs = 0 (idealny Brown) — do refine w bundle; rolling shutter wg typu matrycy.
        var list = new List<DroneCameraPreset>
        {
            // —— DJI RGB ——
            P("dji-fc6310", "DJI Phantom 4 Pro (FC6310)", "DJI", DroneImagingKind.Rgb,
                tokens: ["fc6310", "phantom 4 pro", "phantom4pro"],
                fl: 8.8, fl35: 24, sw: 13.2, sh: 8.8, pitch: 2.41, w: 5472, h: 3648,
                rs: true, rsMs: 30, alt: 80),
            P("dji-fc6310r", "DJI Phantom 4 RTK (FC6310R)", "DJI", DroneImagingKind.Rgb,
                tokens: ["fc6310r", "phantom 4 rtk", "p4rtk"],
                fl: 8.8, fl35: 24, sw: 13.2, sh: 8.8, pitch: 2.41, w: 5472, h: 3648,
                rs: true, rsMs: 30, alt: 80),
            P("dji-l1d-20c", "DJI Mavic 2 Pro Hasselblad (L1D-20c)", "DJI", DroneImagingKind.Rgb,
                tokens: ["l1d-20c", "l1d20c", "mavic 2 pro", "mavic2pro"],
                fl: 10.26, fl35: 28, sw: 13.2, sh: 8.8, pitch: 2.4, w: 5472, h: 3648,
                rs: true, rsMs: 33, alt: 70),
            P("dji-fc220", "DJI Mavic Pro (FC220)", "DJI", DroneImagingKind.Rgb,
                tokens: ["fc220", "mavic pro", "mavicpro"],
                fl: 4.73, fl35: 26, sw: 6.17, sh: 4.55, pitch: 1.55, w: 4000, h: 3000,
                rs: true, rsMs: 35, alt: 60),
            P("dji-fc3170", "DJI Mavic Air 2 (FC3170)", "DJI", DroneImagingKind.Rgb,
                tokens: ["fc3170", "mavic air 2", "mavicair2"],
                fl: 4.5, fl35: 24, sw: 6.4, sh: 4.8, pitch: 1.6, w: 8000, h: 6000,
                rs: true, rsMs: 35, alt: 60),
            P("dji-fc4370", "DJI Air 2S (FC4370)", "DJI", DroneImagingKind.Rgb,
                tokens: ["fc4370", "air 2s", "air2s"],
                fl: 8.38, fl35: 22, sw: 13.2, sh: 8.8, pitch: 2.4, w: 5472, h: 3648,
                rs: true, rsMs: 32, alt: 70),
            P("dji-fc3582", "DJI Mini 3 Pro (FC3582)", "DJI", DroneImagingKind.Rgb,
                tokens: ["fc3582", "mini 3 pro", "mini3pro"],
                fl: 6.72, fl35: 24, sw: 9.7, sh: 7.3, pitch: 2.4, w: 8064, h: 6048,
                rs: true, rsMs: 35, alt: 50),
            P("dji-fc7303", "DJI Mavic 3 (Hasselblad 4/3)", "DJI", DroneImagingKind.Rgb,
                tokens: ["fc7303", "mavic 3", "mavic3", "hasselblad l2d"],
                fl: 12.29, fl35: 24, sw: 17.3, sh: 13.0, pitch: 3.3, w: 5280, h: 3956,
                rs: true, rsMs: 28, alt: 80),
            P("dji-m3e", "DJI Mavic 3 Enterprise (wide)", "DJI", DroneImagingKind.Rgb,
                tokens: ["mavic 3 enterprise", "mavic 3e", "m3e", "fc6290"],
                fl: 12.29, fl35: 24, sw: 17.3, sh: 13.0, pitch: 3.3, w: 5280, h: 3956,
                rs: true, rsMs: 28, alt: 80),
            P("dji-zenmuse-p1-35", "DJI Zenmuse P1 35 mm", "DJI", DroneImagingKind.Rgb,
                tokens: ["zenmuse p1", "p1 35", "dl-35", "dl35"],
                fl: 35.0, fl35: 35, sw: 35.9, sh: 24.0, pitch: 4.4, w: 8192, h: 5460,
                rs: false, alt: 100, notes: "Full-frame; często global shutter."),
            P("dji-zenmuse-p1-50", "DJI Zenmuse P1 50 mm", "DJI", DroneImagingKind.Rgb,
                tokens: ["p1 50", "dl-50", "dl50"],
                fl: 50.0, fl35: 50, sw: 35.9, sh: 24.0, pitch: 4.4, w: 8192, h: 5460,
                rs: false, alt: 120),
            P("dji-zenmuse-x7", "DJI Zenmuse X7 (Super 35)", "DJI", DroneImagingKind.Rgb,
                tokens: ["zenmuse x7", "x7", "dl-s35"],
                fl: 24.0, fl35: 35, sw: 23.5, sh: 15.7, pitch: 3.91, w: 6016, h: 4008,
                rs: true, rsMs: 25, alt: 90),
            P("dji-fc3411", "DJI Mini 2 / Air (FC3411 family)", "DJI", DroneImagingKind.Rgb,
                tokens: ["fc3411", "mini 2", "mini2"],
                fl: 4.49, fl35: 24, sw: 6.4, sh: 4.8, pitch: 1.6, w: 4000, h: 3000,
                rs: true, rsMs: 35, alt: 50),

            // —— DJI Multispectral ——
            P("dji-p4m", "DJI Phantom 4 Multispectral", "DJI", DroneImagingKind.Multispectral,
                tokens: ["phantom 4 multispectral", "p4m", "p4 multispectral", "fc6360"],
                fl: 5.74, fl35: 40, sw: 4.8, sh: 3.6, pitch: 3.75, w: 1600, h: 1300,
                rs: true, rsMs: 40, alt: 80,
                bands: "G/R/RE/NIR + RGB"),
            P("dji-m3m", "DJI Mavic 3 Multispectral", "DJI", DroneImagingKind.Multispectral,
                tokens: ["mavic 3 multispectral", "mavic 3m", "m3m"],
                fl: 4.34, fl35: 25, sw: 4.8, sh: 3.6, pitch: 3.3, w: 2592, h: 1944,
                rs: true, rsMs: 35, alt: 80,
                bands: "G/R/RE/NIR + RGB wide"),

            // —— Autel ——
            P("autel-evo-ii-6k", "Autel EVO II 6K", "Autel", DroneImagingKind.Rgb,
                tokens: ["autel", "evo ii", "evo 2", "evoii", "xt705"],
                fl: 6.0, fl35: 23, sw: 9.7, sh: 7.3, pitch: 1.6, w: 5472, h: 3648,
                rs: true, rsMs: 33, alt: 70),
            P("autel-evo-ii-pro", "Autel EVO II Pro 6K", "Autel", DroneImagingKind.Rgb,
                tokens: ["evo ii pro", "evo 2 pro", "evoiipro"],
                fl: 10.6, fl35: 27, sw: 13.2, sh: 8.8, pitch: 2.4, w: 5472, h: 3648,
                rs: true, rsMs: 32, alt: 75),
            P("autel-evo-lite", "Autel EVO Lite+", "Autel", DroneImagingKind.Rgb,
                tokens: ["evo lite", "evolite"],
                fl: 9.0, fl35: 24, sw: 13.2, sh: 8.8, pitch: 2.4, w: 5472, h: 3648,
                rs: true, rsMs: 33, alt: 70),

            // —— Skydio ——
            P("skydio-2", "Skydio 2 / 2+", "Skydio", DroneImagingKind.Rgb,
                tokens: ["skydio 2", "skydio2", "skydio 2+"],
                fl: 4.8, fl35: 24, sw: 6.4, sh: 4.8, pitch: 1.55, w: 4056, h: 3040,
                rs: true, rsMs: 30, alt: 60),
            P("skydio-x2", "Skydio X2", "Skydio", DroneImagingKind.Rgb,
                tokens: ["skydio x2", "skydiox2"],
                fl: 6.8, fl35: 24, sw: 9.7, sh: 7.3, pitch: 2.4, w: 4056, h: 3040,
                rs: true, rsMs: 28, alt: 70),

            // —— Parrot ——
            P("parrot-anafi", "Parrot Anafi", "Parrot", DroneImagingKind.Rgb,
                tokens: ["anafi", "parrot anafi"],
                fl: 4.0, fl35: 23, sw: 6.17, sh: 4.55, pitch: 1.55, w: 4608, h: 3456,
                rs: true, rsMs: 35, alt: 50),
            P("parrot-anafi-usa", "Parrot Anafi USA", "Parrot", DroneImagingKind.Rgb,
                tokens: ["anafi usa", "anafiusa"],
                fl: 3.8, fl35: 23, sw: 6.17, sh: 4.55, pitch: 1.55, w: 4000, h: 3000,
                rs: true, rsMs: 35, alt: 50),
            P("parrot-sequoia", "Parrot Sequoia+", "Parrot", DroneImagingKind.Multispectral,
                tokens: ["sequoia", "parrot sequoia"],
                fl: 3.98, fl35: 28, sw: 4.8, sh: 3.6, pitch: 3.75, w: 1280, h: 960,
                rs: false, alt: 80,
                bands: "G/R/RE/NIR + RGB Sunshine"),

            // —— senseFly / AgEagle ——
            P("sensefly-soda", "senseFly S.O.D.A.", "senseFly", DroneImagingKind.Rgb,
                tokens: ["s.o.d.a", "soda", "sensefly soda", "ebee soda"],
                fl: 10.6, fl35: 29, sw: 13.2, sh: 8.8, pitch: 2.4, w: 5472, h: 3648,
                rs: true, rsMs: 30, alt: 120),
            P("sensefly-aeria-x", "senseFly Aeria X", "senseFly", DroneImagingKind.Rgb,
                tokens: ["aeria x", "aeriax", "sensefly aeria"],
                fl: 18.3, fl35: 28, sw: 23.5, sh: 15.6, pitch: 3.9, w: 6000, h: 4000,
                rs: false, alt: 120),

            // —— Wingtra ——
            P("wingtra-rx1r-ii", "WingtraOne RX1R II", "Wingtra", DroneImagingKind.Rgb,
                tokens: ["rx1r", "wingtra", "wingtraone"],
                fl: 35.0, fl35: 35, sw: 35.9, sh: 24.0, pitch: 4.5, w: 7952, h: 5304,
                rs: false, alt: 120, notes: "Sony RX1R II full-frame."),
            P("wingtra-a6100", "WingtraOne Sony a6100 15/20/24 mm", "Wingtra", DroneImagingKind.Rgb,
                tokens: ["a6100", "wingtra a6100"],
                fl: 20.0, fl35: 30, sw: 23.5, sh: 15.6, pitch: 3.9, w: 6000, h: 4000,
                rs: false, alt: 100),

            // —— MicaSense / AgEagle multispectral ——
            P("micasense-rededge-m", "MicaSense RedEdge-M / MX", "MicaSense", DroneImagingKind.Multispectral,
                tokens: ["rededge-m", "rededge-mx", "rededge mx", "rededge m", "micasense rededge"],
                fl: 5.5, fl35: 40, sw: 4.8, sh: 3.6, pitch: 3.75, w: 1280, h: 960,
                rs: false, alt: 80,
                bands: "B/G/R/RE/NIR"),
            P("micasense-rededge-p", "MicaSense RedEdge-P", "MicaSense", DroneImagingKind.Multispectral,
                tokens: ["rededge-p", "rededge p", "rededgep"],
                fl: 5.5, fl35: 37, sw: 4.8, sh: 3.6, pitch: 3.45, w: 1456, h: 1088,
                rs: false, alt: 80,
                bands: "B/G/R/RE/NIR + panchromatic"),
            P("micasense-altum", "MicaSense Altum / Altum-PT", "MicaSense", DroneImagingKind.Multispectral,
                tokens: ["altum", "altum-pt", "micasense altum"],
                fl: 8.0, fl35: 46, sw: 7.12, sh: 5.33, pitch: 3.45, w: 2064, h: 1544,
                rs: false, alt: 80,
                bands: "B/G/R/RE/NIR + LWIR"),

            // —— Sentera / SlantRange ——
            P("sentera-6x", "Sentera 6X Multispectral", "Sentera", DroneImagingKind.Multispectral,
                tokens: ["sentera 6x", "sentera6x", "6x multispectral"],
                fl: 5.4, fl35: 35, sw: 6.3, sh: 4.7, pitch: 3.45, w: 2048, h: 1536,
                rs: false, alt: 80,
                bands: "multispectral + RGB"),
            P("slantrange-4p", "SlantRange 4P+", "SlantRange", DroneImagingKind.Multispectral,
                tokens: ["slantrange", "4p+", "4p plus"],
                fl: 5.4, fl35: 35, sw: 6.17, sh: 4.55, pitch: 1.55, w: 4000, h: 3000,
                rs: true, rsMs: 35, alt: 80,
                bands: "multispectral"),
        };

        return list;
    }

    private static DroneCameraPreset P(
        string id, string name, string vendor, DroneImagingKind kind,
        string[] tokens,
        double fl, double fl35, double sw, double sh, double pitch,
        int w, int h,
        bool rs = false, double? rsMs = null, double? alt = null,
        string? bands = null, string notes = "")
    {
        return new DroneCameraPreset
        {
            Id = id,
            DisplayName = name,
            Vendor = vendor,
            ImagingKind = kind,
            MatchTokens = tokens,
            FocalLengthMm = fl,
            FocalLength35mm = fl35,
            SensorWidthMm = sw,
            SensorHeightMm = sh,
            PixelPitchUm = pitch,
            DefaultWidthPx = w,
            DefaultHeightPx = h,
            PrincipalPointOffsetXPx = 0,
            PrincipalPointOffsetYPx = 0,
            DistortionModel = DroneDistortionModel.BrownConrady,
            K1 = 0, K2 = 0, K3 = 0, P1 = 0, P2 = 0,
            RollingShutter = rs,
            RollingShutterReadoutMs = rsMs,
            DefaultFlightAltitudeM = alt,
            BandSummary = bands,
            Notes = notes
        };
    }
}
