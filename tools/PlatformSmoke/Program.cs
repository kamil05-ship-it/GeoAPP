using System.Runtime.InteropServices;
using GeoAPP.Services.Platform;
using GeoAPP.Services.PointCloud;

Console.WriteLine("PlatformSmoke 0.8.0");
Console.WriteLine(PlatformCapabilities.SummaryLine());
Console.WriteLine("Note: " + PlatformCapabilities.UserFacingPlatformNote());
Console.WriteLine("GdalNativeLikelyAvailable=" + PlatformCapabilities.GdalNativeLikelyAvailable);
Console.WriteLine(GdalRuntime.ProbeSummary());
Console.WriteLine("--- GPU probe ---");
Console.WriteLine(PointCloudCompute.ProbeGpu());

// Scoring unit check (no OpenCL required)
static void AssertScore()
{
    // Mirror OpenCL preference: Adreno > AMD discrete heuristic via name tokens used in UI/advisor
    bool adreno = PlatformCapabilities.LooksAdrenoOrQualcommGpu("QUALCOMM Adreno 740");
    bool amd = PlatformCapabilities.LooksAdrenoOrQualcommGpu("AMD Radeon RX 6700 XT");
    if (!adreno) throw new Exception("Adreno token detect failed");
    if (amd) throw new Exception("AMD should not look Qualcomm");
    var hipQ = AmdHipInstallAdvisor.Advise("QUALCOMM Adreno 740");
    if (hipQ.IsAmd || hipQ.Generation != "Qualcomm Adreno")
        throw new Exception("HIP advisor Adreno path failed: " + hipQ.Generation);
    Console.WriteLine("SCORE_OK Adreno detect + HIP advisor");
}
AssertScore();

if (PlatformCapabilities.IsWindowsArm64 && PlatformCapabilities.GdalNativeLikelyAvailable)
    throw new Exception("win-arm64 must report GDAL natives unavailable");

Console.WriteLine(
    PlatformCapabilities.IsWindowsArm64
        ? "PLATFORM_SMOKE_OK (windows-arm64 expectations)"
        : "PLATFORM_SMOKE_OK (" + RuntimeInformation.OSDescription.Trim() + " / " + RuntimeInformation.ProcessArchitecture + ")");
