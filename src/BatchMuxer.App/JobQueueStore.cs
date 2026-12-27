using System.Text.Json;
using System.Text.Json.Serialization;
using BatchMuxer.Core;

namespace BatchMuxer.App;

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(List<JobQueueEntry>))]
internal sealed partial class JobQueueJsonContext : JsonSerializerContext;

/// <summary>
/// Persists only warning and error job queue entries in %LOCALAPPDATA%\BatchMuxer\job-queue.json.
/// Successful (Completed OK) and canceled jobs without issues are never saved across restarts.
/// </summary>
public static class JobQueueStore
{
    public static string FilePath => Path.Combine(SettingsStore.DirectoryPath, "job-queue.json");

    public static List<JobQueueEntry> Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize(File.ReadAllText(FilePath), JobQueueJsonContext.Default.ListJobQueueEntry);
                return JobQueueLogic.NormalizeLoadedEntries(loaded);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }

        return [];
    }

    public static void Save(IEnumerable<JobQueueEntry> entries)
    {
        try
        {
            var toPersist = JobQueueLogic.FilterForPersistence(entries);
            if (toPersist.Count == 0)
            {
                if (File.Exists(FilePath))
                {
                    File.Delete(FilePath);
                }

                return;
            }

            Directory.CreateDirectory(SettingsStore.DirectoryPath);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(toPersist, JobQueueJsonContext.Default.ListJobQueueEntry));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
