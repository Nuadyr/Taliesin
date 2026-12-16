using System.ComponentModel;
using System.Diagnostics;

namespace Taliesin.Core;

public enum ValidationOutcome { Valid, Invalid, Unavailable }

/// <summary>The result of checking a saved file. <paramref name="Detail"/> says what is wrong (Invalid) or why no check ran (Unavailable).</summary>
public sealed record ValidationResult(ValidationOutcome Outcome, string Detail);

/// <summary>
/// Checks a written .docx by running a small Python script (standard library only) over it: the zip is sound, the package
/// bookkeeping and every XML part are well-formed, and everything the document points to is there.
/// When Python isn't installed, or the check can't finish, the result is Unavailable and saving carries on without it.
/// </summary>
public static class SaveValidator
{
    private const int TimeoutSeconds = 20;

    private const string Script = """
import sys, zipfile, posixpath
import xml.etree.ElementTree as ET

def fail(message):
    print(message)
    sys.exit(1)

path = sys.argv[1]
try:
    z = zipfile.ZipFile(path)
except Exception as e:
    fail("Not a readable zip file: %s" % e)
bad = z.testzip()
if bad:
    fail("Corrupt entry in the file: %s" % bad)
names = set(z.namelist())
for required in ("[Content_Types].xml", "_rels/.rels", "word/document.xml"):
    if required not in names:
        fail("Missing part: %s" % required)
roots = {}
for name in sorted(names):
    if name.endswith("/"):
        continue
    if name.endswith(".xml") or name.endswith(".rels"):
        try:
            roots[name] = ET.fromstring(z.read(name))
        except Exception as e:
            fail("%s is not well-formed XML: %s" % (name, e))
main = roots["word/document.xml"]
if not main.tag.endswith("}document"):
    fail("word/document.xml does not hold a document")
types = roots["[Content_Types].xml"]
overrides = [e.get("PartName", "").lstrip("/") for e in types if e.tag.endswith("}Override")]
for part in overrides:
    if part not in names:
        fail("[Content_Types].xml lists %s, which is not in the file" % part)
for rels in [n for n in names if n.endswith(".rels")]:
    base = posixpath.dirname(posixpath.dirname(rels))
    for rel in roots[rels]:
        if rel.get("TargetMode") == "External":
            continue
        target = rel.get("Target", "")
        full = target.lstrip("/") if target.startswith("/") else posixpath.normpath(posixpath.join(base, target))
        if full not in names:
            fail("%s points to %s, which is not in the file" % (rels, full))
print("ok")
""";

    /// <summary>Checks the file at <paramref name="path"/>. Never throws for an unusable Python or a slow check.</summary>
    public static async Task<ValidationResult> ValidateAsync(string path)
    {
        var start = new ProcessStartInfo("python3")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        // -I keeps Python from importing anything from the folder the file is in.
        start.ArgumentList.Add("-I");
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(Script);
        start.ArgumentList.Add(path);
        try
        {
            using var process = Process.Start(start);
            if (process is null) return new ValidationResult(ValidationOutcome.Unavailable, "Python could not be started.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(TimeoutSeconds));
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errors = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                return new ValidationResult(ValidationOutcome.Unavailable, "The check took too long.");
            }
            var text = (await output).Trim();
            var error = (await errors).Trim();
            if (process.ExitCode == default(int) && text == "ok") return new ValidationResult(ValidationOutcome.Valid, string.Empty);
            // Exit 1 with a message is the script saying the file is bad; anything else means Python itself misbehaved.
            return process.ExitCode == 1 && text.Length > default(int)
                ? new ValidationResult(ValidationOutcome.Invalid, text)
                : new ValidationResult(ValidationOutcome.Unavailable, error.Length > default(int) ? error : "The check did not finish.");
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or IOException or OperationCanceledException)
        {
            return new ValidationResult(ValidationOutcome.Unavailable, "Python is not available.");
        }
    }
}
