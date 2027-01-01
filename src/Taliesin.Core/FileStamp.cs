using System.Security.Cryptography;

namespace Taliesin.Core;

/// <summary>Identifies a file's content, to tell whether another program has changed it. Modified times aren't used: they can stay the same across a change.</summary>
public static class FileStamp
{
    public static string Of(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

    /// <summary>The stamp of the file at <paramref name="path"/>, or null when there is no file there.</summary>
    public static string? Read(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(file));
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }
}
