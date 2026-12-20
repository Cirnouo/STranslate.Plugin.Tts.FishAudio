// A repeated line may belong to more than one method. Keep the union of
// deletions and insertions over every optimal alignment instead of picking
// one edit script and attributing that script to a single owner.
internal sealed record ChangedLines(int[] Before, int[] After, bool Ambiguous)
{
    internal static ChangedLines Align(string[] before, string[] after)
    {
        var n = before.Length;
        var m = after.Length;
        if ((n + 1L) * (m + 1L) > MaxCells) throw new InvalidDataException();
        var keys = new Dictionary<string, int>(StringComparer.Ordinal);
        int Key(string line)
        {
            if (!keys.TryGetValue(line, out var key))
                keys.Add(line, key = keys.Count);
            return key;
        }

        var a = before.Select(Key).ToArray();
        var b = after.Select(Key).ToArray();
        var prefix = new int[n + 1, m + 1];
        for (var i = 0; i < n; i++)
        for (var j = 0; j < m; j++)
            prefix[i + 1, j + 1] = a[i] == b[j]
                ? prefix[i, j] + 1
                : Math.Max(prefix[i + 1, j], prefix[i, j + 1]);

        var length = prefix[n, m];
        var old = new bool[n];
        var next = new bool[m];
        var bottom = new int[m + 1];
        var current = new int[m + 1];
        for (var i = n; i >= 0; i--)
        {
            for (var j = m; j >= 0; j--)
            {
                current[j] = i == n || j == m ? 0 : a[i] == b[j]
                    ? bottom[j + 1] + 1 : Math.Max(bottom[j], current[j + 1]);
                // Can an optimal path skip this particular line?
                if (i < n && prefix[i, j] + bottom[j] == length) old[i] = true;
                if (j < m && prefix[i, j] + current[j + 1] == length) next[j] = true;
            }
            (bottom, current) = (current, bottom);
        }

        static int[] Lines(bool[] flags) => Enumerable.Range(1, flags.Length).Where(i => flags[i - 1]).ToArray();
        var deleted = Lines(old);
        var inserted = Lines(next);
        return new(deleted, inserted, deleted.Length != n - length || inserted.Length != m - length);
    }

    internal const long MaxCells = 6_000_000;
}
