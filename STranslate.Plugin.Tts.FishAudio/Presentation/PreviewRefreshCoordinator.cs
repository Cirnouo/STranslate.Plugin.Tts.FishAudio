using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.Caching;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Model;
using STranslate.Plugin.Tts.FishAudio.Runtime;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using System.IO;
using System.Net;
using System.Net.Http;

namespace STranslate.Plugin.Tts.FishAudio.Presentation;

internal sealed class PreviewRefreshCoordinator : IDisposable
{
    internal const string PreviewUnavailableKey = "STranslate_Plugin_Tts_FishAudio_Preview_Unavailable";
    internal const string PreviewRefreshFailedKey = "STranslate_Plugin_Tts_FishAudio_Preview_RefreshFailed";
    private const string PreviewPlaybackFailedKey = "STranslate_Plugin_Tts_FishAudio_Preview_PlaybackFailed";
    private readonly Func<VoiceRequest> _captureRequest;
    private readonly IPluginContext _context;
    private readonly Func<string?> _getCachedVoiceId;
    private readonly Func<string?> _getCachedVoiceSampleUrl;
    private readonly Func<bool> _getCachedVoicePreviewNeedsVoiceLookup;
    private readonly Func<string> _getVoiceId;
    private readonly Func<string> _getSettingsVoiceId;
    private readonly Func<string> _getProfileLanguage;
    private readonly Func<List<VoiceSearchItem>> _getSearchResults;
    private readonly Func<string?> _getPreviewingVoiceId;
    private readonly Action _stopPreview;
    private readonly Action<string, MemoryStream> _togglePreview;
    private readonly Func<Func<Settings, bool>, bool> _updateSettingsAndSave;
    private readonly Action<CachedVoiceInfo?> _applyCachedVoice;
    private readonly Func<string, string, int, Action<string>?, string> _resolveCoverImageUrl;
    private readonly Func<bool> _isFacadeDisposed;
    private readonly Action<string?> _applyPreparingState;
    private readonly Action<Action> _runOnUiThread;
    private readonly PreviewAudioDownloader _downloader;
    private readonly TimeProvider _timeProvider;
    private readonly Action<VoiceSearchItem> _cardRefreshed;
    private readonly VoiceMetadataCache _metadataCache;
    private readonly object _displayPreviewOperationGate = new();
    private long _displayPreviewOperationId;
    private bool _isDisposed;
    private CancellationTokenSource? _displayPreviewCancellationTokenSource;
    private PreviewRefreshTarget? _displayPreviewOperationTarget;
    private bool _acceptedOriginRemoved;

    internal PreviewRefreshCoordinator(IPluginContext context, Func<string?> getCachedVoiceId,
        Func<string?> getCachedVoiceSampleUrl, Func<string> getVoiceId, Func<string> getSettingsVoiceId,
        Func<List<VoiceSearchItem>> getSearchResults, Func<string?> getPreviewingVoiceId,
        Action stopPreview, Action<string, MemoryStream> togglePreview,
        Func<Func<Settings, bool>, bool> updateSettingsAndSave, Action<CachedVoiceInfo?> applyCachedVoice,
        Func<string, string, int, Action<string>?, string> resolveCoverImageUrl,
        Func<bool> isFacadeDisposed, TimeProvider? timeProvider = null,
        Action<string?>? applyPreparingState = null, Action<Action>? runOnUiThread = null,
        Action<VoiceSearchItem>? cardRefreshed = null, VoiceMetadataCache? metadataCache = null, Func<VoiceRequest>? captureRequest = null,
        Func<bool>? getCachedVoicePreviewNeedsVoiceLookup = null,
        Func<string>? getProfileLanguage = null)
    {
        _context = context;
        _captureRequest = captureRequest ?? (() => new VoiceRequest(new Settings(), _ => { }));
        _getCachedVoiceId = getCachedVoiceId;
        _getCachedVoiceSampleUrl = getCachedVoiceSampleUrl;
        _getCachedVoicePreviewNeedsVoiceLookup = getCachedVoicePreviewNeedsVoiceLookup ?? (() => false);
        _getVoiceId = getVoiceId;
        _getSettingsVoiceId = getSettingsVoiceId;
        _getProfileLanguage = getProfileLanguage ?? (() => "");
        _getSearchResults = getSearchResults;
        _getPreviewingVoiceId = getPreviewingVoiceId;
        _stopPreview = stopPreview;
        _togglePreview = togglePreview;
        _updateSettingsAndSave = updateSettingsAndSave;
        _applyCachedVoice = applyCachedVoice;
        _resolveCoverImageUrl = resolveCoverImageUrl;
        _isFacadeDisposed = isFacadeDisposed;
        _applyPreparingState = applyPreparingState ?? (_ => { });
        _runOnUiThread = runOnUiThread ?? (action => action());
        _downloader = new PreviewAudioDownloader(context.HttpService);
        _timeProvider = timeProvider ?? TimeProvider.System;
        _cardRefreshed = cardRefreshed ?? (_ => { });
        _metadataCache = metadataCache ?? new VoiceMetadataCache();
    }

