using System.Runtime.InteropServices;

namespace VrTableManager.Services;

/// <summary>
/// Reads OpenEXR pictures (VPW's lightmaps and some of their bakes) with the FreeImage that comes with VPX. Godot's
/// reader can't open the compression most tables use. Prototype.
/// </summary>
public static class ExrPicture
{
    delegate nint OpenMemory(nint data, uint size);
    delegate nint LoadFromMemory(int format, nint stream, int flags);
    delegate void Release(nint p);
    delegate int ReadInt(nint p);
    delegate nint ReadPointer(nint p);

    const int FormatExr = 29, // FIF_EXR
        RgbFloat = 11, // FIT_RGBF
        RgbaFloat = 12; // FIT_RGBAF

    sealed record Functions(
        OpenMemory Open,
        LoadFromMemory Load,
        Release Close,
        Release Unload,
        ReadInt Type,
        ReadInt Width,
        ReadInt Height,
        ReadInt Pitch,
        ReadPointer Bits
    );

    static readonly Lazy<Functions?> FreeImage = new(LoadLibrary);

    /// <summary>The folder holding freeimage64.dll, when not VPX's (tests). Set before the first use.</summary>
    public static string? LibraryFolder { get; set; }

    static Functions? LoadLibrary()
    {
        try
        {
            var lib = NativeLibrary.Load(
                Path.Combine(LibraryFolder ?? AppSettings.Load().VpxDir, "freeimage64.dll")
            );
            T F<T>(string name) =>
                Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(lib, name));
            return new Functions(
                F<OpenMemory>("FreeImage_OpenMemory"),
                F<LoadFromMemory>("FreeImage_LoadFromMemory"),
                F<Release>("FreeImage_CloseMemory"),
                F<Release>("FreeImage_Unload"),
                F<ReadInt>("FreeImage_GetImageType"),
                F<ReadInt>("FreeImage_GetWidth"),
                F<ReadInt>("FreeImage_GetHeight"),
                F<ReadInt>("FreeImage_GetPitch"),
                F<ReadPointer>("FreeImage_GetBits")
            );
        }
        catch
        {
            return null; // no VPX, or one without FreeImage
        }
    }

    public static bool IsExr(byte[] bytes) => bytes is [0x76, 0x2F, 0x31, 0x01, ..];

    public static bool CanRead => FreeImage.Value != null;

    /// <summary>
    /// The picture at no more than <paramref name="maxSide"/> (halved as often as it takes), as 8-bit sRGB, four bytes
    /// a pixel, top row first. Brightness up to 0.8 is kept; anything brighter is squeezed into what's left below
    /// white. Null when it can't be read.
    /// </summary>
    public static (int Width, int Height, byte[] Rgba)? Decode(byte[] bytes, int maxSide)
    {
        if (!IsExr(bytes) || FreeImage.Value is not { } f)
        {
            return null;
        }

        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        nint stream = 0,
            picture = 0;
        try
        {
            stream = f.Open(pin.AddrOfPinnedObject(), (uint)bytes.Length);
            picture = f.Load(FormatExr, stream, 0);
            if (picture == 0)
            {
                return null;
            }

            var type = f.Type(picture);
            var channels =
                type == RgbFloat ? 3
                : type == RgbaFloat ? 4
                : 0;
            if (channels == 0)
            {
                return null;
            }

            int width = f.Width(picture),
                height = f.Height(picture),
                pitch = f.Pitch(picture);
            var step = 1;
            while (Math.Max(width, height) / step > maxSide)
            {
                step *= 2;
            }

            int w = Math.Max(width / step, 1),
                h = Math.Max(height / step, 1);
            var rgba = new byte[w * h * 4];
            var bits = f.Bits(picture);
            var row = new float[width * channels];
            var sum = new float[w * 4];
            for (var y = 0; y < h; y++)
            {
                Array.Clear(sum);
                for (var dy = 0; dy < step; dy++)
                {
                    // FreeImage keeps the bottom row first.
                    var source = height - 1 - Math.Min(y * step + dy, height - 1);
                    Marshal.Copy(bits + (nint)source * pitch, row, 0, row.Length);
                    for (var x = 0; x < w; x++)
                    {
                        for (var dx = 0; dx < step; dx++)
                        {
                            var i = Math.Min(x * step + dx, width - 1) * channels;
                            sum[x * 4] += Finite(row[i]);
                            sum[x * 4 + 1] += Finite(row[i + 1]);
                            sum[x * 4 + 2] += Finite(row[i + 2]);
                            sum[x * 4 + 3] += channels == 4 ? Finite(row[i + 3]) : 1f;
                        }
                    }
                }

                var count = (float)(step * step);
                for (var x = 0; x < w; x++)
                {
                    var o = (y * w + x) * 4;
                    for (var k = 0; k < 3; k++)
                    {
                        var linear = sum[x * 4 + k] / count;
                        rgba[o + k] = Srgb(Compress(linear));
                    }

                    rgba[o + 3] = (byte)(Math.Clamp(sum[x * 4 + 3] / count, 0f, 1f) * 255f + 0.5f);
                }
            }

            return (w, h, rgba);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (picture != 0)
            {
                f.Unload(picture);
            }

            if (stream != 0)
            {
                f.Close(stream);
            }

            pin.Free();
        }
    }

    const float Knee = 0.8f;

    static float Compress(float v) =>
        v <= Knee ? v : Knee + (1f - Knee) * (v - Knee) / (v - Knee + (1f - Knee));

    static float Finite(float v) => float.IsFinite(v) && v > 0 ? v : 0f;

    static byte Srgb(float linear) =>
        (byte)(
            (
                linear <= 0.0031308f
                    ? linear * 12.92f
                    : 1.055f * MathF.Pow(linear, 1f / 2.4f) - 0.055f
            ) * 255f
            + 0.5f
        );
}
