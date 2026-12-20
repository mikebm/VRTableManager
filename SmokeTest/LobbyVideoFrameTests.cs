using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace SmokeTest;

public class LobbyVideoFrameTests : SmokeBase
{
    [Fact]
    public void CutsBackBoardBandFromFrame()
    {
        // A recorded lobby video's frame: a band of back-board art on top, then the playfield. PlayfieldMatch finds the band
        // against the playfield picture; a frame that's all playfield, or one the picture doesn't resemble, isn't cut.
        {
            var rng = new Random(7);
            int pw = PlayfieldMatch.PlayfieldW,
                ph = PlayfieldMatch.PlayfieldH,
                fw = PlayfieldMatch.FrameW,
                fh = PlayfieldMatch.FrameH;
            // A smooth made-up playfield (blobs, so it still looks alike when scaled), sampled at any size.
            var blobs = Enumerable
                .Range(0, 40)
                .Select(_ =>
                    (
                        X: rng.NextDouble(),
                        Y: rng.NextDouble(),
                        R: 0.04 + rng.NextDouble() * 0.1,
                        V: rng.NextDouble()
                    )
                )
                .ToArray();
            float Field(double x, double y) =>
                (float)
                    Math.Clamp(
                        blobs.Sum(b =>
                            Math.Exp(-((x - b.X) * (x - b.X) + (y - b.Y) * (y - b.Y)) / (b.R * b.R))
                            * (b.V - 0.5)
                        ) + 0.5,
                        0,
                        1
                    );
            float[] Picture(int w, int h, double band, Func<double, double, float> above)
            {
                var px = new float[w * h];
                var bandRows = (int)(h * band);
                for (var y = 0; y < h; y++)
                {
                    for (var x = 0; x < w; x++)
                    {
                        double u = (x + 0.5) / w;
                        px[y * w + x] =
                            y < bandRows
                                ? above(u, (y + 0.5) / Math.Max(bandRows, 1))
                                : Field(u, (y - bandRows + 0.5) / (h - bandRows));
                    }
                }
                return px;
            }
            var playfield = Picture(pw, ph, 0, (_, _) => 0);
            var withBand = Picture(
                fw,
                fh,
                0.09,
                (u, v) => (float)(0.5 + 0.4 * Math.Sin(u * 40) * Math.Cos(v * 9))
            );
            var allPlayfield = Picture(fw, fh, 0, (_, _) => 0);
            var unlike = Enumerable
                .Range(0, fw * fh)
                .Select(_ => (float)rng.NextDouble())
                .ToArray();
            var found = PlayfieldMatch.TopTrim(withBand, playfield);
            Console.WriteLine($"   recorded-video band: found {found:P1} (made 9%)");
            Check(
                found is > 0.075 and < 0.105
                    && PlayfieldMatch.TopTrim(allPlayfield, playfield) == 0
                    && PlayfieldMatch.TopTrim(unlike, playfield) == 0,
                "recorded lobby video: the back-art band above the playfield is found and cut; no band, or no likeness, cuts nothing"
            );
        }
    }
}
