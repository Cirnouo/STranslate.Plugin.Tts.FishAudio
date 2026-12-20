using static TestAssertions;

internal static class MethodInspectionSuite
{
    private static readonly string Digest = new('a', 64);
    private const string Path = "tests/Example.cs";

    internal static void Alignments()
    {
        // An independent oracle enumerates every subsequence, including both
        // possible deletions of a repeated line at the beginning or end.
        var inputs = Enumerable.Range(0, 5).SelectMany(length => Enumerable.Range(0, 1 << length)
            .Select(bits => Enumerable.Range(0, length).Select(i => (bits & (1 << i)) == 0 ? "a" : "b").ToArray())).ToArray();
        foreach (var left in inputs)
        foreach (var right in inputs)
        {
            var choices = (from a in Subsets(left)
                           join b in Subsets(right) on a.Text equals b.Text
                           select (Size: a.Text.Length, Old: a.Skipped, New: b.Skipped)).ToArray();
            var length = choices.Max(choice => choice.Size);
            var best = choices.Where(item => item.Size == length).ToArray();
            var old = best.SelectMany(item => item.Old).Distinct().Order().ToArray();
            var next = best.SelectMany(item => item.New).Distinct().Order().ToArray();
            var actual = ChangedLines.Align(left, right);
            AssertEnumerableEqual(old, actual.Before, "Keep all possible old coordinates");
            AssertEnumerableEqual(next, actual.After, "Keep all possible new coordinates");
            AssertEqual(best.Length > 1, actual.Ambiguous, "Flag multiple coordinate assignments");
        }

        static IEnumerable<(string Text, int[] Skipped)> Subsets(string[] lines)
        {
            for (var mask = 0; mask < 1 << lines.Length; mask++)
            {
                var kept = string.Concat(lines.Where((_, index) => (mask & (1 << index)) != 0));
                var skipped = Enumerable.Range(1, lines.Length).Where(n => (mask & (1 << (n - 1))) == 0).ToArray();
                yield return (kept, skipped);
            }
        }
    }

    internal static void Roles()
    {
        var old = Map("suite/retired");
        var next = Map("suite/replacement");
        string[] lines = ["run();", "body();", "assert();", "elsewhere();"];
        var shared = MethodInspection.Describe(Path, lines, [lines[0], "changed();", .. lines[2..]], old, next);
        AssertEnumerableEqual(new[] { "suite/common", "suite/replacement", "suite/retired" },
            shared.CandidateIds, "Union of old and new body owners");
        AssertEqual("body", shared.After!.Hits!.Single().Role, "No overlap with the prior point ending at column one");
        var callback = MethodInspection.Describe(Path, lines, [.. lines[..2], "changed();", lines[3]], old, next);
        AssertEnumerableEqual(new[] { "suite/replacement", "suite/retired" }, callback.CandidateIds, "Conditional owners only");
        AssertEqual(640d, callback.Before!.Hits!.Single().Width!.Value, "Check width is local to the step");
        var wrapper = MethodInspection.Describe(Path, lines, ["new();", .. lines[1..]], old, next);
        AssertEqual(2, wrapper.Before!.Hits!.Single().CaseIds.Length, "Shared wrappers retain both owners");
        var deletion = MethodInspection.Describe(Path, lines, [], old, null);
        AssertEqual("unchanged", deletion.After!.Status, "No invented new candidate for a deletion");
        AssertEnumerableEqual(new[] { 4 }, deletion.Before!.Unmapped, "Unmapped changes do not disappear");
        var added = MethodInspection.Describe(Path, [], lines, null, next);
        AssertEnumerableEqual(new[] { "suite/common", "suite/replacement" }, added.CandidateIds, "New document owners");
        var partial = MethodInspection.Describe(Path, lines, ["other", .. lines[1..]], null, next);
        AssertEqual("missing-method-evidence", partial.Before!.Status, "Do not use current bindings for old lines");
        AssertEqual(2, partial.CandidateIds!.Length, "Retain known candidates");
    }

    internal static void Points()
    {
        var map = Map("suite/one");
        var other = map.Methods[0] with { Source = map.Methods[0].Source! with { Points = [new(2, 1, 2, 2)] } };
        var sameLine = map with { Methods = [other, .. map.Methods[1..]] };
        var result = MethodInspection.Describe(Path, [], ["x", "z", "assert();"], null, sameLine);
        AssertEqual(2, result.After!.Hits!.Count(hit => hit.Lines.Contains(2)), "Shared line includes every role");
        var invalid = MethodInspection.Describe(Path, [], ["x", "z", "x"], null, map);
        AssertEqual("invalid-span", invalid.After!.Status, "Reject points outside the file");
        AssertEnumerableEqual(new[] { 3 }, invalid.After.Unmapped, "Out-of-bounds check stays unresolved");
        var duplicate = MethodInspection.Describe(Path, ["a", "a", "assert();"], ["a", "assert();"], map, null);
        AssertEqual(true, duplicate.Ambiguous!.Value, "Do not anchor repeated prefix greedily");
        AssertEnumerableEqual(new[] { 1, 2 }, duplicate.Before!.Lines, "Both old positions remain possible");
    }

    internal static void Text()
    {
        AssertEnumerableEqual(new[] { "a", "b", "" }, MethodInspection.Decode("\uFEFFa\r\nb\n"u8.ToArray()),
            "Ignore the preamble for columns and retain the terminal line");
        AssertEqual(0, MethodInspection.Decode([]).Length, "Empty blobs are valid");
        foreach (var bytes in new byte[][] { [0xff], [0], "a\rb"u8.ToArray(), "  # line 24"u8.ToArray() })
        {
            try { MethodInspection.Decode(bytes); }
            catch (MethodInspection.Unsupported) { continue; }
            throw new InvalidOperationException("Unsupported source text accepted");
        }
        try { ChangedLines.Align(new string[2500], new string[2500]); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Expected a bounded alignment");
    }

    private static MethodMap Map(string id)
    {
        MethodSite Site(int token, SourcePoint point) => new(token, "Sample", "Method", false, "mapped",
            new(Path, Digest, "equal", Digest, [point]));
        return new(Guid.NewGuid(), "matched", Digest,
            [Site(1, new(1, 1, 2, 1)), Site(2, new(2, 1, 2, 2)), Site(3, new(3, 1, 3, 7))],
            [new("suite/common", 1, new(new("en", false, 1), 2, [new(640, null)])),
             new(id, 1, new(new("zh-cn", true, 1), 2, [new(640, 3)]))]);
    }
}
