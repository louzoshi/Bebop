namespace TrustFinance.Data;

public static class DatabaseLocation
{
    public const string FileName = "trustfinance.db";

    /// <summary>The data folder name since the app became "Bebop".</summary>
    public const string FolderName = "Bebop";

    /// <summary>The folder used before the rename. Still read when it is the only one with data.</summary>
    public const string LegacyFolderName = "TrustFinance";

    /// <summary>
    /// The per-user data folder: <c>~/.local/share/Bebop</c> on Linux,
    /// <c>%LOCALAPPDATA%\Bebop</c> on Windows. An install from before the rename that was
    /// not migrated yet keeps working: when only the old folder holds a database, that one
    /// is used. Created on demand so a fresh install works without any setup step.
    /// </summary>
    public static string DefaultDirectory() => ResolveDefault().Directory;

    /// <summary>Resolves the data folder under the user's local application data root.</summary>
    public static DataFolder ResolveDefault()
    {
        var root = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.Create);
        return Resolve(root);
    }

    /// <summary>Picks the data folder under <paramref name="root"/>: the new one unless only the legacy one has a database.</summary>
    public static string ResolveDirectory(string root) => Resolve(root).Directory;

    /// <summary>
    /// Picks the data folder under <paramref name="root"/> and says why: the legacy folder
    /// is used only when it alone holds a database; when both do, the new one wins and the
    /// legacy one is reported as ignored, so the user can be told rather than left guessing.
    /// </summary>
    public static DataFolder Resolve(string root)
    {
        var current = Path.Combine(root, FolderName);
        var legacy = Path.Combine(root, LegacyFolderName);
        var currentHasDb = File.Exists(Path.Combine(current, FileName));
        var legacyHasDb = File.Exists(Path.Combine(legacy, FileName));

        if (!currentHasDb && legacyHasDb)
            return new DataFolder(legacy, UsesLegacy: true, IgnoredLegacy: null);
        return new DataFolder(current, UsesLegacy: false, IgnoredLegacy: currentHasDb && legacyHasDb ? legacy : null);
    }

    public static string DefaultPath()
    {
        var directory = DefaultDirectory();
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, FileName);
    }

    public static string ConnectionString(string path) => $"Data Source={path}";
}

/// <summary>Where the data lives and whether a folder from before the rename is involved.</summary>
public sealed record DataFolder(string Directory, bool UsesLegacy, string? IgnoredLegacy)
{
    /// <summary>A line for the user (Portuguese), or null when there is nothing to say.</summary>
    public string? Notice => (UsesLegacy, IgnoredLegacy) switch
    {
        (true, _) => $"O Bebop está usando a pasta antiga {Directory}. Rode scripts/install-linux.sh para movê-la.",
        (_, { } ignored) => $"Há um banco antigo em {ignored} que o Bebop não está usando. Os seus dados estão em {Directory}.",
        _ => null,
    };
}
