using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

internal sealed class RegressionSourceIdentity
{
    public string? Commit { get; set; }
    public string? Tree { get; set; }
    public string Fingerprint { get; set; } = "";
    public bool Dirty { get; set; }
    public bool Available { get; set; }
    public bool DirtyScopeRecorded { get; set; }
    public string[] DirtyAffectedIds { get; set; } = [];
    public string[] DirtyRuleIds { get; set; } = [];
    public string[] DirtyRecommendedGroups { get; set; } = [];
}

internal sealed class RegressionSource
{
    internal string? Root { get; private init; }
    internal RegressionSourceIdentity Identity { get; private init; } = new();
    private RegressionChange[]? DirtyFiles { get; init; }
    private UntrackedCapture? Untracked { get; init; }

    internal void RecordDirtyScope(IReadOnlyList<RegressionCase> registry)
    {
        if (!Identity.Available || !Identity.Dirty || DirtyFiles is null || Identity.Commit is null) return;
        var impact = RegressionImpact.SelectChanges(registry, new(Identity.Commit, DirtyFiles));
        Identity.DirtyScopeRecorded = true;
        Identity.DirtyAffectedIds = impact.Ids.Order(StringComparer.Ordinal).ToArray();
        Identity.DirtyRuleIds = [RegressionImpact.ScopeVersion, .. impact.RuleIds];
        Identity.DirtyRecommendedGroups = impact.RecommendedGroups;
    }

    // A run can have explicit or unfinished cases even when its working-tree edits are all prose.
    // Persist only reviewed repository paths after independently checking the same HEAD and diff.
    internal async Task<string[]?> ReviewedDocumentEditsAsync()
    {
        if (!Identity.DirtyScopeRecorded || Identity.Commit is not { } head || Identity.DirtyAffectedIds.Length != 0 ||
            DirtyFiles is not { Length: > 0 } ||
            DirtyFiles.Any(file => !file.IsRegularEdit || DocumentImpact.ForEdit(file.Path) is not { Exempt: true }))
            return null;
        return await StillMatchesAsync(head, new(head, DirtyFiles))
            ? DirtyFiles.Select(file => file.Path).Order(StringComparer.Ordinal).ToArray()
            : null;
    }

