namespace BatchMuxer.Core;
/// <summary>
/// Tracks output directories (MUXED, Show (Year), Season XX) that a mux batch creates, so a canceled batch can
/// remove the ones it created only when they are completely empty. Directories that existed before the batch
/// started are never removed, and nothing is ever deleted recursively.
/// </summary>
public sealed class CreatedOutputDirectories
{
    private readonly object _gate = new();
    private readonly List<string> _created = [];
    private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Records which of the season directory and its two parents (show folder, MUXED) do not exist yet, then creates the season directory.</summary>
    public void EnsureCreated(string seasonDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(seasonDirectory);
        lock (_gate)
        {
            var chain = new List<string>();
            var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(seasonDirectory));
            for (var level = 0; level < 3; level++)
            {
                chain.Add(dir);
                var parent = Path.GetDirectoryName(dir);
                if (string.IsNullOrEmpty(parent) || string.Equals(Path.TrimEndingDirectorySeparator(parent), dir, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }
                dir = Path.TrimEndingDirectorySeparator(parent);
            }
            foreach (var d in chain)
            {
                if (_seen.Add(d) && !Directory.Exists(d))
                {
                    _created.Add(d);
                }
            }
            Directory.CreateDirectory(seasonDirectory);
        }
    }
    /// <summary>Directories this batch found missing before creating them (deepest first).</summary>
    public IReadOnlyList<string> Created
    {
        get
        {
            lock (_gate)
            {
                return DeepestFirst(_created);
            }
        }
    }
    /// <summary>
    /// Deletes, deepest first, each directory this batch created that still exists and is completely empty.
    /// Non-recursive, so a directory holding any file or subfolder is left alone.
    /// </summary>
    public void PruneEmptyCreated()
    {
        foreach (var dir in Created)
        {
            try
            {
                if (!Directory.Exists(dir) || Directory.EnumerateFileSystemEntries(dir).Any())
                {
                    continue;
                }
                Directory.Delete(dir, recursive: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Raced with another writer or locked; leave it.
            }
        }
    }
    private static List<string> DeepestFirst(IEnumerable<string> dirs) =>
        dirs.OrderByDescending(d => d.Count(c => c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar))
            .ThenByDescending(d => d.Length)
            .ToList();
}
