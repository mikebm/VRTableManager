using System.Text.Json;

namespace VrTableManager.Services;

/// <summary>The one JSON writing style for the app's own files.</summary>
public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
}
