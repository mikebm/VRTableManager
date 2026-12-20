using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace SmokeTest;

public class HeadsetTests : SmokeBase
{
    [Fact]
    public async Task ChecksHeadsetRuntime()
    {
        var root = Smoke.NewRoot();

        // ---- Headset check (against this PC's real OpenXR runtime) ----
        {
            var real = AppSettings.Load();
            var hsNow = await HeadsetCheck.CheckAsync(real, TimeSpan.FromSeconds(20));
            Console.WriteLine(
                $"   this PC: loader {HeadsetCheck.FindLoader(real) ?? "none"}; headset check → {hsNow.State} ({hsNow.Detail})"
            );
            Check(
                HeadsetCheck.FindLoader(real) == null || hsNow.State != HeadsetState.Unknown,
                "headset check gets a real answer from the VR runtime"
            );
            var none = await HeadsetCheck.CheckAsync(
                new AppSettings { VpxDir = Path.Combine(root, "nothing"), UevrDir = "" },
                TimeSpan.FromSeconds(5)
            );
            Check(none.State == HeadsetState.Unknown, "no OpenXR loader → don't block the launch");
        }
    }
}
