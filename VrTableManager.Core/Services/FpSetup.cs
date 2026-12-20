using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace VrTableManager.Services;

/// <summary>Finds Future Pinball and its separate desktop BAM and BAM-OpenVR loaders.</summary>
public static class FpSetup
{
    public static string DefaultDir =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "VPinball",
            "Future Pinball"
        );

    public static IEnumerable<string> CandidateDirs()
    {
        yield return @"C:\Games\Future Pinball";
        yield return @"C:\Future Pinball";
        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "Future Pinball"
        );
        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "Future Pinball"
        );
        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "VPinball",
            "Future Pinball"
        );
    }

    public static string? AutoDetect() =>
        OperatingSystem.IsWindows()
            ? CandidateDirs()
                .FirstOrDefault(d => File.Exists(Path.Combine(d, "Future Pinball.exe")))
            : null;

    public static string LoaderPath(AppSettings s, bool vr = false) =>
        Path.Combine(s.FpDir, vr ? "BAM-OpenVR" : "BAM", "FPLoader.exe");

    public static bool HasFuturePinball(AppSettings s) =>
        !string.IsNullOrWhiteSpace(s.FpDir)
        && File.Exists(Path.Combine(s.FpDir, "Future Pinball.exe"));

    public static bool HasBamOpenVr(AppSettings s) => File.Exists(LoaderPath(s, vr: true));

    public static string Describe(AppSettings s)
    {
        if (!OperatingSystem.IsWindows())
        {
            return "Future Pinball is Windows-only.";
        }

        if (!HasFuturePinball(s))
        {
            return "Future Pinball not found. Install it, then choose its folder.";
        }

        var desktop = File.Exists(LoaderPath(s));
        var vr = HasBamOpenVr(s);
        return (desktop, vr) switch
        {
            (true, true) =>
                "Future Pinball + BAM desktop and BAM-OpenVR ready. Start SteamVR before VR play.",
            (true, false) => "Future Pinball + BAM desktop ready. Install BAM-OpenVR for VR play.",
            (false, true) => "Future Pinball + BAM-OpenVR ready for VR. Desktop BAM is missing.",
            _ => "Future Pinball found, but both BAM desktop and BAM-OpenVR are missing.",
        };
    }
}
