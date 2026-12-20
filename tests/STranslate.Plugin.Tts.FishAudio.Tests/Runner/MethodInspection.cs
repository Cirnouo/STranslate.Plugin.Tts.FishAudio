using System.Text;

internal sealed record MethodHit(string Role, int Token, string Type, string Name, double? Width,
    int[] Lines, string[] CaseIds);
internal sealed record LineOwners(string Status, int[] Lines, int[] Unmapped, MethodHit[]? Hits);
internal sealed record MethodFile(string Path, string Status, bool? Ambiguous, LineOwners? Before, LineOwners? After,
    string[]? CandidateIds);
internal sealed record MethodImpact(string Scope, MethodFile[] Files);

// Read only committed C# blobs. Each comparison has its own deterministic
// limits so one exhausted baseline cannot suppress the previous-tip result.
internal sealed class MethodInspection(string root)
{
    internal sealed class Unsupported(string reason) : Exception(reason) { }
    private const int MaxBytes = 1_048_576;
    private int remainingBytes = 8 * MaxBytes;
    private int remainingReads = 64;
    private long remainingCells = 12_000_000;

    internal async Task<MethodImpact> CompareAsync(RegressionTree before, RegressionTree after,
        BindingEvidence left, BindingEvidence right)
    {
        var files = new List<MethodFile>();
        var old = left.Manifest?.MethodBindings;
        var next = right.Manifest?.MethodBindings;
        foreach (var change in before.Compare(after))
        {
            if (!change.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) continue;
            var path = change.Path;
            MethodFile Unknown(string reason) => new(path, reason, null, null, null, null);
            if (change.Before is { Kind: not "file" } || change.After is { Kind: not "file" })
            {
                files.Add(Unknown("non-regular-input"));
                continue;
            }
            if (change.After?.ObjectId == change.Before?.ObjectId)
            {
                files.Add(Unknown("mode-only"));
                continue;
            }
            if (old is null && next is null)
            {
                files.Add(Unknown("missing-method-evidence"));
                continue;
            }
            if (!HasSource(old, path) && !HasSource(next, path))
            {
                files.Add(Unknown("no-mapped-document"));
                continue;
            }

            try
            {
                var a = await ReadAsync(before, path);
                var b = await ReadAsync(after, path);
                var cost = (a.Length + 1L) * (b.Length + 1L);
                if (cost > ChangedLines.MaxCells || cost > remainingCells)
                {
                    files.Add(Unknown("alignment-limit"));
                    continue;
                }
                remainingCells -= cost;
                files.Add(Describe(path, a, b, old, next));
            }
            catch (Unsupported error) { files.Add(Unknown(error.Message)); }
        }
        return new("direct-sequence-points-only", files.ToArray());

        static bool HasSource(MethodMap? map, string path) =>
            map?.Methods.Any(site => site.Source?.Path == path) == true;
    }

    private async Task<string[]> ReadAsync(RegressionTree tree, string path)
    {
        if (tree.BlobId(path) is not { } oid) return [];
        var length = tree.BlobSize(path);
        if (length > MaxBytes || length > remainingBytes || remainingReads <= 0)
            throw new Unsupported("input-limit");
        remainingReads--;
        remainingBytes -= (int)length;
        var bytes = await RegressionSource.ReadGitObjectsAsync(root, ["cat-file", "blob", oid]);
        if (bytes is null || bytes.Length != length) throw new Unsupported("missing-blob");
        return Decode(bytes);
    }

    internal static string[] Decode(byte[] bytes)
    {
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { throw new Unsupported("unsupported-encoding"); }
        if (text.StartsWith('\ufeff')) text = text[1..];
        text = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (text.IndexOfAny(['\0', '\r', '\u0085', '\u2028', '\u2029']) >= 0)
            throw new Unsupported("unsupported-source-text");
        if (text.Length == 0) return [];
        if (text.Count(c => c == '\n') > 16_384) throw new Unsupported("input-limit");
        var lines = text.Split('\n');
        if (lines.Any(line =>
        {
            var trimmed = line.TrimStart();
            return trimmed.StartsWith('#') && trimmed[1..].TrimStart().StartsWith("line", StringComparison.Ordinal);
        }))
            throw new Unsupported("line-directive");
        return lines;
    }

    internal static MethodFile Describe(string path, string[] before, string[] after, MethodMap? old, MethodMap? next)
    {
        var diff = ChangedLines.Align(before, after);
        if (diff.Before.Length == 0 && diff.After.Length == 0)
            return new(path, "no-source-line-change", false, null, null, null);
        var left = Owners(old, path, before, diff.Before);
        var right = Owners(next, path, after, diff.After);
        var ids = (left.Hits ?? []).Concat(right.Hits ?? []).SelectMany(hit => hit.CaseIds)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        return new(path, "partial", diff.Ambiguous, left, right, ids.Length == 0 ? null : ids);
    }

    private static LineOwners Owners(MethodMap? map, string path, string[] source, int[] changed)
    {
        if (changed.Length == 0) return new("unchanged", [], [], []);
        if (map is null) return new("missing-method-evidence", changed, changed, null);
        var points = map.Methods.Where(site => site.Source?.Path == path).Sum(site => (long)site.Source!.Points.Length);
        if (points * changed.Length > ChangedLines.MaxCells)
            return new("mapping-limit", changed, changed, null);
        var remaining = changed.ToHashSet();
        var hits = new List<MethodHit>();
        var invalid = false;
        foreach (var site in map.Methods)
        {
            if (site.Source is not { } doc || doc.Path != path) continue;
            if (doc.Points.Any(point => !Valid(point, source)))
            {
                invalid = true;
                continue;
            }
            // A line diff cannot distinguish neighboring expressions on the
            // same line. Keep every owner, including wrappers shared by IDs.
            var lines = changed.Where(line => doc.Points.Any(point => Intersects(point, line))).ToArray();
            if (lines.Length == 0) continue;
            foreach (var group in References(map.Entries, site.Token).GroupBy(x => (x.Role, x.Width)))
            {
                hits.Add(new(group.Key.Role, site.Token, site.Type, site.Name, group.Key.Width, lines,
                    group.Select(x => x.Id).Distinct(StringComparer.Ordinal).ToArray()));
                remaining.ExceptWith(lines);
            }
        }
        return new(invalid ? "invalid-span" : remaining.Count != 0 ? "unmapped-lines" : "mapped",
            changed, remaining.Order().ToArray(), hits.ToArray());
    }

    private static bool Valid(SourcePoint point, string[] source) =>
        point.Line >= 1 && point.EndLine >= point.Line && point.EndLine <= source.Length &&
        point.Column >= 1 && point.Column <= source[point.Line - 1].Length + 1 &&
        point.EndColumn >= 1 && point.EndColumn <= source[point.EndLine - 1].Length + 1 &&
        (point.Line < point.EndLine || point.Column < point.EndColumn);

    private static bool Intersects(SourcePoint point, int line) =>
        point.Line <= line && (point.EndLine > line || point.EndLine == line && point.EndColumn > 1);

    private static IEnumerable<(string Id, string Role, double? Width)> References(CaseMethod[] entries, int token)
    {
        foreach (var item in entries)
        {
            if (item.Entry == token) yield return (item.Id, "entry", null);
            if (item.Matrix is not { } matrix) continue;
            if (matrix.Body == token) yield return (item.Id, "body", null);
            foreach (var step in matrix.Steps)
                if (step.Check == token) yield return (item.Id, "conditional-check", step.Width);
        }
    }
}
