using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace STranslate.Plugin.Tts.FishAudio.Configuration;

internal sealed partial class FavoriteVoiceStore : IDisposable
{
    internal const string FileName = "favorite-voices.json";
    internal const int MaximumCount = 300;
    internal const int MaximumFileBytes = 32 * 1024;
    private static readonly object RegistryGate = new();
    private static readonly Dictionary<string, PathGate> PathGates = new(StringComparer.OrdinalIgnoreCase);
    // Startup refresh and the editor can observe the same service concurrently.
    // Membership tokens belong to this runtime settings generation, never its directory.
    private static readonly ConditionalWeakTable<Settings, ProfileState> Profiles = new();
    private readonly object _instanceGate;
    private readonly Dictionary<string, object> _memberships;
    private readonly Settings _settings;
    private readonly Func<string[], bool>? _saveIds;
    private readonly string? _filePath;
    private readonly PathGate _pathGate;
    private readonly Action<string, string> _commitFile;
    private bool _disposed;

    internal FavoriteVoiceStore(string? pluginSettingsDirectoryPath, Settings settings,
        Func<string[], bool>? saveIds = null, Action<string, string>? commitFile = null)
    {
        _settings = settings;
        _saveIds = saveIds;
        var profile = Profiles.GetOrCreateValue(settings);
        _instanceGate = profile.Gate;
        _memberships = profile.Memberships;
        _commitFile = commitFile ?? CommitFile;
        _pathGate = new PathGate();
        try
        {
            if (string.IsNullOrWhiteSpace(pluginSettingsDirectoryPath) || !Path.IsPathFullyQualified(pluginSettingsDirectoryPath))
                return;
            _filePath = Path.Combine(Path.GetFullPath(pluginSettingsDirectoryPath), FileName);
            lock (RegistryGate)
            {
                if (PathGates.TryGetValue(_filePath, out var shared))
                    _pathGate = shared;
                else
                    PathGates.Add(_filePath, _pathGate);
                _pathGate.Owners++;
            }
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            _filePath = null;
        }
    }

    internal IReadOnlyList<string> Read()
    {
        lock (_instanceGate)
        {
            EnsureAvailable();
            return ReadCore();
        }
    }

    // Lock order: caller's persistence authorization gate -> instance -> path gate.
    // Host storage commits before the optional shared metadata transaction.
    // No notifications or UI callbacks occur inside these persistence gates.
    internal IReadOnlyList<string> SetFavorite(string voiceId, bool favorite) =>
        SetFavorite(voiceId, favorite, null).Ids;

    internal FavoriteVoiceState SetFavorite(string voiceId, bool favorite, FavoriteVoiceSnapshot? snapshot, long observationSequence = 0)
    {
        if (!SettingsValidation.IsValidVoiceIdFormat(voiceId))
            throw new ArgumentException("A canonical Voice ID is required.", nameof(voiceId));
        lock (_instanceGate)
        {
            EnsureAvailable();
            if (_settings.IsReadOnly || _saveIds is null)
                throw new InvalidOperationException("The profile is read-only.");

            var current = ReadCore().ToList();
            if (current.Contains(voiceId, StringComparer.Ordinal) == favorite)
                return ReadState();
            if (favorite)
            {
                if (current.Count >= MaximumCount)
                    throw new FavoriteVoiceLimitException();
                current.Add(voiceId);
            }
            else
            {
                current.Remove(voiceId);
            }

            if (!_saveIds([.. current]))
                throw new IOException("The host did not persist the profile's favorite voices.");
            lock (_pathGate.Gate)
                return AfterSave(current, voiceId, favorite, snapshot, observationSequence);
        }
    }

    private IReadOnlyList<string> ReadCore()
    {
        lock (_settings)
        {
            if (_settings.FavoriteVoiceImportPending)
                throw new InvalidDataException("The legacy favorite voices are unavailable.");
            return _settings.FavoriteVoiceIds;
        }
    }

    private static JsonDocument? ReadDocument(string path, int maximumBytes)
    {
        FileStream stream;
        try
        {
            stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }

        using (stream)
        using (var buffer = new MemoryStream())
        {
            var bytes = new byte[4096];
            while (buffer.Length <= maximumBytes)
            {
                var read = stream.Read(bytes, 0, (int)Math.Min(bytes.Length, maximumBytes + 1 - buffer.Length));
                if (read == 0)
                    break;
                buffer.Write(bytes, 0, read);
            }
            if (buffer.Length > maximumBytes)
                throw new InvalidDataException("The favorite voices file exceeds its size limit.");
            return JsonDocument.Parse(buffer.ToArray());
        }
    }

    private void WriteFile(string path, byte[] bytes)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            _commitFile(temporaryPath, path);
        }
        finally
        {
            try { File.Delete(temporaryPath); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static void CommitFile(string temporaryPath, string destination)
    {
        if (File.Exists(destination))
            File.Replace(temporaryPath, destination, null);
        else
            File.Move(temporaryPath, destination);
    }

    private void EnsureAvailable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    public void Dispose()
    {
        lock (_instanceGate)
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_filePath is not null)
            {
                lock (RegistryGate)
                {
                    if (--_pathGate.Owners == 0)
                        PathGates.Remove(_filePath);
                }
            }
        }
    }

    private sealed class ProfileState
    {
        internal object Gate { get; } = new();
        internal Dictionary<string, object> Memberships { get; } = new(StringComparer.Ordinal);
    }

    private sealed class PathGate
    {
        internal object Gate { get; } = new();
        internal Dictionary<string, long> Observations { get; } = new(StringComparer.Ordinal);
        internal long ObservationFloor { get; set; }
        internal int Owners { get; set; }
    }
}

internal sealed class FavoriteVoiceLimitException : InvalidOperationException { }
