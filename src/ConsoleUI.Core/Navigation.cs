namespace ConsoleUI.Core;

public enum Move { Left, Right, Up, Down }

public static class GridNavigation
{
    /// <summary>New selected index in a grid filled row by row. Never leaves the grid.</summary>
    public static int Next(int index, int count, int columns, Move move)
    {
        if (count <= 0) return -1;
        columns = Math.Max(1, columns);
        index = Math.Clamp(index, 0, count - 1);
        switch (move)
        {
            case Move.Left: return Math.Max(0, index - 1);
            case Move.Right: return Math.Min(count - 1, index + 1);
            case Move.Up: return index - columns >= 0 ? index - columns : index;
            default:
                if (index + columns < count) return index + columns;
                // The last row is shorter: go to its last tile.
                return index / columns < (count - 1) / columns ? count - 1 : index;
        }
    }

    /// <summary>Like Next, for several rows or grids one below the other, counted as one list.</summary>
    public static int NextInSections(int index, IReadOnlyList<int> sizes, int columns, Move move)
    {
        var count = sizes.Sum();
        if (count <= 0) return -1;
        columns = Math.Max(1, columns);
        index = Math.Clamp(index, 0, count - 1);
        if (move == Move.Left) return Math.Max(0, index - 1);
        if (move == Move.Right) return Math.Min(count - 1, index + 1);

        var section = 0;
        var start = 0;
        while (index >= start + sizes[section]) start += sizes[section++];
        var local = index - start;
        var next = Next(local, sizes[section], columns, move);
        if (next != local) return start + next;

        var column = local % columns;
        if (move == Move.Up)
        {
            for (var s = section - 1; s >= 0; s--)
            {
                start -= sizes[s];
                if (sizes[s] == 0) continue;
                return start + Math.Min(sizes[s] - 1, (sizes[s] - 1) / columns * columns + column);
            }
            return index;
        }
        start += sizes[section];
        for (var s = section + 1; s < sizes.Count; s++)
            if (sizes[s] > 0) return start + Math.Min(sizes[s] - 1, column);
        return index;
    }
}
