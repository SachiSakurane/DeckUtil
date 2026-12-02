using System;
using System.Collections.Generic;
using Godot;

namespace DeckUtil;

internal sealed class DeckGroupLayout
{
    private const float SpaceAboveHeader = 8;
    private const float HeaderHeight = 56;

    internal readonly record struct Section(int Key, int Count, float Top);
    internal readonly record struct Row(int FirstCard, int Count, float Top);

    private readonly int[] _rowByCard;

    public DeckGroupLayout(IReadOnlyList<int> keys, int columns, Vector2 cardSize, float padding)
    {
        Columns = columns;
        CardSize = cardSize;
        Padding = padding;
        _rowByCard = new int[keys.Count];
        var sections = new List<Section>();
        var rows = new List<Row>();
        float top = 0;
        for (int first = 0; first < keys.Count;)
        {
            int end = first + 1;
            while (end < keys.Count && keys[end] == keys[first])
            {
                end++;
            }

            top += SpaceAboveHeader;
            sections.Add(new Section(keys[first], end - first, top));
            top += HeaderHeight;
            for (int start = first; start < end; start += columns)
            {
                int count = Math.Min(columns, end - start);
                Array.Fill(_rowByCard, rows.Count, start, count);
                rows.Add(new Row(start, count, top));
                top += cardSize.Y + padding;
            }
            first = end;
        }

        Sections = sections;
        Rows = rows;
        Height = Math.Max(0, top - padding);
    }

    public int Columns { get; }
    public Vector2 CardSize { get; }
    public float Padding { get; }
    public float Height { get; }
    public int CardCount => _rowByCard.Length;
    public IReadOnlyList<Section> Sections { get; }
    public IReadOnlyList<Row> Rows { get; }

    public int RowIndexOf(int cardIndex) => _rowByCard[cardIndex];

    public Vector2 CardCenter(int cardIndex)
    {
        var row = Rows[RowIndexOf(cardIndex)];
        return new Vector2((cardIndex - row.FirstCard) * (CardSize.X + Padding), row.Top) + CardSize * 0.5f;
    }

    public int WindowStart(float top, int holderRows)
    {
        int lastChunk = (CardCount - 1) / Columns;
        int firstChunk = Math.Min(FirstCardAt(top - Padding) / Columns, Math.Max(0, lastChunk + 1 - holderRows));
        return firstChunk * Columns;
    }

    private int FirstCardAt(float top)
    {
        int lower = 0;
        int upper = Rows.Count - 1;
        while (lower < upper)
        {
            int middle = (lower + upper) / 2;
            if (Rows[middle].Top + CardSize.Y < top)
            {
                lower = middle + 1;
            }
            else
            {
                upper = middle;
            }
        }
        return Rows[lower].FirstCard;
    }
}
