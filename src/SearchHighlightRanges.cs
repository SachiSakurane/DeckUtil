using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DeckUtil;

internal readonly record struct SearchHighlightRange(int Start, int End);

internal static class SearchHighlightRanges
{
    private static readonly Regex UpgradeSuffix = new(@"\+\d*$", RegexOptions.CultureInvariant);

    public static List<SearchHighlightRange> ForTitle(string source, string query, string? reading)
    {
        var projection = Project(source, skipMarkup: false);
        var marks = new bool[projection.Text.Length];
        MarkMatches(projection.Text, query, marks);
        var matches = ToSourceRanges(projection, marks);
        if (matches.Count == 0 && reading?.Contains(query, StringComparison.OrdinalIgnoreCase) == true)
        {
            // The name dictionary has one reading per whole name, without the visual upgrade suffix.
            var suffix = UpgradeSuffix.Match(source);
            int end = suffix.Success ? suffix.Index : source.Length;
            if (end > 0)
            {
                matches.Add(new SearchHighlightRange(0, end));
            }
        }
        return matches;
    }

    public static List<SearchHighlightRange> ForDescription(string source, string query, bool japanese)
    {
        if (query.Length == 0)
        {
            return [];
        }
        var projection = Project(source, skipMarkup: true);
        var marks = new bool[projection.Text.Length];
        MarkMatches(projection.Text, query, marks);
        if (japanese)
        {
            MarkReadingMatches(projection.Text, query, marks);
        }
        return ToSourceRanges(projection, marks);
    }

    public static List<SearchHighlightRange> ForEffects(string source, Regex pattern)
    {
        var projection = Project(source, skipMarkup: true, effects: true);
        var marks = new bool[projection.Text.Length];
        foreach (Match match in pattern.Matches(projection.Text))
        {
            var highlights = match.Groups["highlight"].Captures;
            if (highlights.Count == 0)
            {
                Array.Fill(marks, true, match.Index, match.Length);
                continue;
            }

            int previousEnd = -1;
            foreach (Capture highlight in highlights)
            {
                int start = highlight.Index;
                if (previousEnd >= 0 && start >= previousEnd &&
                    projection.Text.AsSpan(previousEnd, start - previousEnd).Trim(" \t").IsEmpty)
                {
                    start = previousEnd;
                }
                previousEnd = highlight.Index + highlight.Length;
                Array.Fill(marks, true, start, previousEnd - start);
            }
        }
        return ToSourceRanges(projection, marks);
    }

    public static SearchHighlightRange ForUpgradeSuffix(string title)
    {
        var suffix = UpgradeSuffix.Match(title);
        return new SearchHighlightRange(suffix.Success ? suffix.Index : 0, title.Length);
    }

    public static List<SearchHighlightRange> Merge(IEnumerable<SearchHighlightRange> ranges)
    {
        var merged = new List<SearchHighlightRange>();
        foreach (var range in ranges.OrderBy(range => range.Start))
        {
            if (merged.Count != 0 && range.Start <= merged[^1].End)
            {
                var previous = merged[^1];
                merged[^1] = new SearchHighlightRange(previous.Start, Math.Max(previous.End, range.End));
            }
            else
            {
                merged.Add(range);
            }
        }
        return merged;
    }

    private static Projection Project(string source, bool skipMarkup, bool effects = false)
    {
        var text = new StringBuilder(source.Length);
        var sourceRanges = new List<SearchHighlightRange>(source.Length);

        void Append(int start, int end)
        {
            if (effects)
            {
                text.Append(source, start, end - start);
                for (int index = start; index < end; index++)
                {
                    sourceRanges.Add(new SearchHighlightRange(index, index + 1));
                }
                return;
            }
            while (start < end)
            {
                var rest = source.AsSpan(start, end - start);
                int length = StringInfo.GetNextTextElementLength(rest);
                string normalized = DeckSearch.NormalizeKana(rest[..length].ToString());
                text.Append(normalized);
                for (int index = 0; index < normalized.Length; index++)
                {
                    sourceRanges.Add(new SearchHighlightRange(start, start + length));
                }
                start += length;
            }
        }

        int offset = 0;
        if (skipMarkup)
        {
            foreach (Match tag in DeckSearch.DescriptionMarkup.Matches(source))
            {
                Append(offset, tag.Index);
                offset = tag.Index + tag.Length;
                if (effects)
                {
                    string icon = DeckQuickFilters.GetEffectIcon(tag.Value);
                    text.Append(icon);
                    for (int index = 0; index < icon.Length; index++)
                    {
                        sourceRanges.Add(new SearchHighlightRange(tag.Index, offset));
                    }
                }
            }
        }
        Append(offset, source.Length);
        return new Projection(text.ToString(), sourceRanges);
    }

    private static void MarkReadingMatches(string text, string query, bool[] marks)
    {
        var (readings, terms) = DeckSearch.JapaneseTextReadings.Value;
        var reading = new StringBuilder(text.Length);
        var writtenRanges = new List<SearchHighlightRange>(text.Length);
        int offset = 0;

        void AppendLiteral(int end)
        {
            while (offset < end)
            {
                reading.Append(text[offset]);
                writtenRanges.Add(new SearchHighlightRange(offset, offset + 1));
                offset++;
            }
        }

        foreach (Match term in terms.Matches(text))
        {
            AppendLiteral(term.Index);
            string kana = readings[term.Value];
            reading.Append(kana);
            offset = term.Index + term.Length;
            for (int index = 0; index < kana.Length; index++)
            {
                writtenRanges.Add(new SearchHighlightRange(term.Index, offset));
            }
        }
        AppendLiteral(text.Length);
        MarkMatches(reading.ToString(), query, marks, writtenRanges);
    }

    private static void MarkMatches(string text, string query, bool[] marks, IReadOnlyList<SearchHighlightRange>? written = null)
    {
        if (query.Length == 0)
        {
            return;
        }

        for (int offset = 0; offset <= text.Length - query.Length;)
        {
            int index = text.IndexOf(query, offset, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return;
            }
            int end = index + query.Length;
            int first = written is null ? index : written[index].Start;
            int last = written is null ? end : written[end - 1].End;
            Array.Fill(marks, true, first, last - first);
            offset = index + 1;
        }
    }

    private static List<SearchHighlightRange> ToSourceRanges(Projection projection, bool[] marks)
    {
        var matches = new List<SearchHighlightRange>();
        for (int index = 0; index < marks.Length; index++)
        {
            if (!marks[index])
            {
                continue;
            }
            var span = projection.SourceRanges[index];
            if (matches.Count != 0 && span.Start <= matches[^1].End)
            {
                var previous = matches[^1];
                matches[^1] = new SearchHighlightRange(previous.Start, Math.Max(previous.End, span.End));
            }
            else
            {
                matches.Add(span);
            }
        }
        return matches;
    }

    private sealed record Projection(string Text, IReadOnlyList<SearchHighlightRange> SourceRanges);
}
