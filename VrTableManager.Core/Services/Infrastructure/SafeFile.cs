namespace VrTableManager.Services;

/// <summary>Writes that never leave a half-written or empty file where a good one was.</summary>
public static class SafeFile
{
    /// <summary>
    /// Writes a copy beside the file, on disk before it's swapped in (a power cut can't leave an empty or zeroed
    /// file), then swaps it in.
    /// </summary>
    public static void WriteAllText(string path, string text) =>
        WriteAllBytes(path, new System.Text.UTF8Encoding(false).GetBytes(text));

    /// <summary>As <see cref="WriteAllText"/>, for bytes.</summary>
    public static void WriteAllBytes(string path, byte[] bytes)
    {
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(bytes);
            fs.Flush(flushToDisk: true);
        }
        MoveReplacing(tmp, path);
    }

    /// <summary>As <see cref="WriteAllBytes"/>, without blocking the caller while the copy is written.</summary>
    public static async Task WriteAllBytesAsync(
        string path,
        byte[] bytes,
        CancellationToken ct = default
    )
    {
        var tmp = path + ".tmp";
        await using (
            var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None)
        )
        {
            await fs.WriteAsync(bytes, ct);
            await fs.FlushAsync(ct);
            fs.Flush(flushToDisk: true);
        }
        MoveReplacing(tmp, path);
    }

    /// <summary>
    /// Moves <paramref name="tmp"/> over <paramref name="path"/>, tried again for a moment while a reader has it
    /// open; deletes <paramref name="tmp"/> when it still can't.
    /// </summary>
    public static void MoveReplacing(string tmp, string path)
    {
        for (var i = 0; ; i++)
        {
            try
            {
                File.Move(tmp, path, overwrite: true);
                return;
            }
            catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && i < 10)
            {
                Thread.Sleep(30);
            }
            catch
            {
                try
                {
                    File.Delete(tmp);
                }
                catch { } // cleanup while the real error is rethrown
                throw;
            }
        }
    }
}
