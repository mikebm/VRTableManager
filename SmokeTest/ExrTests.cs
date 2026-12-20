using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace SmokeTest;

public class ExrTests : SmokeBase
{
    [Fact]
    public void ReadsOpenExr()
    {
        // OpenEXR, read with VPX's FreeImage: only where one is pointed at.
        var freeImageDir = Environment.GetEnvironmentVariable("VRTM_TEST_VPX_DIR");
        if (string.IsNullOrWhiteSpace(freeImageDir))
        {
            Assert.Skip("OpenEXR reading (set VRTM_TEST_VPX_DIR to a VPX folder)");
        }
        else
        {
            ExrPicture.LibraryFolder = freeImageDir;
            // Two wide, four high, uncompressed floats: red 0.5 in the top half, green far above white, blue 0.5.
            byte[] Exr(bool withAlpha)
            {
                var ms = new MemoryStream();
                var w = new BinaryWriter(ms);
                void Text(string s) => w.Write([.. System.Text.Encoding.ASCII.GetBytes(s), 0]);
                void Attribute(string name, string type, byte[] value)
                {
                    Text(name);
                    Text(type);
                    w.Write(value.Length);
                    w.Write(value);
                }
                var channels = withAlpha ? "ABGR" : "BGR";
                byte[] list =
                [
                    .. channels.SelectMany(c =>
                        (byte[])[(byte)c, 0, .. I32(2), .. I32(0), .. I32(1), .. I32(1)]
                    ),
                    0,
                ];
                byte[] window = [.. I32(0), .. I32(0), .. I32(1), .. I32(3)];
                w.Write([0x76, 0x2F, 0x31, 0x01, 2, 0, 0, 0]);
                Attribute("channels", "chlist", list);
                Attribute("compression", "compression", [0]);
                Attribute("dataWindow", "box2i", window);
                Attribute("displayWindow", "box2i", window);
                Attribute("lineOrder", "lineOrder", [0]);
                Attribute("pixelAspectRatio", "float", F32(1));
                Attribute("screenWindowCenter", "v2f", [.. F32(0), .. F32(0)]);
                Attribute("screenWindowWidth", "float", F32(1));
                w.Write((byte)0);
                var lineBytes = channels.Length * 2 * sizeof(float);
                var first = ms.Position + 4 * sizeof(long);
                for (var y = 0; y < 4; y++)
                {
                    w.Write(first + y * (8 + lineBytes));
                }
                for (var y = 0; y < 4; y++)
                {
                    w.Write(y);
                    w.Write(lineBytes);
                    foreach (var c in channels)
                    {
                        var v = c switch
                        {
                            'R' => y < 2 ? 0.5f : 0f,
                            'G' => 100f,
                            _ => 0.5f,
                        };
                        w.Write(v);
                        w.Write(v);
                    }
                }
                return ms.ToArray();
            }

            var whole = ExrPicture.Decode(Exr(false), 4);
            var half = ExrPicture.Decode(Exr(false), 2);
            var seeThrough = ExrPicture.Decode(Exr(true), 2);
            Check(
                whole is { Width: 2, Height: 4 }
                    && half is { Width: 1, Height: 2 }
                    && half.Value.Rgba.SequenceEqual<byte>([188, 255, 188, 255, 0, 255, 188, 255]),
                "OpenEXR: halved to fit, top row first, mid values kept and bright ones below white: "
                    + string.Join(",", half?.Rgba ?? [])
            );
            Check(seeThrough?.Rgba[3] == 128, "OpenEXR: alpha is kept");
            Check(
                ExrPicture.Decode(Exr(false)[..40], 4) == null,
                "OpenEXR: a cut-off file reads as nothing"
            );
        }
    }
}
