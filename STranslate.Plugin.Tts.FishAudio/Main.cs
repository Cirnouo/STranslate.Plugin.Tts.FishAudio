using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.Caching;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Lifecycle;
using STranslate.Plugin.Tts.FishAudio.Presentation;
using STranslate.Plugin.Tts.FishAudio.Runtime;
using STranslate.Plugin.Tts.FishAudio.Streaming;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using System.Windows.Controls;

namespace STranslate.Plugin.Tts.FishAudio;

public class Main : ITtsPlugin
{
    private readonly PluginInitializationCoordinator _initializationCoordinator;
    private readonly Func<IStreamingTtsSession>? _streamingSessionFactory;
    private readonly Func<string, string?>? _detectLanguage;
    private readonly VoiceMetadataCache _voiceMetadataCache = new();
    private readonly object _playbackGate = new();
    private ActivePlayback? _activePlayback;
    private bool _disposed;

    public Main()
        : this(null)
    {
    }

    internal Main(
        Func<IPluginContext, Settings, SettingsWriteLease, StartupCreditRefreshCycle, SettingsViewModel>? viewModelFactory,
        Action? startupSettingsRevisionPublished = null,
        Action<long>? initializationGenerationDeclared = null,
        Action<long>? initializationPublished = null,
        Func<IStreamingTtsSession>? streamingSessionFactory = null,
        Func<string, string?>? detectLanguage = null)
    {
        _streamingSessionFactory = streamingSessionFactory;
        _detectLanguage = detectLanguage;
        _initializationCoordinator = new PluginInitializationCoordinator(
            viewModelFactory ?? ((context, settings, lease, creditCycle) => new SettingsViewModel(
                context, settings, null, null, startupCreditRefreshCycle: creditCycle,
                settingsWriteLease: lease, voiceMetadataCache: _voiceMetadataCache, enableGuide: true)),
            startupSettingsRevisionPublished,
            initializationGenerationDeclared,
            initializationPublished,
            _voiceMetadataCache);
    }

    internal long InitializationGeneration => _initializationCoordinator.InitializationGeneration;

    internal Task PendingStartupTask => _initializationCoordinator.PendingStartupTask;

    public Control GetSettingUI() => _initializationCoordinator.GetSettingUI();

    internal SettingsViewModel GetOrCreateSettingsViewModel() =>
        _initializationCoordinator.GetOrCreateSettingsViewModel();

    public void Init(IPluginContext context) => _initializationCoordinator.Init(context);

    internal void Init(IPluginContext context, DateTimeOffset nowUtc) =>
        _initializationCoordinator.Init(context);

    public void Dispose()
    {
        ActivePlayback? active;
        lock (_playbackGate)
        {
            if (_disposed) return;
            _disposed = true;
            active = _activePlayback;
        }
        if (active is not null) _ = CancelPlaybackAsync(active);
        _initializationCoordinator.Dispose();
    }

