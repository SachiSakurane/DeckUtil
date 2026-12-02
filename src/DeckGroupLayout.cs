using System;
using System.Collections.Generic;
using Godot;

namespace DeckUtil;

internal sealed class DeckGroupLayout
{
    internal const float SpaceAboveHeader = 8;
    private const float HeaderHeight = 56;

    internal readonly record struct Group(int Key, int Count, bool Collapsed);
    internal readonly record struct Section(Group Group, float Top);
    internal readonly record struct Row(int FirstCard, int Count, float Top);

    private readonly int[] _rowByCard;

    public DeckGroupLayout(int cardCount, int columns, Vector2 cardSize, float padding,
        bool hasResultsHeading, IReadOnlyList<Group> groups)
    {
        Columns = columns;
        CardSize = cardSize;
        Padding = padding;
        _rowByCard = new int[cardCount];
        var sections = new List<Section>();
        var rows = new List<Row>();
        float top = hasResultsHeading ? SpaceAboveHeader + HeaderHeight : 0;
        int first = 0;
        if (groups.Count == 0)
        {
            AddRows(cardCount);
        }
        foreach (var group in groups)
        {
            top += SpaceAboveHeader;
            sections.Add(new Section(group, top));
            top += HeaderHeight;
            if (!group.Collapsed) AddRows(group.Count);
        }

        Sections = sections;
        Rows = rows;
        bool endsWithCards = rows.Count != 0 && (groups.Count == 0 || !groups[^1].Collapsed);
        Height = endsWithCards ? top - padding : top;

        void AddRows(int cardCountInGroup)
        {
            int end = first + cardCountInGroup;
            for (int start = first; start < end; start += columns)
            {
                int count = Math.Min(columns, end - start);
                Array.Fill(_rowByCard, rows.Count, start, count);
                rows.Add(new Row(start, count, top));
                top += cardSize.Y + padding;
            }
            first = end;
        }
    }

    public int Columns { get; }
    public Vector2 CardSize { get; }
    public float Padding { get; }
    public float Height { get; }
    public float Width => Columns * CardSize.X + (Columns - 1) * Padding;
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