    internal static async Task<RegressionSource> CaptureAsync()
    {
        var sourceRoot = FindSourceRoot();
        if (sourceRoot is null)
            return new RegressionSource { Identity = new() { Fingerprint = Convert.ToHexStringLower(SHA256.HashData("unavailable"u8)) } };
        var rootOutput = await CommandAsync(sourceRoot, "git", ["rev-parse", "--show-toplevel"]);
        var root = rootOutput is null ? null : Encoding.UTF8.GetString(rootOutput).Trim();
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root) || !string.Equals(Path.GetFullPath(root), sourceRoot, StringComparison.OrdinalIgnoreCase))
        {
            // A missing or foreign Git root cannot borrow the caller's checkout identity.
            return new RegressionSource { Root = sourceRoot, Identity = new() { Fingerprint = Convert.ToHexStringLower(SHA256.HashData("unavailable"u8)) } };
        }
        var head = await CommandAsync(root, "git", ["rev-parse", "HEAD"]);
        var tree = await CommandAsync(root, "git", ["rev-parse", "HEAD^{tree}"]);
        // A cold checkout may need to traverse and compare every tracked file.
        // Give this one read a single deadline across process exit and both drains.
        byte[]? diff;
        using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
            diff = await CommandAsync(root, "git", ["diff", "--binary", "HEAD", "--"], deadline.Token);
        var others = await CommandAsync(root, "git", ["ls-files", "--others", "--exclude-standard", "-z"]);
        if (head is null || tree is null || diff is null || others is null)
            return new RegressionSource { Root = root, Identity = new() { Fingerprint = Convert.ToHexStringLower(SHA256.HashData("unavailable"u8)) } };
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(head);
        hash.AppendData(tree);
        hash.AppendData(diff);
        hash.AppendData(others);
        var commit = SafeHash(head);
        var untracked = others.Length == 0 ? null :
            await UntrackedCapture.ReadAsync(root, commit ?? "", others, hash);
        var dirtyNames = diff.Length == 0 ? [] : await RawDiffAsync(root, "HEAD");
        var dirty = dirtyNames is null ? null : RegressionChange.ParseLocal(dirtyNames, others, commit, untracked);
        return new RegressionSource
        {
            Root = root,
            DirtyFiles = dirty,
            Untracked = dirty is null || commit is null ? null : untracked,
            Identity = new()
            {
                Commit = commit, Tree = SafeHash(tree), Fingerprint = Convert.ToHexStringLower(hash.GetHashAndReset()),
                Dirty = diff.Length != 0 || others.Length != 0, Available = true
            }
        };
    }

    internal static string? FindSourceRoot()
    {
        // The executable's ancestry remains stable when an absolute build/run command is
        // invoked from another checkout. The ignored standalone harness has the same owner.
        var assemblyDirectory = Path.GetDirectoryName(typeof(RegressionSource).Assembly.Location);
        for (var directory = new DirectoryInfo(assemblyDirectory ?? AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var root = directory.FullName;
            if (File.Exists(Path.Combine(root, "global.json")) &&
                File.Exists(Path.Combine(root, "STranslate.Plugin.Tts.FishAudio", "STranslate.Plugin.Tts.FishAudio.csproj")) &&
                File.Exists(Path.Combine(root, "tests", "STranslate.Plugin.Tts.FishAudio.Tests", "STranslate.Plugin.Tts.FishAudio.Tests.csproj")))
                return root;
        }
        return null;
    }

    internal async Task<RegressionChanges?> ChangesAsync(string baseRef, string? previousTip = null, string? pushHead = null)
    {
        var branch = await CompareAsync(baseRef, pushHead);
        if (branch is null || previousTip is null) return branch;
        var update = await CompareAsync(previousTip, pushHead);
        return update?.BaseCommit == previousTip ? branch.WithPrevious(update) : null;
    }

    private async Task<RegressionChanges?> CompareAsync(string baseRef, string? pushHead)
    {
        if (Root is null || !Identity.Available) return null;
        if (pushHead is not null && (Identity.Dirty || Identity.Commit != pushHead)) return null;
        var mergeBaseBytes = await CommandAsync(Root, "git", ["merge-base", pushHead ?? "HEAD", baseRef]);
        var mergeBase = mergeBaseBytes is null ? null : SafeHash(mergeBaseBytes);
        if (mergeBase is null) return null;
        var changes = await ChangesSinceCommitAsync(mergeBase, pushHead);
        if (changes is null) return null;
        // Only the affected comparison uses content proofs. Recovery without them stays conservative.
        for (var index = 0; index < changes.Files.Length; index++)
        {
            var file = changes.Files[index];
            if (!file.IsRegularEdit) continue;
            if (file.Path == ManifestImpact.FileName && await MatchesContentAsync(Root, mergeBase, pushHead, file.Path, ManifestImpact.VersionOnly))
                changes.Files[index] = file with { Content = RegressionContent.ManifestVersion };
            else if (LanguageImpact.IsDictionary(file.Path) && await MatchesContentAsync(Root, mergeBase, pushHead, file.Path, LanguageImpact.OnlyNoticeChanged))
                changes.Files[index] = file with { Content = RegressionContent.ModelNotice };
        }
        return changes;
    }

    private static async Task<byte[]?> ReadBlobAsync(string root, string commit, string relativePath)
    {
        var revision = commit + ":" + relativePath;
        var size = await CommandAsync(root, "git", ["cat-file", "-s", revision]);
        if (size is null || !int.TryParse(Encoding.ASCII.GetString(size), out var length) ||
            length is <= 0 or > RegressionChange.MaxContentBytes) return null;
        var blob = await CommandAsync(root, "git", ["cat-file", "blob", revision]);
        return blob?.Length == length ? blob : null;
    }

    private static async Task<bool> MatchesContentAsync(string root, string commit, string? pushHead,
        string relativePath, Func<byte[]?, byte[]?, bool> matches)
    {
        var before = await ReadBlobAsync(root, commit, relativePath);
        if (before is null) return false;
        if (pushHead is not null)
        {
            var committed = await ReadBlobAsync(root, pushHead, relativePath);
            return committed is not null && matches(before, committed);
        }
        try
        {
            var path = root;
            foreach (var name in relativePath.Split('/'))
            {
                path = Path.Combine(path, name);
                if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return false;
            }
            using var input = File.OpenRead(path);
            if (input.Length is <= 0 or > RegressionChange.MaxContentBytes) return false;
            var after = new byte[(int)input.Length];
            await input.ReadExactlyAsync(after);
            return input.ReadByte() == -1 && matches(before, after);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    internal async Task<RegressionChanges?> ChangesSinceCommitAsync(string? commit, string? pushHead = null)
    {
        if (Root is null || !Identity.Available || commit is null || commit.Length is not (40 or 64) || !commit.All(Uri.IsHexDigit)) return null;
        // Only ordinary local checks include working-tree edits. Pushes compare two
        // immutable commits even if an editor happens to touch this checkout.
        if (pushHead is not null && pushHead != Identity.Commit) return null;
        var diff = await RawDiffAsync(Root, commit, pushHead);
        byte[]? others = pushHead is not null ? [] :
            await CommandAsync(Root, "git", ["ls-files", "--others", "--exclude-standard", "-z"]);
        if (diff is null || others is null) return null;
        // Never promote an untracked entry to a Git addition. A duplicate
        // (e.g. staged removal followed by recreation) invalidates the capture.
        var files = pushHead is null
            ? RegressionChange.ParseLocal(diff, others, Identity.Commit, Untracked)
            : RegressionChange.Parse(diff, others);
        return files is null ? null : new(commit, files) { PushHead = pushHead };
    }

    internal async Task<bool> StillMatchesAsync(string baseRef, RegressionChanges expected)
    {
        var current = await CaptureAsync();
        return MatchesSnapshot(Identity, expected, current.Identity, await current.ChangesAsync(baseRef, expected.PreviousTip, expected.PushHead));
    }

    internal async Task<bool> StillMatchesRepairAsync(RegressionChanges expected)
    {
        // Recovery compares the recorded commit directly. A merge base can
        // describe a different set of changes on diverging histories.
        var current = await CaptureAsync();
        return MatchesSnapshot(Identity, expected, current.Identity, await current.ChangesSinceCommitAsync(expected.BaseCommit));
    }

    internal static bool MatchesSnapshot(RegressionSourceIdentity original, RegressionChanges expected,
        RegressionSourceIdentity current, RegressionChanges? observed) =>
        original.Available && current.Available && original.Commit is not null && original.Commit == current.Commit &&
        original.Tree is not null && original.Tree == current.Tree && original.Fingerprint.Length != 0 &&
        original.Fingerprint == current.Fingerprint && expected.Files.Length != 0 && observed is not null &&
        expected.BaseCommit == observed.BaseCommit && expected.PreviousTip == observed.PreviousTip && expected.PushHead == observed.PushHead &&
        expected.Files.SequenceEqual(observed.Files);

    private static Task<byte[]?> RawDiffAsync(string root, string commit, string? pushHead = null)
    {
        string[] revisions = pushHead is null ? [commit] : [commit, pushHead];
        return CommandAsync(root, "git", ["diff", "--raw", "--no-abbrev", "--no-renames", "--no-ext-diff",
            "--no-textconv", "--ignore-submodules=none", "-z", .. revisions, "--"]);
    }

    private static string? SafeHash(byte[] bytes)
    {
        var value = Encoding.UTF8.GetString(bytes).Trim();
        return value.Length is 40 or 64 && value.All(Uri.IsHexDigit) ? value.ToLowerInvariant() : null;
    }

    internal static bool HasConsistentCleanIdentity(RegressionSourceIdentity identity)
    {
        if (!identity.Available || identity.Dirty || identity.Commit is not { Length: 40 or 64 } commit ||
            identity.Tree is not { Length: 40 or 64 } tree || !commit.All(Uri.IsHexDigit) || !tree.All(Uri.IsHexDigit))
            return false;
        // A clean capture hashes only these two canonical Git output lines: it has no
        // diff, untracked paths or file hashes that could explain another fingerprint.
        var bytes = Encoding.UTF8.GetBytes(commit.ToLowerInvariant() + "\n" + tree.ToLowerInvariant() + "\n");
        var expected = Convert.ToHexStringLower(SHA256.HashData(bytes));
        return string.Equals(expected, identity.Fingerprint, StringComparison.OrdinalIgnoreCase);
    }

    // Inspection reads Git metadata without consulting replacement refs or fetching missing data.
    internal static Task<byte[]?> ReadGitObjectsAsync(string root, string[] args, CancellationToken budget = default) =>
        CommandAsync(root, "git", ["--no-lazy-fetch", "--no-replace-objects", "--no-optional-locks", .. args], budget);

    private static async Task<byte[]?> CommandAsync(string directory, string command, string[] arguments,
        CancellationToken budget = default)
    {
        try
        {
            using var process = new Process { StartInfo = new ProcessStartInfo(command) { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true } };
            foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
            if (!process.Start()) return null;
            using var output = new MemoryStream();
            var stdout = process.StandardOutput.BaseStream.CopyToAsync(output);
            var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
            using var fallback = budget.CanBeCanceled ? null : new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var deadline = fallback?.Token ?? budget;
            try
            {
                await process.WaitForExitAsync(deadline);
                await Task.WhenAll(stdout, stderr).WaitAsync(deadline);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return null;
            }
            return process.ExitCode == 0 ? output.ToArray() : null;
        }
        catch { return null; }
    }
}