    public async Task PlayAudioAsync(string text, CancellationToken cancellationToken = default)
    {
        var operation = _initializationCoordinator.CaptureOperationSnapshot();

        if (string.IsNullOrWhiteSpace(text))
        {
            operation.Context.Snackbar.ShowWarning(
                operation.Context.GetTranslation("STranslate_Plugin_Tts_FishAudio_Text_Empty"));
            return;
        }

        var textBytes = SynthesisRequest.TextBytes(text);
        if (textBytes > SynthesisRequest.MaximumTextBytes)
        {
            operation.Context.Snackbar.ShowWarning(
                string.Format(operation.Context.GetTranslation("STranslate_Plugin_Tts_FishAudio_Text_TooLong"),
                    textBytes, SynthesisRequest.MaximumTextBytes));
            return;
        }

        if (!FishAudioModelPolicy.IsSupported(operation.Settings.SelectedModel))
        {
            operation.Context.Snackbar.ShowWarning(operation.Context.GetTranslation(
                "STranslate_Plugin_Tts_FishAudio_Model_Unavailable"));
            return;
        }

        var credential = operation.Settings.CredentialIdentity;
        if (!FishAudioRequestPolicy.TryPreflightApiKey(
                operation.Context,
                operation.Settings.ApiKey,
                "TTS",
                showError: true,
                out _) || !FishAudioRequestPolicy.AllowsSynthesis(operation.Context, credential))
        {
            return;
        }

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, operation.LifetimeToken);
        var log = new StreamingLog(HostLog.Get(operation.Context));
        var active = new ActivePlayback(cancellation);
        ActivePlayback? previous;
        lock (_playbackGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            previous = _activePlayback;
            _activePlayback = active;
        }
        var keyOperationStarted = false;
        var partialPlayback = false;
        try
        {
            if (previous is not null)
            {
                await CancelPlaybackAsync(previous).ConfigureAwait(false);
                // Each completion includes its predecessor's cleanup, so a third
                // call cannot overtake a cancelled call still retiring old output.
                await previous.Completion.Task.ConfigureAwait(false);
            }
            cancellation.Token.ThrowIfCancellationRequested();
            keyOperationStarted = true;
            operation.ViewModel?.BeginApiKeyOperation();
            var voiceId = operation.Settings.VoiceId;
            if (operation.Settings.UsesLanguagePresets)
            {
                // A very early request can arrive while the shared warm-up is still running.
                // Cancellation stops this wait without aborting the model for other services.
                if (_detectLanguage is null)
                    await TextLanguage.WarmUpAsync().WaitAsync(cancellation.Token).ConfigureAwait(false);
                voiceId = TextLanguage.SelectVoice(operation.Settings, text, _detectLanguage);
            }
            cancellation.Token.ThrowIfCancellationRequested();
            // A self check may have completed while a predecessor retired or detection ran.
            if (!FishAudioRequestPolicy.AllowsSynthesis(operation.Context, credential)) return;
            var request = new SynthesisRequest(operation.Settings, voiceId);
            using var session = _streamingSessionFactory is { } factory
                ? factory()
                : new HttpStreamingTtsSession(log: log);
            try { await session.PlayAsync(request, text, cancellation.Token).ConfigureAwait(false); }
            finally { partialPlayback = session.PartialPlayback || session is HttpStreamingTtsSession { PlaybackStarted: true }; }

            cancellation.Token.ThrowIfCancellationRequested();
            _ = _initializationCoordinator.RecheckAfterSynthesisAsync(operation, successful: true);
        }
        catch (Exception ex) when (cancellation.IsCancellationRequested)
        {
            log.Cancelled(cancellationToken.IsCancellationRequested ? PlaybackCancellation.Caller
                : Volatile.Read(ref _disposed) ? PlaybackCancellation.Disposed
                : operation.LifetimeToken.IsCancellationRequested ? PlaybackCancellation.Retired
                : PlaybackCancellation.Superseded);
            // STranslate handles TaskCanceledException as a quiet stop. Keep
            // caller, supersession and retired-initialization cancellations alike.
            throw new TaskCanceledException("Fish Audio playback was canceled.", ex,
                cancellationToken.IsCancellationRequested ? cancellationToken : cancellation.Token);
        }
        catch (Exception ex)
        {
            // Transport exceptions can contain proxy addresses or credentials.
            // Publish a fixed localized message and only a safe exception type.
            log.Failed(ex);
            if (!partialPlayback && FishAudioRequestPolicy.Status(ex) == System.Net.HttpStatusCode.Forbidden)
                _ = _initializationCoordinator.RecheckAfterSynthesisAsync(operation, successful: false);
            operation.Context.Snackbar.ShowError(
                FishAudioRequestPolicy.SynthesisFailure(operation.Context, ex, partialPlayback));
        }
        finally
        {
            try
            {
                if (keyOperationStarted) operation.ViewModel?.EndApiKeyOperation();
            }
            finally
            {
                lock (_playbackGate)
                {
                    if (ReferenceEquals(_activePlayback, active)) _activePlayback = null;
                }
                active.Completion.TrySetResult();
            }
        }
    }

    private static async Task CancelPlaybackAsync(ActivePlayback active)
    {
        try { await active.Cancellation.CancelAsync().ConfigureAwait(false); }
        catch (ObjectDisposedException) { /* The previous operation already ended. */ }
        catch { /* A throwing cancellation callback cannot prevent retirement. */ }
    }

    private sealed class ActivePlayback(CancellationTokenSource cancellation)
    {
        internal CancellationTokenSource Cancellation { get; } = cancellation;
        internal TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
