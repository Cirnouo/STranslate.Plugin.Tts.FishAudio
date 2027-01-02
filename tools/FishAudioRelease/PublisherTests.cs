using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using static FishAudioRelease.ReleaseChecksTests;

namespace FishAudioRelease;

internal static partial class PublisherTests
{
    internal const string Sha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", TagObject = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    internal static readonly ReleaseInput Input = new("owner/repo", Sha, "v1.5.1", 143, 45, 2, 101, 1);
    internal static readonly string Manifest = Encoding.UTF8.GetString(PreparationTests.Expected.Manifest);
    static readonly string ChangeLog = Encoding.UTF8.GetString(PreparationTests.Expected.Changelog);

    static byte[] Package(string manifest)
    {
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true))
        using (var writer = new StreamWriter(zip.CreateEntry("plugin.json").Open()))
            writer.Write(manifest);
        return bytes.ToArray();
    }

    static Task<string?> Execute(Fake fake, byte[] bytes, string? ticket = null, ReleaseInput? input = null) =>
        new ReviewedRelease(input ?? Input, fake, bytes).Execute(Manifest, ChangeLog, ticket, _ => { });

    internal static async Task ReplayCanonical(byte[] first, byte[] same, byte[] changed)
    {
        using var fake = new Fake();
        var ticket = await Execute(fake, first);
        fake.Approve();
        await Execute(fake, same, ticket);
        SelfTest.Equal<string?>(null, await Execute(fake, same));
        await Reject(() => Execute(fake, changed));
        SelfTest.Equal("draft,upload,tag,ref,publish", string.Join(',', fake.Writes));
    }

    internal static async Task Run()
    {
        var bytes = Package(Manifest);
        using (var fake = new Fake())
        {
            await Reject(() => Execute(fake, Package(Manifest.Replace("1.5.1", "1.5.2"))));
            var ticket = await Execute(fake, bytes);
            SelfTest.Equal(true, ticket?.Length == 64);
            await Reject(() => Execute(fake, bytes, ticket));
            fake.Approve("rejected");
            await Reject(() => Execute(fake, bytes, ticket));
            fake.Approve();
            var next = Input with { Round = 2 };
            var resumed = await Execute(fake, bytes, input: next);
            await Reject(() => Execute(fake, bytes, resumed, next));
            SelfTest.Equal("draft,upload", string.Join(',', fake.Writes));
            fake.Approve();
            await Execute(fake, bytes, resumed, next);
            SelfTest.Equal("draft,upload,tag,ref,publish", string.Join(',', fake.Writes));
            fake.Fault = "moved";
            await Reject(() => Execute(fake, bytes));
        }
        foreach (var bad in new[] { "checkout", "main", "modified", "wrong-pr", "wrong-tree", "draft", "upload", "download", "disabled" })
        {
            using var fake = new Fake { Fault = bad };
            await Reject(() => Execute(fake, bytes));
            SelfTest.Equal(false, fake.Writes.Contains("tag"));
        }
        foreach (var bad in new[] { "body", "replace", "deleted", "asset", "extra", "digest", "download", "type",
            "codeql", "main", "baseline", "expired", "attempt", "disabled", "environment", "reviewer" })
        {
            using var fake = new Fake();
            var ticket = await Execute(fake, bytes);
            fake.Approve();
            fake.Fault = bad;
            await Reject(() => Execute(fake, bytes, ticket));
            SelfTest.Equal("draft,upload", string.Join(',', fake.Writes));
            if (bad == "deleted")
                await Reject(() => Execute(fake, bytes, input: Input with { Round = 2 }));
        }
        foreach (var bad in new[] { "tag", "ref", "moved", "publish" })
        {
            using var fake = new Fake();
            var ticket = await Execute(fake, bytes);
            fake.Approve();
            fake.Fault = bad;
            await Reject(() => Execute(fake, bytes, ticket));
            SelfTest.Equal(false, fake.Writes.Contains("publish"));
            if (bad == "publish")
            {
                fake.Fault = "";
                var next = Input with { Round = 2 };
                var retry = await Execute(fake, bytes, input: next);
                await Reject(() => Execute(fake, bytes, ticket, next));
                fake.Approve();
                await Execute(fake, bytes, retry, next);
                SelfTest.Equal("draft,upload,tag,ref,publish", string.Join(',', fake.Writes));
            }
        }
        Console.WriteLine("Draft cancellation, stale review, reapproval, tamper rejection, annotation recovery and immutable rerun passed.");
    }

    internal static async Task Reject(Func<Task> action)
    {
        try { await action(); }
        catch (InvalidOperationException) { return; }
        throw new Exception("Expected release operation rejection.");
    }
}
