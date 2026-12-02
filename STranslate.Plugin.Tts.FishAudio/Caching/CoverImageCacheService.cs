using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.FishAudio;

namespace STranslate.Plugin.Tts.FishAudio.Caching;

internal sealed class CoverImageCacheService
{
    internal const string DirectoryName = "cover_images";
    internal const int MaxCachedImageBytes = 256 * 1024;

    private const int CacheDownloadWidth = 128;
    private static readonly TimeSpan CacheDownloadTimeout = TimeSpan.FromSeconds(10);

    private static readonly string[] SizeUnits = ["B", "KB", "MB", "GB", "TB", "PB"];

    private readonly string? _cacheDirectory;
    private readonly Func<string, CancellationToken, Task<Stream>> _openStreamAsync;
    private readonly object _gate = new();
    private readonly HashSet<string> _cachedVoiceIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CoverSource> _coverSources = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PendingDownload> _pendingDownloads = new(StringComparer.OrdinalIgnoreCase);

    private long _cachedSizeBytes;
    private long _generation;

    public CoverImageCacheService(string? pluginCacheDirectoryPath, Func<string, CancellationToken, Task<Stream>> openStreamAsync)
    {
        _openStreamAsync = openStreamAsync ?? throw new ArgumentNullException(nameof(openStreamAsync));

        if (string.IsNullOrWhiteSpace(pluginCacheDirectoryPath))
            return;

        _cacheDirectory = Path.Combine(pluginCacheDirectoryPath, DirectoryName);
        if (Directory.Exists(_cacheDirectory))
            RebuildIndexLocked();
    }

    public CoverImageCacheResult ResolveCoverImageUrl(string voiceId, string coverImage, int displayWidth, Action<string>? onCacheReady = null)
    {
        var remoteUrl = FishAudioApi.BuildCoverUrl(coverImage, displayWidth);
        if (!IsEnabled || string.IsNullOrWhiteSpace(voiceId) || !SettingsValidation.IsValidVoiceIdFormat(voiceId) || string.IsNullOrWhiteSpace(coverImage))
            return new CoverImageCacheResult(remoteUrl, null);

        lock (_gate)
        {
            var localPath = GetCacheFilePath(voiceId);
            _coverSources.TryGetValue(voiceId, out var current);
            var fingerprint = current?.Source == coverImage ? current.Fingerprint : Fingerprint(coverImage);
            var previousFingerprint = current?.Fingerprint ?? ReadSourceFingerprint(localPath);
            var sourceChanged = previousFingerprint is not null && previousFingerprint != fingerprint;
            if (sourceChanged)
            {
                _pendingDownloads.Remove(voiceId);
                _cachedVoiceIds.Remove(voiceId);
                TryDeleteFile(localPath);
                _cachedSizeBytes = RecalculateCacheSizeLocked();
            }
            var source = new CoverSource(coverImage, fingerprint, sourceChanged || current?.RequiresReplacement == true,
                sourceChanged ? Guid.NewGuid().ToString("N") : current?.FileVersion);
            _coverSources[voiceId] = source;
            if (!source.RequiresReplacement && TryGetExistingLocalUrl(voiceId, localPath, out var localUrl))
                return new CoverImageCacheResult(source.FileVersion is null ? localUrl : ToLocalFileUrl(localPath, source.FileVersion), null);

            var downloadTask = QueueDownloadAsync(voiceId, coverImage, onCacheReady);
            return new CoverImageCacheResult(remoteUrl, downloadTask);
        }
    }

    public long GetCacheSizeBytes()
    {
        lock (_gate)
        {
            RebuildIndexLocked();
            return _cachedSizeBytes;
        }
    }

    public string GetFormattedCacheSize() => FormatBytes(GetCacheSizeBytes());

    public void Clear()
    {
        if (!IsEnabled)
            return;

        lock (_gate)
        {
            _generation++;
            _cachedVoiceIds.Clear();
            _coverSources.Clear();
            _pendingDownloads.Clear();
            _cachedSizeBytes = 0;
            if (!Directory.Exists(_cacheDirectory))
                return;

            foreach (var file in Directory.GetFiles(_cacheDirectory, "*", SearchOption.TopDirectoryOnly))
                TryDeleteFile(file);
            RebuildIndexLocked();
        }
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
            return $"{bytes} B";

        double value = bytes;
        var unitIndex = 0;
        while (value >= 1024 && unitIndex < SizeUnits.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }

        return $"{value:0.#} {SizeUnits[unitIndex]}";
    }

    private bool IsEnabled => _cacheDirectory is not null;

    private string GetCacheFilePath(string voiceId) => Path.Combine(_cacheDirectory!, $"{voiceId}.jpg");

