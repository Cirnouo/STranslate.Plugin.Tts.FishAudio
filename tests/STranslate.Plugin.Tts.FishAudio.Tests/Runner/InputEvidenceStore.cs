using FishAudioBuild;

internal static class InputEvidenceStore
{
    internal static async Task<string> PublishAsync(RepositoryLayout repo, string folder, byte[] bytes,
        CancellationToken token)
    {
        var digest = ProjectInputManifest.Digest(bytes);
        Directory.CreateDirectory(repo.OwnedPath(folder));
        var path = repo.OwnedPath($"{folder}/{digest}.json");
        if (!File.Exists(path))
        {
            var temporary = repo.OwnedPath($"{folder}/{Guid.NewGuid():N}.tmp");
            var owned = false;
            try
            {
                await using (var writer = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    owned = true;
                    await writer.WriteAsync(bytes, token);
                }
                File.Move(temporary, path);
            }
            catch
            {
                try { if (owned) File.Delete(temporary); } catch { }
                throw;
            }
        }
        return digest;
    }
}
