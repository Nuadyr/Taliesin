namespace Taliesin.Core;

/// <summary>Where Taliesin keeps what it remembers for you: version history and crash-recovery copies.</summary>
public static class AppData
{
    /// <summary>The per-user data folder: <c>$XDG_DATA_HOME/Taliesin</c>, else <c>~/.local/share/Taliesin</c>.</summary>
    public static string Folder()
    {
        var data = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrWhiteSpace(data) || !Path.IsPathRooted(data))
            data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        return Path.Combine(data, "Taliesin");
    }

    public static string Versions() => Path.Combine(Folder(), "versions");

    public static string Recovery() => Path.Combine(Folder(), "recovery");

    /// <summary>Writes a file so a reader never sees half of it: to a temporary name first, then moved into place.</summary>
    internal static void WriteAtomically(string path, byte[] data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(temporary, data);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
