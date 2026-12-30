namespace Taliesin.Core;

/// <summary>A paragraph as far as page layout cares: the height of each of its lines, the gap after it, and whether it starts a new page.</summary>
public sealed record PageBlock(IReadOnlyList<double> LineHeights, double SpaceAfter, bool BreakBefore);

/// <summary>
/// Lines of one paragraph that sit together on one page. <paramref name="Top"/> is measured from the top of that page's
/// text area, and <paramref name="Offset"/> from the top of the paragraph.
/// </summary>
public readonly record struct PageSegment(int Page, int FirstLine, int LineCount, double Offset, double Top, double Height);

/// <summary>Shares paragraphs out over pages of a fixed height, a line at a time.</summary>
public static class Paginator
{
    /// <summary>Rounding room, so that lines which exactly fill a page stay on it.</summary>
    private const double Tolerance = 0.001;

    /// <summary>The pages each paragraph's lines fall on. A line taller than a whole page gets a page to itself.</summary>
    public static IReadOnlyList<IReadOnlyList<PageSegment>> Flow(IReadOnlyList<PageBlock> blocks, double pageHeight)
    {
        var result = new List<IReadOnlyList<PageSegment>>(blocks.Count);
        var page = 0;
        var y = 0.0;
        var used = false;
        foreach (var block in blocks)
        {
            if (block.BreakBefore && used) NextPage();
            var segments = new List<PageSegment>();
            int first = 0, count = 0;
            double offset = 0, top = y, height = 0;
            foreach (var line in block.LineHeights)
            {
                if (used && y + line > pageHeight + Tolerance)
                {
                    if (count > 0) segments.Add(new PageSegment(page, first, count, offset, top, height));
                    first += count;
                    offset += height;
                    count = 0;
                    height = 0;
                    NextPage();
                    top = 0;
                }
                count++;
                height += line;
                y += line;
                used = true;
            }
            if (count > 0) segments.Add(new PageSegment(page, first, count, offset, top, height));
            y += block.SpaceAfter;
            result.Add(segments);
        }
        return result;

        void NextPage()
        {
            page++;
            y = 0;
            used = false;
        }
    }
}
