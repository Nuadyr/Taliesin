using System.IO.Compression;
using System.Xml;

namespace Taliesin.Core;

/// <summary>Says in plain words why a file couldn't be opened.</summary>
public static class OpenProblem
{
    private const int SignatureLength = 4;
    // The first bytes of a zip, and of the older container that .doc files and password-protected .docx files use.
    private static ReadOnlySpan<byte> ZipSignature => "PK"u8;
    private static ReadOnlySpan<byte> CompoundSignature => [0xD0, 0xCF, 0x11, 0xE0];

    public static string Describe(string path, Exception error)
    {
        var name = $"\"{Path.GetFileName(path)}\"";
        if (Directory.Exists(path)) return $"{name} is a folder, not a file.";
        return error switch
        {
            FileNotFoundException or DirectoryNotFoundException => $"{name} wasn't found. It may have been moved, renamed or deleted.",
            UnauthorizedAccessException => $"You don't have permission to read {name}.",
            InvalidDataException or XmlException => DescribeContent(path, name),
            _ => $"{name} couldn't be read. {error.Message}"
        };
    }

    private static string DescribeContent(string path, string name)
    {
        var damaged = $"{name} is damaged and can't be read.";
        try
        {
            using var file = File.OpenRead(path);
            Span<byte> start = stackalloc byte[SignatureLength];
            start = start[..file.ReadAtLeast(start, SignatureLength, throwOnEndOfStream: false)];
            if (start.IsEmpty) return $"{name} is empty.";
            if (start.SequenceEqual(CompoundSignature)) return $"{name} is password protected, or is an older .doc file. Taliesin can't open either.";
            if (!start.StartsWith(ZipSignature)) return $"{name} isn't a Word (.docx) file, or is too badly damaged to tell.";
            file.Position = default;
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            return zip.GetEntry("word/document.xml") is null ? $"{name} isn't a Word document. It is another kind of zip file." : damaged;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return damaged;
        }
    }
}