    internal Task ToggleDisplayPreviewAsync()
    {
        var id = _getCachedVoiceId();
        var url = _getCachedVoiceSampleUrl();
        var needsVoiceLookup = _getCachedVoicePreviewNeedsVoiceLookup();
        return string.IsNullOrEmpty(id) || (string.IsNullOrEmpty(url) && !needsVoiceLookup && !HasActivePreview(id))
            ? Task.CompletedTask : ToggleAsync(new(id, null, _getProfileLanguage()), url, needsVoiceLookup);
    }

    internal Task ToggleSearchItemPreviewAsync(VoiceSearchItem? item) =>
        item is null || !_getSearchResults().Contains(item)
            || (!item.HasPreviewSample && !HasActivePreview(item.Id))
            ? Task.CompletedTask : ToggleAsync(new(item.Id, item), item.SampleAudioUrl, item.PreviewNeedsVoiceLookup);

    private bool HasActivePreview(string id)
    {
        if (_getPreviewingVoiceId() == id) return true;
        lock (_displayPreviewOperationGate)
            return _displayPreviewCancellationTokenSource is not null && _displayPreviewOperationTarget?.VoiceId == id;
    }

    private async Task ToggleAsync(PreviewRefreshTarget target, string? audioUrl, bool previewNeedsVoiceLookup)
    {
        if (_getPreviewingVoiceId() == target.VoiceId)
        {
            CancelDisplayPreviewOperation();
            _stopPreview();
            return;
        }
        if (!TryBeginDisplayPreviewOperation(target, out var operationId, out var cts, out var token))
        {
            PublishPreparingState();
            _stopPreview();
            return;
        }
        _stopPreview();
        PublishPreparingState();
        var log = new OperationLog(_context, AudioOperation.Preview);
        log.Started();
        MemoryStream? audio = null;
        try
        {
            if (!CanStartPreview(TargetName(target)) || !IsCurrentDisplayPreviewOperation(operationId, target)) return;
            var needsVoiceLookup = previewNeedsVoiceLookup && string.IsNullOrEmpty(audioUrl);
            if (!needsVoiceLookup && !PreviewAudioUrlPolicy.TryCreateAllowedUri(audioUrl, out _))
            {
                HostLog.Write(_context, log => log.LogWarning("Rejected preview audio URL: host or scheme is not allowed"));
                return;
            }
            var refreshed = needsVoiceLookup || PreviewAudioUrlPolicy.RequiresRefresh(audioUrl, FishAudioClock.LocalUtcNow());
            if (refreshed)
            {
                audioUrl = await RefreshAsync(operationId, target, token, log, requireExactVoiceId: needsVoiceLookup);
                if (audioUrl is null) return;
            }
            while (true)
            {
                if (!CanStartPreview(TargetName(target)) || !IsCurrentDisplayPreviewOperation(operationId, target)) return;
                if (!PreviewAudioUrlPolicy.TryCreateAllowedUri(audioUrl, out var uri))
                {
                    ShowError(PreviewUnavailableKey);
                    return;
                }
                try { audio = await _downloader.DownloadAsync(uri!, token); break; }
                catch (HttpRequestException exception) when (!refreshed && exception.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
                {
                    if (!IsCurrentDisplayPreviewOperation(operationId, target)) return;
                    refreshed = true;
                    audioUrl = await RefreshAsync(operationId, target, token, log);
                    if (audioUrl is null) return;
                }
            }
            if (!IsCurrentDisplayPreviewOperation(operationId, target) || !CanStartPreview(TargetName(target))) return;
            _togglePreview(target.VoiceId, audio);
            log.Completed();
            audio = null; // The controller owns the buffer even if local playback fails.
            if (!IsCurrentDisplayPreviewOperation(operationId, target))
            {
                bool stillOwnsOperation;
                lock (_displayPreviewOperationGate)
                    stillOwnsOperation = ReferenceEquals(_displayPreviewCancellationTokenSource, cts);
                // Retirement already stopped this owner. A reentrant command may
                // have accepted a successor that this continuation must not stop.
                if (stillOwnsOperation) _stopPreview();
                return;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Explicit cancellation invalidates the identity; a still-current timeout is a failure.
            if (IsCurrentIdentity(operationId, target))
            {
                log.Failed(new TimeoutException(), recoverable: true);
                ShowError("STranslate_Plugin_Tts_FishAudio_Preview_Timeout");
            }
            else log.Cancelled();
        }
        catch (Exception exception)
        {
            if (!IsCurrentDisplayPreviewOperation(operationId, target)) return;
            log.Failed(exception, recoverable: true);
            ShowError(FishAudioRequestPolicy.IsTimeout(exception) ? "STranslate_Plugin_Tts_FishAudio_Preview_Timeout" : PreviewPlaybackFailedKey);
        }
        finally { audio?.Dispose(); CompleteDisplayPreviewOperation(cts); }
    }

    private async Task<string?> RefreshAsync(long operationId, PreviewRefreshTarget target, CancellationToken token,
        OperationLog log, bool requireExactVoiceId = false)
    {
        var request = _captureRequest();
        try
        {
            var model = await request.ExecuteAsync(
                key => FishAudioApi.GetModelAsync(_context, key, target.VoiceId, token), log, token);
            if (!IsCurrentDisplayPreviewOperation(operationId, target) || !request.IsCurrent) return null;
            if (model is null || !VoiceDiscoveryCoordinator.MatchesRequestedVoice(model, target.VoiceId)
                || requireExactVoiceId && model.Id != target.VoiceId)
            {
                HostLog.Write(_context, log => log.LogWarning("{Operation} refresh returned no voice", TargetName(target)));
                ShowError(PreviewRefreshFailedKey);
                return null;
            }
            // Preview URL lookup and recovery bypass the metadata TTL cache.
            _metadataCache.Put(VoiceMetadata.FromModel(model, target.VoiceId), request.Scope, selectedPreview: target.SearchItem is null);
            if (!IsCurrentDisplayPreviewOperation(operationId, target)
                || !request.IsCurrent) return null;
            string? url;
            if (target.SearchItem is { } item)
            {
                ApplyRefreshedSearchItem(item, model);
                _cardRefreshed(item);
                url = item.SampleAudioUrl;
            }
            else
            {
                var cached = VoiceDiscoveryCoordinator.CreateCachedVoiceInfo(model);
                if (!_updateSettingsAndSave(settings => IsCurrentDisplayPreviewOperation(operationId, target)
                    && request.IsCurrent && string.Equals(settings.VoiceApiKey, request.ApiKey, StringComparison.Ordinal)
                    && TryApplyRefreshedCachedVoice(settings, target.VoiceId, cached, target.Language))) return null;
                if (!IsCurrentDisplayPreviewOperation(operationId, target)) return null;
                _applyCachedVoice(cached);
                url = cached.SampleAudioUrl;
            }
            if (!PreviewAudioUrlPolicy.TryCreateAllowedUri(url, out _)) { ShowError(PreviewUnavailableKey); return null; }
            if (PreviewAudioUrlPolicy.RequiresRefresh(url, FishAudioClock.LocalUtcNow())) { ShowError(PreviewRefreshFailedKey); return null; }
            return url;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (IsCurrentIdentity(operationId, target)) ShowError(PreviewRefreshFailedKey);
            return null;
        }
        catch (Exception exception)
        {
            if (!IsCurrentDisplayPreviewOperation(operationId, target) || !request.IsCurrent) return null;
            HostLog.Write(_context, log => log.LogWarning("{Operation} refresh failed ({ErrorType})", TargetName(target), exception.GetType().Name));
            ShowError(exception is PlatformAccessException denial ? denial.MessageKey : PreviewRefreshFailedKey);
            return null;
        }
    }

    private static string TargetName(PreviewRefreshTarget target) => target.SearchItem is null ? "Selected voice preview" : "Search result preview";
    private bool CanStartPreview(string operation)
    {
        if (FishAudioRequestPolicy.IsNetworkAvailable()) return true;
        HostLog.Write(_context, log => log.LogWarning("{Operation} preflight failed: Network unavailable", operation));
        ShowError(FishAudioRequestPolicy.NetworkUnavailableKey);
        return false;
    }
    private void ShowError(string key) => _context.Snackbar.ShowError(_context.GetTranslation(
        FishAudioRequestPolicy.IsNetworkAvailable() ? key : FishAudioRequestPolicy.NetworkUnavailableKey));

    internal static bool TryApplyRefreshedCachedVoice(
        Settings settings,
        string expectedVoiceId,
        CachedVoiceInfo cached,
        string language = "")
    {
        var profile = language.Length == 0 ? settings.DefaultVoice : settings.LanguageVoices.GetValueOrDefault(language);
        if (profile is null || !string.Equals(profile.VoiceId, expectedVoiceId, StringComparison.Ordinal))
            return false;

        profile.CachedVoice = cached;
        return true;
    }

    internal void CancelDisplayPreviewOperation()
    {
        bool stopPreparation;
        long retirementId;
        lock (_displayPreviewOperationGate)
        {
            // Open/Play can reenter settings edits before the controller accepts output.
            // Once accepted, only the controller owns the local player/buffer lifetime.
            stopPreparation = _displayPreviewOperationTarget is { } target
                && _getPreviewingVoiceId() != target.VoiceId;
            retirementId = ++_displayPreviewOperationId;
            CancelCurrentDisplayPreviewOperationLocked();
        }
        if (stopPreparation) StopRetiredPreparation(retirementId);
        PublishPreparingState();
    }

    private void StopRetiredPreparation(long retirementId)
    {
        // Cancellation callbacks may synchronously accept a new preview. The retired
        // operation has no authority over that successor's player or preparation.
        lock (_displayPreviewOperationGate)
            if (_displayPreviewOperationId != retirementId) return;
        _stopPreview();
    }

    private void ApplyRefreshedSearchItem(VoiceSearchItem item, ModelEntity model)
    {
        item.Title = model.Title;
        item.Description = model.Description;
        item.AuthorName = model.Author?.Nickname ?? "";
        item.TaskCount = model.TaskCount;
        item.Languages = model.Languages;
        item.VoiceTagChecked = true;
        item.VoiceTag = model.VoiceTag;
        item.CreatedAt = model.CreatedAt;
        item.SampleAudioUrl = model.Samples.FirstOrDefault()?.Audio;
        item.PreviewNeedsVoiceLookup = false;
        item.CoverImage = model.CoverImage;
        var coverImage = item.CoverImage;
        item.CoverUrl = _resolveCoverImageUrl(item.Id, coverImage, 64, url =>
        {
            if (!_isFacadeDisposed()
                && _getSearchResults().Contains(item)
                && string.Equals(item.CoverImage, coverImage, StringComparison.Ordinal))
            {
                item.CoverUrl = url;
            }
        });
    }

    internal void OnVoiceCardsChanged()
    {
        var stop = false;
        var retirementId = 0L;
        var cards = _getSearchResults();
        var previewingVoiceId = _getPreviewingVoiceId();
        lock (_displayPreviewOperationGate)
        {
            if (_displayPreviewOperationTarget is { SearchItem: { } pending } && !cards.Contains(pending))
            {
                // Play has returned before the controller publishes this ID. Its state
                // callback may reenter any card publication before ToggleAsync resumes.
                if (previewingVoiceId == pending.Id)
                    _acceptedOriginRemoved = true;
                else if (!_acceptedOriginRemoved)
                {
                    retirementId = ++_displayPreviewOperationId;
                    CancelCurrentDisplayPreviewOperationLocked();
                    stop = true;
                }
            }
        }
        if (stop)
        {
            StopRetiredPreparation(retirementId);
            PublishPreparingState();
        }
    }

    private bool TryBeginDisplayPreviewOperation(PreviewRefreshTarget target, out long operationId,
        out CancellationTokenSource cts, out CancellationToken cancellationToken)
    {
        lock (_displayPreviewOperationGate)
        {
            operationId = ++_displayPreviewOperationId;
            var cancelOnly = _displayPreviewCancellationTokenSource is not null
                && _displayPreviewOperationTarget?.VoiceId == target.VoiceId;
            CancelCurrentDisplayPreviewOperationLocked();
            if (_isDisposed || _isFacadeDisposed() || cancelOnly)
            {
                cts = null!;
                cancellationToken = default;
                return false;
            }
            cts = new CancellationTokenSource(PreviewAudioDownloader.Timeout, _timeProvider);
            cancellationToken = cts.Token;
            _displayPreviewCancellationTokenSource = cts;
            _displayPreviewOperationTarget = target;
            _acceptedOriginRemoved = false;
            return true;
        }
    }

    private bool IsCurrentDisplayPreviewOperation(long operationId, PreviewRefreshTarget target)
    {
        lock (_displayPreviewOperationGate)
            return IsCurrentIdentity(operationId, target) && _displayPreviewCancellationTokenSource?.IsCancellationRequested == false;
    }

    private bool IsCurrentIdentity(long operationId, PreviewRefreshTarget target)
    {
        bool acceptedOriginRemoved;
        lock (_displayPreviewOperationGate)
        {
            if (_isDisposed || _isFacadeDisposed() || _displayPreviewOperationId != operationId || _displayPreviewOperationTarget != target) return false;
            acceptedOriginRemoved = _acceptedOriginRemoved;
        }
        return target.SearchItem is null
            ? _getProfileLanguage() == target.Language && string.Equals(_getVoiceId(), target.VoiceId, StringComparison.Ordinal)
                && string.Equals(_getSettingsVoiceId(), target.VoiceId, StringComparison.Ordinal)
            : string.Equals(target.SearchItem.Id, target.VoiceId, StringComparison.Ordinal)
                && (acceptedOriginRemoved || _getSearchResults().Contains(target.SearchItem));
    }

    private void CompleteDisplayPreviewOperation(CancellationTokenSource cts)
    {
        lock (_displayPreviewOperationGate)
        {
            if (!ReferenceEquals(_displayPreviewCancellationTokenSource, cts)) return;
            _displayPreviewCancellationTokenSource = null;
            _displayPreviewOperationTarget = null;
            _acceptedOriginRemoved = false;
            cts.Dispose();
        }
        PublishPreparingState();
    }

    private void PublishPreparingState() => _runOnUiThread(() =>
    {
        string? voiceId;
        lock (_displayPreviewOperationGate)
            voiceId = _displayPreviewOperationTarget?.VoiceId;
        // Read the current owner when the UI callback runs, so a queued old completion cannot clear a new request.
        _applyPreparingState(voiceId);
    });
    private void CancelCurrentDisplayPreviewOperationLocked()
    {
        var cancellation = _displayPreviewCancellationTokenSource;
        _displayPreviewCancellationTokenSource = null;
        _displayPreviewOperationTarget = null;
        _acceptedOriginRemoved = false;
        if (cancellation is null) return;
        try { cancellation.Cancel(); }
        catch (AggregateException ex)
        {
            HostLog.Write(_context, log => log.LogWarning("Preview cancellation failed: {Type}", ex.GetType().Name));
        }
        finally { cancellation.Dispose(); }
    }
    public void Dispose()
    {
        lock (_displayPreviewOperationGate)
        {
            if (_isDisposed) return;
            _isDisposed = true;
            ++_displayPreviewOperationId;
            CancelCurrentDisplayPreviewOperationLocked();
        }
        PublishPreparingState();
        _stopPreview();
    }
    private readonly record struct PreviewRefreshTarget(string VoiceId, VoiceSearchItem? SearchItem, string Language = "");
}
