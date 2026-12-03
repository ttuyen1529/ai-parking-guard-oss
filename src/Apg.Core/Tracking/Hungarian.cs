namespace Apg.Core.Tracking;

/// <summary>
/// Ghép cặp chi phí nhỏ nhất (thuật toán Hungarian, O(n³)) có ngưỡng như <c>linear_assignment</c> của ByteTrack:
/// cặp có chi phí &gt; <paramref name="thresh"/> coi như không ghép.
/// </summary>
public static class Hungarian
{
    public static (List<(int Row, int Col)> Matches, List<int> UnmatchedRows, List<int> UnmatchedCols) Solve(double[,] cost, double thresh)
    {
        ArgumentNullException.ThrowIfNull(cost);
        int rows = cost.GetLength(0), cols = cost.GetLength(1);
        var matches = new List<(int, int)>();
        if (rows == 0 || cols == 0)
        {
            return (matches, [.. Enumerable.Range(0, rows)], [.. Enumerable.Range(0, cols)]);
        }

        // Ma trận vuông n×n, ô ngoài và ô vượt ngưỡng đặt chi phí lớn (thresh + 1e-4 tương đương "không ghép" của lapjv cost_limit).
        var n = Math.Max(rows, cols);
        var big = thresh + 1e-4;
        var a = new double[n + 1, n + 1];
        for (var i = 1; i <= n; i++)
        {
            for (var j = 1; j <= n; j++)
            {
                a[i, j] = i <= rows && j <= cols ? Math.Min(cost[i - 1, j - 1], big) : big;
            }
        }

        var u = new double[n + 1];
        var v = new double[n + 1];
        var p = new int[n + 1];
        var way = new int[n + 1];
        for (var i = 1; i <= n; i++)
        {
            p[0] = i;
            var j0 = 0;
            var minv = Enumerable.Repeat(double.PositiveInfinity, n + 1).ToArray();
            var used = new bool[n + 1];
            do
            {
                used[j0] = true;
                int i0 = p[j0], j1 = 0;
                var delta = double.PositiveInfinity;
                for (var j = 1; j <= n; j++)
                {
                    if (used[j])
                    {
                        continue;
                    }

                    var cur = a[i0, j] - u[i0] - v[j];
                    if (cur < minv[j])
                    {
                        minv[j] = cur;
                        way[j] = j0;
                    }

                    if (minv[j] < delta)
                    {
                        delta = minv[j];
                        j1 = j;
                    }
                }

                for (var j = 0; j <= n; j++)
                {
                    if (used[j])
                    {
                        u[p[j]] += delta;
                        v[j] -= delta;
                    }
                    else
                    {
                        minv[j] -= delta;
                    }
                }

                j0 = j1;
            }
            while (p[j0] != 0);

            do
            {
                var j1 = way[j0];
                p[j0] = p[j1];
                j0 = j1;
            }
            while (j0 != 0);
        }

        var rowMatched = new bool[rows];
        var colMatched = new bool[cols];
        for (var j = 1; j <= n; j++)
        {
            var i = p[j];
            if (i >= 1 && i <= rows && j <= cols && cost[i - 1, j - 1] <= thresh)
            {
                matches.Add((i - 1, j - 1));
                rowMatched[i - 1] = true;
                colMatched[j - 1] = true;
            }
        }

        matches.Sort();
        return (matches, [.. Enumerable.Range(0, rows).Where(r => !rowMatched[r])], [.. Enumerable.Range(0, cols).Where(c => !colMatched[c])]);
    }
}
