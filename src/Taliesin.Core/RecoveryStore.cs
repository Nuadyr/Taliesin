using System.Diagnostics;
using System.Text.Json;

namespace Taliesin.Core;

/// <summary>A copy of unsaved work left behind by a session that is no longer running.</summary>
public sealed record RecoveryEntry(string Id, string? OriginalPath, string Title, DateTime SavedUtc, int ProcessId, long ProcessStartTicks, string? DiskStamp = null);

/// <summary>
/// Crash recovery. While a document has unsaved edits a running Taliesin keeps a copy of it here, and deletes it on save or when the
/// edits are given up. Whatever is left from a session that has ended is offered back at the next start.
/// </summary>
public sealed class RecoveryStore
{
    private const long SameProcessToleranceTicks = TimeSpan.TicksPerSecond * 2;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static readonly Lazy<long> StartTicks = new(() =>
    {
        using var self = Process.GetCurrentProcess();
        return self.StartTime.ToUniversalTime().Ticks;
    });

    private readonly string _root;

    public RecoveryStore(string root) => _root = root;

    /// <summary>A new id for one editing session of one document.</summary>
    public static string NewId() => Guid.NewGuid().ToString("N");

    private string DocumentFile(string id) => Path.Combine(_root, Valid(id) + ".docx");

    private string MetaFile(string id) => Path.Combine(_root, Valid(id) + ".json");

    private static string Valid(string id) =>
        id.Length > default(int) && id.All(char.IsAsciiLetterOrDigit) ? id : throw new ArgumentException("Not a recovery id.", nameof(id));

    public void Write(string id, string? originalPath, string title, byte[] docx, string? diskStamp = null)
    {
        var entry = new RecoveryEntry(id, originalPath, title, DateTime.UtcNow, Environment.ProcessId, StartTicks.Value, diskStamp);
        AppData.WriteAtomically(DocumentFile(id), docx);
        AppData.WriteAtomically(MetaFile(id), JsonSerializer.SerializeToUtf8Bytes(entry, Json));
    }

    public byte[] Read(string id) => File.ReadAllBytes(DocumentFile(id));

    public void Delete(string id)
    {
        // Nothing has been kept yet, and File.Delete throws when the folder is missing.
        if (!Directory.Exists(_root)) return;
        File.Delete(DocumentFile(id));
        File.Delete(MetaFile(id));
    }

    /// <summary>Copies left by sessions that have ended, oldest first. Copies belonging to a Taliesin that is still running are left out.</summary>
    public IReadOnlyList<RecoveryEntry> Abandoned()
    {
        if (!Directory.Exists(_root)) return [];
        var found = new List<RecoveryEntry>();
        foreach (var meta in Directory.EnumerateFiles(_root, "*.json"))
        {
            try
            {
                var entry = JsonSerializer.Deserialize<RecoveryEntry>(File.ReadAllBytes(meta), Json);
                if (entry is not null && File.Exists(DocumentFile(entry.Id)) && !IsRunning(entry)) found.Add(entry);
            }
            catch (Exception error) when (error is JsonException or IOException or ArgumentException)
            {
                // A meta file that can't be read is skipped.
            }
        }
        return found.OrderBy(e => e.SavedUtc).ToList();
    }

    private static bool IsRunning(RecoveryEntry entry)
    {
        if (entry.ProcessId == Environment.ProcessId && Math.Abs(entry.ProcessStartTicks - StartTicks.Value) < SameProcessToleranceTicks) return true;
        try
        {
            using var other = Process.GetProcessById(entry.ProcessId);
            return Math.Abs(other.StartTime.ToUniversalTime().Ticks - entry.ProcessStartTicks) < SameProcessToleranceTicks;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            // Can't tell: assume it is running, so a live session's copy is never offered to another one.
            return true;
        }
    }
}
