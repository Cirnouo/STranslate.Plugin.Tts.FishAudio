using STranslate.Plugin.Tts.FishAudio.Caching;
using System.IO;
using static TestAssertions;

internal static class CoverOwnershipSuite
{
    private const string Id = "11111111111111111111111111111111";
    private const string Other = "22222222222222222222222222222222";

    internal static async Task PendingOwnershipAsync()
    {
        foreach (bool clear in new[] { true, false })
        {
            var root = CreateTempDirectory();
            var blocked = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var first = new MemoryStream("GIF89aold"u8.ToArray());
            var replacement = "RIFF0000WEBPnew"u8.ToArray();
            var calls = 0;
            try
            {
                var cache = new CoverImageCacheService(root, (_, _) =>
                {
                    if (Interlocked.Increment(ref calls) != 1)
                        return Task.FromResult<Stream>(new MemoryStream(replacement));
                    started.TrySetResult();
                    return blocked.Task;
                });
                cache.Clear();
                var callbacks = new List<string>();
                var old = cache.ResolveCoverImageUrl(Id, "cover/first", 64, _ => callbacks.Add("stale"));
                await started.Task.WaitAsync(RegressionExecution.Timeout);
                var duplicate = cache.ResolveCoverImageUrl(Id, "cover/first", 128, _ => callbacks.Add("duplicate"));
                AssertEqual(true, ReferenceEquals(old.CacheTask, duplicate.CacheTask), "Sizes share one pending local cover");
                if (clear) cache.Clear();
                var current = cache.ResolveCoverImageUrl(Id, clear ? "cover/first" : "cover/second", 64, callbacks.Add);
                await current.CacheTask!.WaitAsync(RegressionExecution.Timeout);
                blocked.SetResult(first);
                await old.CacheTask!.WaitAsync(RegressionExecution.Timeout);
                AssertEqual(false, first.CanRead, "An obsolete reply is still disposed");
                AssertEqual(2, calls, "A new generation or source starts a fresh request");
                var local = new Uri(callbacks.Single());
                AssertEqual(true, local.IsFile, "Only a fully installed replacement is published");
                AssertSequenceEqual(replacement, File.ReadAllBytes(local.LocalPath), "A late result must not replace the new cover");
                AssertEqual((long)replacement.Length, cache.GetCacheSizeBytes(), "Only live files count toward cache usage");
            }
            finally
            {
                blocked.TrySetResult(first);
                Directory.Delete(root, recursive: true);
            }
        }
    }

    internal static async Task DiskChangesAsync()
    {
        var root = CreateTempDirectory();
        try
        {
            var cover = "GIF87adata"u8.ToArray();
            var opened = 0;
            Task<Stream> Download(string url, CancellationToken token)
            {
                opened++;
                return Task.FromResult<Stream>(new MemoryStream(cover));
            }
            var disabled = new CoverImageCacheService(null, Download);
            disabled.Clear();
            AssertEqual<Task?>(null, disabled.ResolveCoverImageUrl(Id, "cover/a", 64).CacheTask, "Disabled storage never queues work");
            var cache = new CoverImageCacheService(root, Download);
            var dir = Directory.CreateDirectory(Path.Combine(root, CoverImageCacheService.DirectoryName)).FullName;
            var path = Path.Combine(dir, Id + ".jpg");
            var other = Path.Combine(dir, Other + ".jpg");
            File.WriteAllBytes(path, [1]);
            File.WriteAllBytes(other, [2, 3]);
            File.WriteAllText(path + ".source", "interrupted");
            AssertEqual(new Uri(path).AbsoluteUri, cache.ResolveCoverImageUrl(Id, "cover/a", 64).DisplayUrl,
                "An external file with a truncated sidecar is still readable");
            AssertEqual(0, opened, "Discover a new file without a duplicate download");
            File.Delete(path);
            File.Delete(path + ".source");
            Directory.CreateDirectory(path + ".source");
            await cache.ResolveCoverImageUrl(Id, "cover/a", 64, _ => throw new IOException("detached card"))
                .CacheTask!.WaitAsync(RegressionExecution.Timeout);
            AssertSequenceEqual(cover, File.ReadAllBytes(path), "Losing a callback or sidecar does not discard a completed download");
            AssertEqual(0, Directory.GetFiles(dir, "*.tmp").Length, "Failed sidecar replacement releases temporary files");
            Directory.Delete(path + ".source");
            using (var pin = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                cache.Clear();
                AssertEqual((long)cover.Length, cache.GetCacheSizeBytes(), "Clear accounts for a locked cover");
                AssertEqual(false, File.Exists(other), "A locked cover does not block cleanup of its neighbors");
            }
            File.WriteAllBytes(other, [3, 4]);
            cache.ResolveCoverImageUrl(Id, "cover/a", 64);
            await cache.ResolveCoverImageUrl(Id, "cover/b", 64).CacheTask!.WaitAsync(RegressionExecution.Timeout);
            AssertEqual(cover.Length + 2L, cache.GetCacheSizeBytes(), "Replacing a cover keeps the other file in the index");
            AssertEqual(2, opened, "Only deletion and a new source require downloads");
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
