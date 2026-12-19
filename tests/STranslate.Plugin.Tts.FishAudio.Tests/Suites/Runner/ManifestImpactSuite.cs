using System.Text;
using static TestAssertions;

internal static class ManifestImpactSuite
{
    internal static void Verify()
    {
        const string id = "repository.contract/manifest-version";
        const string source = """
            {"PluginID":"id","Name":"label","Description":"text","Author":"author","Version":"1.4.0",
             "Website":"site","ExecuteFileName":"assembly","IconPath":"icon"}
            """;
        var target = source.Replace("1.4.0", "1.4.1");
        var original = Encoding.UTF8.GetBytes(source);
        var updated = Encoding.UTF8.GetBytes(target);
        var registry = RegressionCatalog.Create();
        var manifest = new RegressionChange(ManifestImpact.FileName, 'M', "100644", "100644");
        RegressionImpactSelection Select(bool proof, params RegressionChange[] files) =>
            RegressionImpact.SelectChanges(registry, new(new string('a', 40), files.Select(file =>
                proof && file.Path == ManifestImpact.FileName ? file with { Content = RegressionContent.ManifestVersion } : file).ToArray()));

        var proof = ManifestImpact.VersionOnly(original, updated);
        AssertEqual(true, proof && Select(proof, manifest).Ids.SetEquals([id]), "A version edit retains its real contract");
        var release = Select(proof, manifest, manifest with { Path = "CHANGELOG.md" });
        AssertEqual(true, release.Ids.SetEquals([id, "repository.contract/release110-metadata-is-complete",
            "repository.contract/release111-metadata-is-complete", "repository.contract/release112-metadata-is-complete"]),
            "Release preparation includes every independent changelog reader");
        AssertEqual(true, Select(false, manifest).ConservativeFallback &&
            Select(true, manifest with { Status = 'A' }).ConservativeFallback &&
            Select(true, manifest, manifest with { Path = "unknown" }).ConservativeFallback &&
            RegressionImpact.SelectChanges(registry.Where(item => item.Id != id).ToArray(),
                new(new string('a', 40), [manifest with { Content = RegressionContent.ManifestVersion }])).ConservativeFallback,
            "Missing proof, structural edits, unknown inputs or a missing contract prevent narrowing");
        foreach (var other in new[]
        {
            target.Replace("id\"", "other\""), target.Replace("assembly", "other"), target.Replace("Version", "version"),
            target.Replace("\"1.4.1\"", "42"), target.Replace("\"Name\":\"label\",", ""),
            target.Replace("{", "{\"Unknown\":\"x\","), target.Replace("{", "{\"\\u0056ersion\":\"2.0.0\","),
            target.Replace("icon\"", "other\""), target.Replace("author", "other"), "{", "[]"
        })
        {
            var bytes = Encoding.UTF8.GetBytes(other);
            AssertEqual(false, ManifestImpact.VersionOnly(original, bytes) || ManifestImpact.VersionOnly(bytes, original),
                "Only an unambiguous edit to the version string can narrow selection on either side");
        }
        AssertEqual(false, ManifestImpact.VersionOnly(null, updated) || ManifestImpact.VersionOnly(original, null) ||
            ManifestImpact.VersionOnly(original, Encoding.UTF8.GetBytes(" " + source)) ||
            ManifestImpact.VersionOnly([255], updated), "Unreadable or formatting-only changes have no positive evidence");
        foreach (var invalid in new[] { "1.04.1", "1.2.3.4", "1.2.3-beta", "1.2.3+build", " 1.2.3", "2147483648.0.0" })
        {
            AssertEqual(true, ManifestImpact.VersionOnly(original, Encoding.UTF8.GetBytes(target.Replace("1.4.1", invalid))),
                "An invalid string still selects the version check");
            try { FishAudioRelease.Protocol.Version("v" + invalid); }
            catch (InvalidOperationException) { continue; }
            throw new InvalidOperationException("The publisher accepted a noncanonical version");
        }
    }
}
