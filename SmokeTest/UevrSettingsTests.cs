using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace SmokeTest;

public class UevrSettingsTests : SmokeBase
{
    [Fact]
    public void PinballSettingsForUevr()
    {
        var root = Smoke.NewRoot();

        // ---- Pinball settings for UEVR (run on a copy of this PC's real Pinball M profile when there is one) ----
        {
            var dir = Path.Combine(root, "uevr");
            Directory.CreateDirectory(dir);
            var cfg = Path.Combine(dir, "config.txt");
            var bak = Path.Combine(dir, "config.vrtm-original.txt");
            var real = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "UnrealVRMod",
                "PinballM-Win64-Shipping",
                "config.txt"
            );
            if (File.Exists(real))
            {
                File.Copy(real, cfg);
            }
            else
            {
                File.WriteAllLines(
                    cfg,
                    [
                        "Frontend_RequestedRuntime=openvr_api.dll",
                        "VR_DecoupledPitch=false",
                        "VR_ControllersAllowed=true",
                        "UI_Distance=2.000000",
                        "VR_SnapTurn=false",
                    ]
                );
            }

            Console.WriteLine(
                $"   UEVR profile test using {(File.Exists(real) ? "a copy of this PC's Pinball M profile" : "a sample profile")}"
            );

            var before = File.ReadAllLines(cfg)
                .Where(l => l.Contains('='))
                .ToDictionary(l => l[..l.IndexOf('=')], l => l[(l.IndexOf('=') + 1)..]);
            var r1 = UevrPinballProfile.ApplyTo(cfg, bak);
            var after = File.ReadAllLines(cfg)
                .Where(l => l.Contains('='))
                .ToDictionary(l => l[..l.IndexOf('=')], l => l[(l.IndexOf('=') + 1)..]);
            var ours = UevrPinballProfile.Settings.Select(s => s.Key).ToHashSet();
            Check(
                r1.BackedUp
                    && File.ReadAllLines(bak).Where(l => l.Contains('=')).Count() == before.Count,
                "first apply backs up the original profile"
            );
            Check(
                UevrPinballProfile.Settings.All(s => after[s.Key] == s.Value),
                "all pinball settings written"
            );
            Check(
                before
                    .Where(kv => !ours.Contains(kv.Key))
                    .All(kv => after.TryGetValue(kv.Key, out var v) && v == kv.Value)
                    && after.Count == before.Keys.Union(ours).Count(),
                "every other UEVR setting left exactly as it was"
            );
            var r2 = UevrPinballProfile.ApplyTo(cfg, bak);
            Check(
                !r2.BackedUp && r2.Changed.Count == 0,
                "second apply changes nothing and keeps the first backup"
            );
            Check(
                UevrPinballProfile.RuntimeFrom(cfg)
                    == (
                        before.GetValueOrDefault("Frontend_RequestedRuntime", "").Contains("openxr")
                            ? "OpenXR"
                            : "OpenVR"
                    ),
                "reads which runtime UEVR's injector last used"
            );
            Check(
                SteamVrSession.Needed("OpenVR", false)
                    && SteamVrSession.Needed("OpenXR", true)
                    && !SteamVrSession.Needed("OpenXR", false)
                    && !SteamVrSession.Needed(null, true),
                "SteamVR is started only for OpenVR, or OpenXR with SteamVR as the active runtime"
            );
            {
                var uc = Path.Combine(Path.GetDirectoryName(cfg)!, "user.config");
                File.WriteAllText(
                    uc,
                    "<configuration><userSettings><UEVR.MainWindowSettings>"
                        + "<setting name=\"OpenXRRadio\" serializeAs=\"String\"><value>False</value></setting>"
                        + "<setting name=\"OpenVRRadio\" serializeAs=\"String\"><value>True</value></setting>"
                        + "<setting name=\"NullifyVRPluginsCheckbox\" serializeAs=\"String\"><value>True</value></setting>"
                        + "</UEVR.MainWindowSettings></userSettings></configuration>"
                );
                UevrPinballProfile.SetInjectorRuntime(uc, "OpenXR");
                UevrPinballProfile.SetConfigRuntime(cfg, "OpenXR");
                var xml = File.ReadAllText(uc);
                Check(
                    xml.Contains("name=\"OpenXRRadio\"")
                        && System.Text.RegularExpressions.Regex.IsMatch(
                            xml,
                            "OpenXRRadio[^<]*<value>True</value>"
                        )
                        && System.Text.RegularExpressions.Regex.IsMatch(
                            xml,
                            "OpenVRRadio[^<]*<value>False</value>"
                        )
                        && xml.Contains("NullifyVRPluginsCheckbox")
                        && UevrPinballProfile.RuntimeFrom(cfg) == "OpenXR",
                    "choosing OpenXR in Setup sets the injector's radio buttons and the game's runtime, leaving its other settings alone"
                );
            }
            {
                static LoadSample At(int readMb, int memoryMb) =>
                    new(readMb * 1024L * 1024, memoryMb * 1024L * 1024);
                Check(
                    !GameReadiness.IsSettled([
                        At(0, 500),
                        At(300, 900),
                        At(600, 1400),
                        At(900, 1900),
                    ])
                        && !GameReadiness.IsSettled([At(900, 1900), At(900, 1900), At(900, 1900)])
                        && !GameReadiness.IsSettled([
                            At(900, 1900),
                            At(900, 2100),
                            At(901, 2101),
                            At(901, 2101),
                        ])
                        && GameReadiness.IsSettled([
                            At(900, 1900),
                            At(901, 1905),
                            At(901, 1902),
                            At(902, 1903),
                        ]),
                    "a game counts as loaded only after three quiet seconds of disk and memory"
                );
            }
            Check(
                UevrPinballProfile.Settings.Any(s =>
                    s.Key == "UI_FollowView" && s.Value == "false"
                ),
                "menus are placed in the room, not pinned to the head"
            );
            Console.WriteLine(
                $"   pinball settings changed {r1.Changed.Count} of {ours.Count} keys: {string.Join(", ", r1.Changed)}"
            );
        }
        Console.WriteLine(
            $"   gamepad connected: {Gamepad.IsConnected()?.ToString() ?? "unknown"}"
        );
    }
}
