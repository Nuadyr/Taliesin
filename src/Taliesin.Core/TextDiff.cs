namespace Taliesin.Core;

public enum DiffKind { Same, Added, Removed }

public sealed record DiffLine(DiffKind Kind, string Text);

/// <summary>Compares two documents paragraph by paragraph.</summary>
public static class TextDiff
{
    // Above this many table cells the changed stretch is shown as one block removed and one added, rather than matched line by line.
    private const long MaxCells = 4_000_000;

    public static IReadOnlyList<DiffLine> Compare(IReadOnlyList<string> before, IReadOnlyList<string> after)
    {
        var result = new List<DiffLine>();
        var start = default(int);
        while (start < before.Count && start < after.Count && before[start] == after[start]) start++;
        var endBefore = before.Count;
        var endAfter = after.Count;
        while (endBefore > start && endAfter > start && before[endBefore - 1] == after[endAfter - 1])
        {
            endBefore--;
            endAfter--;
        }

        for (var i = default(int); i < start; i++) result.Add(new DiffLine(DiffKind.Same, before[i]));
        var n = endBefore - start;
        var m = endAfter - start;
        if ((long)n * m > MaxCells)
        {
            for (var i = start; i < endBefore; i++) result.Add(new DiffLine(DiffKind.Removed, before[i]));
            for (var j = start; j < endAfter; j++) result.Add(new DiffLine(DiffKind.Added, after[j]));
        }
        else
        {
            // table[i, j] is the length of the longest common run of lines from before[start + i ..] and after[start + j ..].
            var table = new int[n + 1, m + 1];
            for (var i = n - 1; i >= default(int); i--)
                for (var j = m - 1; j >= default(int); j--)
                    table[i, j] = before[start + i] == after[start + j] ? table[i + 1, j + 1] + 1 : Math.Max(table[i + 1, j], table[i, j + 1]);
            int x = default, y = default;
            while (x < n && y < m)
            {
                if (before[start + x] == after[start + y])
                {
                    result.Add(new DiffLine(DiffKind.Same, before[start + x]));
                    x++;
                    y++;
                }
                else if (table[x + 1, y] >= table[x, y + 1]) result.Add(new DiffLine(DiffKind.Removed, before[start + x++]));
                else result.Add(new DiffLine(DiffKind.Added, after[start + y++]));
            }
            while (x < n) result.Add(new DiffLine(DiffKind.Removed, before[start + x++]));
            while (y < m) result.Add(new DiffLine(DiffKind.Added, after[start + y++]));
        }
        for (var i = endBefore; i < before.Count; i++) result.Add(new DiffLine(DiffKind.Same, before[i]));
        return result;
    }
}