    private static string ToLocalFileUrl(string path, string? version = null)
    {
        var uri = new Uri(path);
        // A distinct binding value triggers decode even when the image uses the same path.
        return version is null ? uri.AbsoluteUri : new UriBuilder(uri) { Query = "v=" + version }.Uri.AbsoluteUri;
    }

    private static string Fingerprint(string source) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)));

    private static string? ReadSourceFingerprint(string imagePath)
    {
        try
        {
            using var file = File.OpenRead(imagePath + ".source");
            Span<byte> hex = stackalloc byte[65];
            return file.ReadAtLeast(hex, hex.Length, false) == 64
                ? Encoding.ASCII.GetString(hex[..64])
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void TryWriteSourceFingerprint(string imagePath, string fingerprint)
    {
        var path = imagePath + ".source";
        var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporaryPath, fingerprint);
            File.Move(temporaryPath, path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            TryDeleteFile(temporaryPath);
        }
    }

    private bool TryGetExistingLocalUrl(string voiceId, string localPath, out string localUrl)
    {
        lock (_gate)
        {
            if (_cachedVoiceIds.Contains(voiceId))
            {
                if (File.Exists(localPath))
                {
                    localUrl = ToLocalFileUrl(localPath);
                    return true;
                }

                RebuildIndexLocked();
                if (_cachedVoiceIds.Contains(voiceId) && File.Exists(localPath))
                {
                    localUrl = ToLocalFileUrl(localPath);
                    return true;
                }
            }
        }

        if (File.Exists(localPath))
        {
            lock (_gate)
            {
                if (_cachedVoiceIds.Add(voiceId))
                    _cachedSizeBytes += new FileInfo(localPath).Length;
            }

            localUrl = ToLocalFileUrl(localPath);
            return true;
        }

        localUrl = "";
        return false;
    }

    private Task QueueDownloadAsync(string voiceId, string coverImage, Action<string>? onCacheReady)
    {
        lock (_gate)
        {
            if (_pendingDownloads.TryGetValue(voiceId, out var pending))
            {
                if (onCacheReady is not null)
                    pending.Callbacks.Add(onCacheReady);
                return pending.Task!;
            }

            pending = new PendingDownload(_generation);
            if (onCacheReady is not null)
                pending.Callbacks.Add(onCacheReady);

            pending.Task = Task.Run(() => DownloadAndStoreAsync(voiceId, coverImage, pending));
            _pendingDownloads[voiceId] = pending;
            return pending.Task;
        }
    }

    private async Task DownloadAndStoreAsync(string voiceId, string coverImage, PendingDownload pending)
    {
        if (!IsEnabled || _cacheDirectory is null)
            return;

        var downloadUrl = FishAudioApi.BuildCoverUrl(coverImage, CacheDownloadWidth);
        var localPath = GetCacheFilePath(voiceId);
        var tempPath = $"{localPath}.{Guid.NewGuid():N}.tmp";

        try
        {
            using var cts = new CancellationTokenSource(CacheDownloadTimeout);
            await using var stream = await _openStreamAsync(downloadUrl, cts.Token).ConfigureAwait(false);
            var bytes = await ReadBoundedAsync(stream, MaxCachedImageBytes + 1, cts.Token).ConfigureAwait(false);
            if (!IsCacheableImage(bytes))
                return;

            lock (_gate)
            {
                if (!OwnsPendingDownload(voiceId, pending))
                    return;
            }

            Directory.CreateDirectory(_cacheDirectory);
            await File.WriteAllBytesAsync(tempPath, bytes, CancellationToken.None).ConfigureAwait(false);

            Action<string>[] callbacks;
            string fileUrl;
            lock (_gate)
            {
                if (!OwnsPendingDownload(voiceId, pending))
                {
                    TryDeleteFile(tempPath);
                    return;
                }

                File.Move(tempPath, localPath, true);
                if (_cachedVoiceIds.Add(voiceId))
                    _cachedSizeBytes += bytes.Length;
                else
                    _cachedSizeBytes = RecalculateCacheSizeLocked();
                var source = _coverSources[voiceId];
                TryWriteSourceFingerprint(localPath, source.Fingerprint);
                _coverSources[voiceId] = source with { RequiresReplacement = false };
                fileUrl = ToLocalFileUrl(localPath, source.FileVersion);
                callbacks = [.. pending.Callbacks];
            }

            InvokeCallbacks(callbacks, fileUrl);
        }
        catch
        {
            TryDeleteFile(tempPath);
        }
        finally
        {
            lock (_gate)
            {
                if (OwnsPendingDownload(voiceId, pending))
                {
                    _pendingDownloads.Remove(voiceId);
                    if (!_cachedVoiceIds.Contains(voiceId) && !File.Exists(localPath))
                        _coverSources.Remove(voiceId);
                }
            }
        }
    }

    private bool OwnsPendingDownload(string voiceId, PendingDownload pending) =>
        pending.Generation == _generation
        && _pendingDownloads.TryGetValue(voiceId, out var current)
        && ReferenceEquals(current, pending);

    private static async Task<byte[]> ReadBoundedAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var buffer = new MemoryStream(Math.Min(maxBytes, 16 * 1024));
        var chunk = new byte[Math.Min(16 * 1024, maxBytes)];

        while (buffer.Length < maxBytes)
        {
            var remaining = maxBytes - (int)buffer.Length;
            var read = await stream.ReadAsync(chunk.AsMemory(0, Math.Min(chunk.Length, remaining)), ct).ConfigureAwait(false);
            if (read == 0)
                break;

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static bool IsCacheableImage(byte[] bytes) =>
        bytes.Length is > 0 and <= MaxCachedImageBytes && HasImageSignature(bytes);

    private static bool HasImageSignature(byte[] bytes)
    {
        if (bytes.Length >= 3
            && bytes[0] == 0xFF
            && bytes[1] == 0xD8
            && bytes[2] == 0xFF)
        {
            return true;
        }

        if (bytes.Length >= 8
            && bytes[0] == 0x89
            && bytes[1] == 0x50
            && bytes[2] == 0x4E
            && bytes[3] == 0x47
            && bytes[4] == 0x0D
            && bytes[5] == 0x0A
            && bytes[6] == 0x1A
            && bytes[7] == 0x0A)
        {
            return true;
        }

        if (bytes.Length >= 6
            && bytes[0] == 0x47
            && bytes[1] == 0x49
            && bytes[2] == 0x46
            && bytes[3] == 0x38
            && (bytes[4] == 0x37 || bytes[4] == 0x39)
            && bytes[5] == 0x61)
        {
            return true;
        }

        return bytes.Length >= 12
            && bytes[0] == 0x52
            && bytes[1] == 0x49
            && bytes[2] == 0x46
            && bytes[3] == 0x46
            && bytes[8] == 0x57
            && bytes[9] == 0x45
            && bytes[10] == 0x42
            && bytes[11] == 0x50;
    }

    private static void InvokeCallbacks(IEnumerable<Action<string>> callbacks, string localUrl)
    {
        foreach (var callback in callbacks)
        {
            try
            {
                callback(localUrl);
            }
            catch
            {
                // Cache callbacks update transient UI only; never fail the cache write.
            }
        }
    }

    private void RebuildIndexLocked()
    {
        if (_cacheDirectory is null || !Directory.Exists(_cacheDirectory))
        {
            _cachedVoiceIds.Clear();
            _cachedSizeBytes = 0;
            return;
        }

        _cachedVoiceIds.Clear();
        _cachedSizeBytes = 0;

        foreach (var file in EnumerateCoverImageFiles())
        {
            var voiceId = Path.GetFileNameWithoutExtension(file);
            if (string.IsNullOrWhiteSpace(voiceId))
                continue;

            if (_cachedVoiceIds.Add(voiceId) && TryGetFileLength(file, out var length))
                _cachedSizeBytes += length;
        }
    }

    private long RecalculateCacheSizeLocked()
    {
        if (_cacheDirectory is null || !Directory.Exists(_cacheDirectory))
            return 0;

        long total = 0;
        foreach (var file in EnumerateCoverImageFiles())
        {
            if (TryGetFileLength(file, out var length))
                total += length;
        }

        return total;
    }

    private IEnumerable<string> EnumerateCoverImageFiles()
    {
        if (_cacheDirectory is null || !Directory.Exists(_cacheDirectory))
            return [];

        try
        {
            return Directory.GetFiles(_cacheDirectory, "*.jpg", SearchOption.TopDirectoryOnly);
        }
        catch
        {
            return [];
        }
    }

    private static bool TryGetFileLength(string path, out long length)
    {
        try
        {
            length = new FileInfo(path).Length;
            return true;
        }
        catch
        {
            length = 0;
            return false;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup only.
        }
    }

    private sealed record CoverSource(string Source, string Fingerprint, bool RequiresReplacement, string? FileVersion);

    private sealed class PendingDownload
    {
        public PendingDownload(long generation) => Generation = generation;

        public long Generation { get; }
        public Task? Task { get; set; }
        public List<Action<string>> Callbacks { get; } = new();
    }
}

internal sealed record CoverImageCacheResult(string DisplayUrl, Task? CacheTask);
