using System.Text.Json;
using System.Text.Json.Serialization;
using BatchMuxer.Core;

namespace BatchMuxer.App;

/// <summary>Persisted app settings in %LOCALAPPDATA%\BatchMuxer\settings.json.</summary>
public sealed class AppSettings
{
    /// <summary>Schema written by this version. Older files (missing or 0) get the one-time scaffold-default cleanup.</summary>
    public const int CurrentSchema = 1;

    public int Schema { get; set; }

    public MuxRuleConfig Rules { get; set; } = MuxRuleConfig.CreateDefault();

    /// <summary>
    /// Settings saved by beta.1 contain the scaffold's "Notes About Nothing" custom rule even when the user never
    /// added it. Remove it once; rules the user adds afterwards are kept.
    /// </summary>
    public void UpgradeFromOlderSchema()
    {
        if (Schema >= CurrentSchema)
        {
            return;
        }

        Rules.CustomRules.RemoveAll(r =>
            !r.IsRegex && string.Equals(r.NamePattern.Trim(), "Notes About Nothing", StringComparison.OrdinalIgnoreCase));
        Schema = CurrentSchema;
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;

public static class SettingsStore
{
    public static string DirectoryPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BatchMuxer");

    private static string FilePath => Path.Combine(DirectoryPath, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize(File.ReadAllText(FilePath), SettingsJsonContext.Default.AppSettings) ?? new AppSettings();
                loaded.UpgradeFromOlderSchema();
                return loaded;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }

        return new AppSettings { Schema = AppSettings.CurrentSchema };
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, SettingsJsonContext.Default.AppSettings));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
