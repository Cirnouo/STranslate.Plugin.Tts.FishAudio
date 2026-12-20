// A frozen replay compares two committed trees under the running rules. Never
// substitute these endpoints for the captured checkout used by a push or rerun.
internal static class CommittedImpact
{
    internal static async Task<RegressionChanges> ReadAsync(string root, RegressionTree baseline, RegressionTree target)
    {
        var raw = await RegressionSource.ReadGitObjectsAsync(root, ["diff", "--raw", "--no-abbrev", "--no-renames",
            "--no-ext-diff", "--no-textconv", "--ignore-submodules=none", "-z", baseline.Commit, target.Commit, "--"])
            ?? throw new InvalidDataException();
        var files = RegressionChange.Parse(raw, []) ?? throw new InvalidDataException();
        var expected = baseline.Compare(target).ToDictionary(change => change.Path, StringComparer.Ordinal);
        if (files.Length != expected.Count) throw new InvalidDataException();

        // Keep Git's order for first-fallback diagnostics and its object proof for additions.
        for (var index = 0; index < files.Length; index++)
        {
            var file = files[index];
            if (!expected.Remove(file.Path, out var row) ||
                file.OldMode != (row.Before?.Mode ?? "000000") || file.NewMode != (row.After?.Mode ?? "000000"))
                throw new InvalidDataException();
            if (!file.IsRegularEdit) continue;
            if (file.Path != ManifestImpact.FileName && !LanguageImpact.IsDictionary(file.Path)) continue;
            var left = await ContentAsync(baseline, file.Path);
            var right = await ContentAsync(target, file.Path);
            if (left is null || right is null) continue;
            if (file.Path == ManifestImpact.FileName)
            {
                if (ManifestImpact.VersionOnly(left, right))
                    files[index] = file with { Content = RegressionContent.ManifestVersion };
            }
            else if (LanguageImpact.OnlyNoticeChanged(left, right))
                files[index] = file with { Content = RegressionContent.ModelNotice };
        }
        return new(baseline.Commit, files);

        async Task<byte[]?> ContentAsync(RegressionTree endpoint, string path)
        {
            var length = endpoint.BlobSize(path);
            if (length is <= 0 or > RegressionChange.MaxContentBytes) return null;
            var id = endpoint.BlobId(path) ?? throw new InvalidDataException();
            var bytes = await RegressionSource.ReadGitObjectsAsync(root, ["cat-file", "blob", id]);
            return bytes?.Length == length ? bytes : throw new InvalidDataException();
        }
    }
}
