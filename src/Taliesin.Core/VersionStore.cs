using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Taliesin.Core;

/// <summary>How a version came to exist.</summary>
public enum VersionKind { Saved, Original, BeforeRestore }

/// <summary>One stored copy of a document. <paramref name="Label"/> is a name the person gave it, or null for an automatic one.</summary>
public sealed record DocumentVersion(string Id, DateTime SavedUtc, string? Label, VersionKind Kind, long Size, string Hash);

/// <summary>
/// Version history kept in a central folder, one subfolder per document, found from the document's full path.
/// Each version is a whole .docx. Moving or renaming a file outside Taliesin therefore starts a fresh history for it.
/// </summary>
public sealed class VersionStore
{
    private const int MaxUnlabelled = 200;
    private const string IndexName = "index.json";
    private const int KeyLength = 32;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private sealed record IndexFile(string Path, List<DocumentVersion> Versions);

    private readonly string _root;

    public VersionStore(string root) => _root = root;

    private static string Key(string documentPath)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(System.IO.Path.GetFullPath(documentPath)));
        return Convert.ToHexString(hash)[..KeyLength].ToLowerInvariant();
    }

    private string FolderFor(string documentPath) => System.IO.Path.Combine(_root, Key(documentPath));

    private string FileFor(string documentPath, string id)
    {
        if (id.Length == default || !id.All(char.IsAsciiLetterOrDigit)) throw new ArgumentException("Not a version id.", nameof(id));
        return System.IO.Path.Combine(FolderFor(documentPath), id + ".docx");
    }

    private IndexFile ReadIndex(string documentPath)
    {
        var index = System.IO.Path.Combine(FolderFor(documentPath), IndexName);
        var full = System.IO.Path.GetFullPath(documentPath);
        if (!File.Exists(index)) return new IndexFile(full, []);
        try
        {
            return JsonSerializer.Deserialize<IndexFile>(File.ReadAllBytes(index), Json) ?? new IndexFile(full, []);
        }
        catch (JsonException)
        {
            return new IndexFile(full, []);
        }
    }

    private void WriteIndex(string documentPath, IndexFile index) =>
        AppData.WriteAtomically(System.IO.Path.Combine(FolderFor(documentPath), IndexName), JsonSerializer.SerializeToUtf8Bytes(index, Json));

    /// <summary>The versions of a document, newest first.</summary>
    public IReadOnlyList<DocumentVersion> List(string documentPath) =>
        ReadIndex(documentPath).Versions.OrderByDescending(v => v.SavedUtc).ThenByDescending(v => v.Id, StringComparer.Ordinal).ToList();

    public bool HasHistory(string documentPath) => ReadIndex(documentPath).Versions.Count > default(int);

    /// <summary>
    /// Stores a copy of the document. When it is identical to the newest version nothing new is stored, and that version is returned
    /// (given <paramref name="label"/> if one is passed and it has no name yet; a version that already has a different name is never renamed,
    /// so the named copy is stored as a version of its own). Unnamed automatic versions beyond the newest 200 are dropped, oldest first.
    /// </summary>
    public DocumentVersion Add(string documentPath, byte[] data, string? label = null, VersionKind kind = VersionKind.Saved)
    {
        var index = ReadIndex(documentPath);
        var hash = Convert.ToHexString(SHA256.HashData(data));
        var name = string.IsNullOrWhiteSpace(label) ? null : label.Trim();
        var newest = index.Versions.OrderByDescending(v => v.SavedUtc).ThenByDescending(v => v.Id, StringComparer.Ordinal).FirstOrDefault();
        if (newest is not null && newest.Hash == hash && (name is null || newest.Label is null || newest.Label == name))
        {
            if (name is null || newest.Label == name) return newest;
            var renamed = newest with { Label = name };
            index.Versions[index.Versions.IndexOf(newest)] = renamed;
            WriteIndex(documentPath, index);
            return renamed;
        }

        // Times only ever go up, so versions saved in the same instant still sort in the order they were made.
        var now = DateTime.UtcNow;
        var latest = index.Versions.Count == default(int) ? DateTime.MinValue : index.Versions.Max(v => v.SavedUtc);
        if (now <= latest) now = latest.AddMilliseconds(1);
        var id = $"{now:yyyyMMddHHmmssfff}{Convert.ToHexString(RandomNumberGenerator.GetBytes(2)).ToLowerInvariant()}";
        AppData.WriteAtomically(FileFor(documentPath, id), data);
        var created = new DocumentVersion(id, now, name, kind, data.LongLength, hash);
        index.Versions.Add(created);
        foreach (var old in index.Versions.Where(v => v.Label is null && v.Kind == VersionKind.Saved).OrderBy(v => v.SavedUtc).ThenBy(v => v.Id, StringComparer.Ordinal)
                     .Take(Math.Max(default, index.Versions.Count(v => v.Label is null && v.Kind == VersionKind.Saved) - MaxUnlabelled)).ToList())
        {
            index.Versions.Remove(old);
            File.Delete(FileFor(documentPath, old.Id));
        }
        WriteIndex(documentPath, index);
        return created;
    }

    public byte[] Read(string documentPath, string id) => File.ReadAllBytes(FileFor(documentPath, id));

    /// <summary>Names a version, or clears its name when <paramref name="label"/> is empty.</summary>
    public void Rename(string documentPath, string id, string? label)
    {
        var index = ReadIndex(documentPath);
        var at = index.Versions.FindIndex(v => v.Id == id);
        if (at < default(int)) return;
        index.Versions[at] = index.Versions[at] with { Label = string.IsNullOrWhiteSpace(label) ? null : label.Trim() };
        WriteIndex(documentPath, index);
    }

    public void Delete(string documentPath, string id)
    {
        var index = ReadIndex(documentPath);
        if (index.Versions.RemoveAll(v => v.Id == id) == default(int)) return;
        File.Delete(FileFor(documentPath, id));
        WriteIndex(documentPath, index);
    }

    /// <summary>Gives <paramref name="toPath"/> a copy of the history of <paramref name="fromPath"/> (for Save as). Does nothing when the target already has a history.</summary>
    public void CopyHistory(string fromPath, string toPath)
    {
        if (Key(fromPath) == Key(toPath) || HasHistory(toPath)) return;
        var source = ReadIndex(fromPath);
        if (source.Versions.Count == default(int)) return;
        var copied = new List<DocumentVersion>();
        foreach (var version in source.Versions)
        {
            try
            {
                AppData.WriteAtomically(FileFor(toPath, version.Id), File.ReadAllBytes(FileFor(fromPath, version.Id)));
                copied.Add(version);
            }
            catch (FileNotFoundException)
            {
                // A version whose file has gone can't be copied; the rest still can.
            }
        }
        if (copied.Count > default(int)) WriteIndex(toPath, new IndexFile(System.IO.Path.GetFullPath(toPath), copied));
    }
}
