using System.Text.Json;

namespace VrTableManager.Services;

/// <summary>
/// Each table's disk use by table file, kept in table-sizes.json. Working it out means going through every file of
/// every table, which takes minutes on a hard disk with hundreds of tables, so it isn't done at every start. A table
/// is counted again when this app changes it or it's played, and every table on RESCAN.
/// </summary>
public static class TableSizes
{
    static string FilePath => Path.Combine(AppSettings.DataDir, "table-sizes.json");

    /// <summary>The saved sizes; empty when there are none or the file can't be read.</summary>
    public static Dictionary<string, long> Load()
    {
        try
        {
            if (
                File.Exists(FilePath)
                && JsonSerializer.Deserialize<Dictionary<string, long>>(File.ReadAllText(FilePath))
                    is { } saved
            )
            {
                return new(saved, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        { /* counted again */
        }
        return new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Saves the sizes. A failed save only means they're counted again next time.</summary>
    public static void Save(IReadOnlyDictionary<string, long> sizes)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.DataDir);
            SafeFile.WriteAllText(FilePath, JsonSerializer.Serialize(sizes));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
