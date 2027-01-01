using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.Caching;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Model;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using Microsoft.Extensions.Logging;

namespace STranslate.Plugin.Tts.FishAudio.Presentation;

internal sealed class VoiceDiscoveryCoordinator : IDisposable
{
    private readonly Func<VoiceRequest> _captureRequest;
    private const int SearchPageSize = 6;

    private readonly IPluginContext _context;
    private readonly VoiceMetadataCache _metadataCache;
    private readonly Func<string> _getSearchQuery;
    private readonly Func<string> _getPageInput;
    private readonly Func<string> _getVoiceIdInput;
    private readonly Action<bool> _setSearching;
    private readonly Action<VoiceSearchPagination> _setSearchPagination;
    private readonly Action<string> _setPageInput;
    private readonly Action<bool> _setHasSearched;
    private readonly Action<List<VoiceSearchItem>> _setSearchResults;
    private readonly Func<string, string, int, Action<string>?, string> _resolveCoverImageUrl;
    private readonly Action _syncPreviewStateToResults;
    private readonly Action<string> _setVoiceIdWithoutSaving;
    private readonly Func<string, CachedVoiceInfo, bool> _persistSelectedVoice;
    private readonly Action<VoiceSearchItem?> _setByIdResult;
    private readonly Action<CachedVoiceInfo?> _applyCachedVoice;
    private readonly Action<string?> _setVoiceIdError;
    private readonly object _voiceIdErrorGate = new();
    private readonly TimeProvider _timeProvider;
    private readonly Action<Action> _runOnUiThread;
    private readonly Action<bool> _setSubmittingVoiceId;
    private readonly Func<bool> _isFacadeDisposed;
    private long _searchOperationId;
    private long _voiceIdOperationId;
    private bool _isDisposed;
    private CancellationTokenSource? _searchCancellationTokenSource;
    private CancellationTokenSource? _voiceIdCancellationTokenSource;
    private ITimer? _voiceIdErrorTimer;
    private long _voiceIdErrorVersion;
    private sealed class SearchPage(VoiceSearchCriteria criteria, VoiceSearchPagination pagination,
        int highestVisitedPage, List<VoiceSearchItem> results)
    {
        internal VoiceSearchCriteria Criteria { get; } = criteria;
        internal VoiceSearchPagination Pagination { get; } = pagination;
        internal int HighestVisitedPage { get; } = highestVisitedPage;
        internal List<VoiceSearchItem> Results { get; } = results;
    }

    private SearchPage? _committedPage;
    private VoiceSearchOptions _draftOptions = new();
    private readonly Action<VoiceSearchOptions> _setDraftOptions;

    internal VoiceDiscoveryCoordinator(
        IPluginContext context,
        Func<string> getSearchQuery,
        Func<string> getPageInput,
        Func<string> getVoiceIdInput,
        Action<bool> setSearching,
        Action<VoiceSearchPagination> setSearchPagination,
        Action<string> setPageInput,
        Action<bool> setHasSearched,
        Action<List<VoiceSearchItem>> setSearchResults,
        Func<string, string, int, Action<string>?, string> resolveCoverImageUrl,
        Action syncPreviewStateToResults,
        Action<string> setVoiceIdWithoutSaving,
        Func<string, CachedVoiceInfo, bool> persistSelectedVoice,
        Action<CachedVoiceInfo?> applyCachedVoice,
        Action<string?> setVoiceIdError,
        Action<bool> setSubmittingVoiceId,
        Func<bool> isFacadeDisposed,
        Action<VoiceSearchItem?>? setByIdResult = null,
        VoiceMetadataCache? metadataCache = null, Func<VoiceRequest>? captureRequest = null,
        TimeProvider? timeProvider = null, Action<Action>? runOnUiThread = null,
        Action<VoiceSearchOptions>? setDraftOptions = null)
    {
        _context = context;
        _captureRequest = captureRequest ?? (() => new VoiceRequest(new Settings(), _ => { }));
        _metadataCache = metadataCache ?? new VoiceMetadataCache();
        _getSearchQuery = getSearchQuery;
        _getPageInput = getPageInput;
        _getVoiceIdInput = getVoiceIdInput;
        _setSearching = setSearching;
        _setSearchPagination = setSearchPagination;
        _setPageInput = setPageInput;
        _setHasSearched = setHasSearched;
        _setSearchResults = setSearchResults;
        _resolveCoverImageUrl = resolveCoverImageUrl;
        _syncPreviewStateToResults = syncPreviewStateToResults;
        _setVoiceIdWithoutSaving = setVoiceIdWithoutSaving;
        _persistSelectedVoice = persistSelectedVoice;
        _setByIdResult = setByIdResult ?? (_ => { });
        _applyCachedVoice = applyCachedVoice;
        _setVoiceIdError = setVoiceIdError;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _runOnUiThread = runOnUiThread ?? (action => action());
        _setDraftOptions = setDraftOptions ?? (_ => { });
        _setSubmittingVoiceId = setSubmittingVoiceId;
        _isFacadeDisposed = isFacadeDisposed;
    }

    internal Task SearchVoicesAsync() =>
        ExecuteSearchAsync(1, new VoiceSearchCriteria(_getSearchQuery(), _draftOptions), newSearch: true);

    internal void EditSearchOptions(IEnumerable<string>? languages, string sort, string? tag = null)
    {
        if (_isDisposed || _isFacadeDisposed()) return;

        // Editing never claims an operation. Only a submission or navigation can replace a request.
        _draftOptions = new VoiceSearchOptions(languages, VoiceSearchCriteria.ParseSort(sort), tag);
        _setDraftOptions(_draftOptions);
    }

    internal bool HasUnsubmittedSearch => _committedPage is { Criteria: var criteria }
        ? criteria.Query != _getSearchQuery() || criteria.Sort != _draftOptions.Sort || criteria.Tag != _draftOptions.Tag
            || !criteria.Languages.SequenceEqual(_draftOptions.Languages)
        : !string.IsNullOrWhiteSpace(_getSearchQuery()) || _draftOptions.Languages.Count != 0
            || _draftOptions.Sort != VoiceSearchSort.Score || _draftOptions.Tag is not null;

    internal int? DisplayedSearchCount => _committedPage is { } page
        ? page.Pagination.ReportedTotal ?? page.Results.Count : null;

    internal void ClearSearchResults()
    {
        if (_isDisposed || _isFacadeDisposed()) return;

        // Detach both the page and the pending owner before hiding the pager can raise LostFocus.
        var operationId = Interlocked.Increment(ref _searchOperationId);
        var cancellation = _searchCancellationTokenSource;
        _searchCancellationTokenSource = null;
        var previous = _committedPage;
        _committedPage = null;
        try
        {
            _setHasSearched(false);
            if (!IsCurrentSearchOperation(operationId)) return;
            _setSearchResults([]);
            if (!IsCurrentSearchOperation(operationId)) return;
            _setSearchPagination(VoiceSearchPagination.Initial);
            if (!IsCurrentSearchOperation(operationId)) return;
            _setPageInput("1");
            if (!IsCurrentSearchOperation(operationId)) return;
            _setSearching(false);
            TraceSearch(new OperationLog(_context, AudioOperation.Search).Id, "cleared", previous?.Pagination.Page ?? 0, previous?.Results.Count ?? 0);
        }
        finally
        {
            CancelSearch(cancellation);
        }
    }

    internal int PageInputMaximum => _committedPage is { } page
        ? page.Pagination.InputMaximum(page.HighestVisitedPage) : 1;

    internal Task NextPageAsync() => _committedPage is { Pagination.HasNextPage: true } page
        ? ExecuteSearchAsync(page.Pagination.Page + 1, page.Criteria) : Task.CompletedTask;

    internal Task PrevPageAsync() => _committedPage is { Pagination.Page: > 1 } page
        ? ExecuteSearchAsync(page.Pagination.Page - 1, page.Criteria) : Task.CompletedTask;

    internal Task CommitPageInputAsync()
    {
        if (_committedPage is not { } page) return Task.CompletedTask;
        if (PageInputDraft.TryGetPage(_getPageInput(), out var requestedPage)
            && page.Pagination.CanRequestPage(requestedPage, page.HighestVisitedPage)
            && requestedPage != page.Pagination.Page)
        {
            _setPageInput(requestedPage.ToString());
            if (ReferenceEquals(_committedPage, page))
                return ExecuteSearchAsync(requestedPage, page.Criteria);
        }
        else
        {
            _setPageInput(page.Pagination.Page.ToString());
        }
        return Task.CompletedTask;
    }

    internal void SelectVoice(VoiceSearchItem? item)
    {
        if (item is null || !item.HasMetadata || !SettingsValidation.IsValidVoiceIdFormat(item.Id) || _isDisposed || _isFacadeDisposed())
            return;

        var cached = new CachedVoiceInfo
        {
            Title = item.Title,
            Description = item.Description,
            CoverImage = item.CoverImage,
            AuthorName = item.AuthorName,
            TaskCount = item.TaskCount,
            Languages = item.Languages,
            VoiceTag = item.VoiceTag,
            VoiceTagChecked = item.VoiceTagChecked,
            CreatedAt = item.CreatedAt,
            SampleAudioUrl = item.SampleAudioUrl,
            PreviewNeedsVoiceLookup = item.PreviewNeedsVoiceLookup,
        };
        if (!_persistSelectedVoice(item.Id, cached))
            return;

        _setVoiceIdWithoutSaving(item.Id);
        _applyCachedVoice(cached);
    }

    internal async Task SubmitVoiceIdAsync()
    {
        if (_isDisposed || _isFacadeDisposed())
            return;
        InvalidateVoiceIdInput();
        var voiceId = _getVoiceIdInput();
        if (string.IsNullOrEmpty(voiceId))
        {
            SetVoiceIdError(_context.GetTranslation("STranslate_Plugin_Tts_FishAudio_VoiceId_Empty"));
            return;
        }

        if (!SettingsValidation.IsValidVoiceIdFormat(voiceId))
        {
            var hint = _context.GetTranslation("STranslate_Plugin_Tts_FishAudio_VoiceId_InvalidFormat");
            SetVoiceIdError(string.Format(hint, voiceId.Length));
            return;
        }

        var request = _captureRequest();
        var operationId = BeginVoiceIdOperation(out var cts);
        var log = new OperationLog(_context, AudioOperation.Lookup);
        log.Started();
        _setSubmittingVoiceId(true);
        SetVoiceIdError(null);

        try
        {
            if (_metadataCache.TryGet(voiceId, out var cachedMetadata, request.Scope))
            {
                if (!IsCurrentVoiceIdOperation(operationId) || !request.IsCurrent) return;
                var item = MapMetadata(cachedMetadata);
                if (!IsCurrentVoiceIdOperation(operationId) || !request.IsCurrent) return;
                log.Completed();
                _setByIdResult(item);
                return;
            }
            var model = await request.ExecuteAsync(
                key => FishAudioApi.GetModelAsync(_context, key, voiceId, cts.Token), log, cts.Token);

            if (!IsCurrentVoiceIdOperation(operationId) || !request.IsCurrent)
                return;

            log.Completed();
            if (model is null || !MatchesRequestedVoice(model, voiceId))
            {
                SetVoiceIdError(_context.GetTranslation("STranslate_Plugin_Tts_FishAudio_Voice_NotFound"));
                return;
            }

            var result = MapSearchResult(model, request.Scope, voiceId);
            if (!IsCurrentVoiceIdOperation(operationId) || !request.IsCurrent)
                return;
            _setByIdResult(result);
            SetVoiceIdError(null);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            log.Cancelled();
        }
        catch (Exception ex)
        {
            if (IsCurrentVoiceIdOperation(operationId) && request.IsCurrent)
            {
                log.Failed(ex);
                _context.Snackbar.ShowError(FishAudioRequestPolicy.IsTimeout(ex)
                    ? _context.GetTranslation("STranslate_Plugin_Tts_FishAudio_Voice_LookupTimeout")
                    : FishAudioRequestPolicy.GetUserFacingError(_context, ex));
            }
        }
        finally
        {
            if (IsCurrentVoiceIdOperation(operationId))
                _setSubmittingVoiceId(false);
            CompleteVoiceIdOperation(cts);
            cts.Dispose();
        }
    }

    internal void InvalidateVoiceIdInput()
    {
        Interlocked.Increment(ref _voiceIdOperationId);
        SetVoiceIdError(null);
        var cancellation = _voiceIdCancellationTokenSource;
        _voiceIdCancellationTokenSource = null;
        _setSubmittingVoiceId(false);
        _setByIdResult(null);
        cancellation?.Cancel();
    }

    private void SetVoiceIdError(string? error, long? expectedVersion = null)
    {
        if (_isFacadeDisposed())
            return;

        ITimer? previous;
        long version;
        lock (_voiceIdErrorGate)
        {
            if (_isDisposed || (expectedVersion is { } expected && _voiceIdErrorVersion != expected))
                return;

            version = ++_voiceIdErrorVersion;
            previous = _voiceIdErrorTimer;
            _voiceIdErrorTimer = null;
        }
        previous?.Dispose();

        if (!IsCurrentVoiceIdError(version) || _isFacadeDisposed())
            return;
        if (error is not null)
        {
            // Creation/disposal may block or reenter; neither runs under the state gate.
            var candidate = _timeProvider.CreateTimer(_ => _runOnUiThread(() =>
            {
                // Disposing a timer cannot retract a callback already queued to WPF.
                // Conditional retirement rechecks the occurrence inside the UI action.
                SetVoiceIdError(null, version);
            }), null, TimeSpan.FromSeconds(5), Timeout.InfiniteTimeSpan);

            var facadeActive = !_isFacadeDisposed();
            bool attached;
            lock (_voiceIdErrorGate)
            {
                attached = facadeActive && !_isDisposed && _voiceIdErrorVersion == version;
                if (attached)
                    _voiceIdErrorTimer = candidate;
            }
            if (!attached)
            {
                candidate.Dispose();
                return;
            }
        }

        if (IsCurrentVoiceIdError(version) && !_isFacadeDisposed())
            _setVoiceIdError(error);
    }

    private bool IsCurrentVoiceIdError(long version)
    {
        lock (_voiceIdErrorGate)
            return !_isDisposed && _voiceIdErrorVersion == version;
    }

    internal static CachedVoiceInfo CreateCachedVoiceInfo(ModelEntity model) => new()
    {
        Title = model.Title,
        Description = model.Description,
        CoverImage = model.CoverImage,
        AuthorName = model.Author?.Nickname ?? "",
        TaskCount = model.TaskCount,
        Languages = model.Languages,
        VoiceTag = model.VoiceTag,
        VoiceTagChecked = true,
        CreatedAt = model.CreatedAt,
        SampleAudioUrl = model.Samples.FirstOrDefault()?.Audio,
    };

    private void TraceSearch(long operationId, string stage, int page, int count = 0, int tagged = 0)
    {
        try
        {
            _context.Logger?.LogDebug("Fish Audio Search {Stage} [op:{Id}] page={Page} items={Count} tagged={Tagged}",
                stage, operationId, page, count, tagged);
        }
        catch (Exception)
        {
            // Host diagnostics must not affect request ownership, publication or the original error.
        }
    }

    private async Task ExecuteSearchAsync(int requestedPage, VoiceSearchCriteria criteria, bool newSearch = false)
    {
        if (_isDisposed || _isFacadeDisposed()) return;
        var request = _captureRequest();
        var operationId = BeginSearchOperation(out var cts);
        var searchLog = new OperationLog(_context, AudioOperation.Search);
        try
        {
            if (!IsCurrentSearchOperation(operationId) || !request.IsCurrent) return;
            _setSearching(true);
            TraceSearch(searchLog.Id, newSearch ? "submitted" : "paging", requestedPage);
            if (!IsCurrentSearchOperation(operationId) || !request.IsCurrent) return;

            var response = await request.ExecuteAsync(key => FishAudioApi.SearchModelsAsync(
                _context, key, criteria, SearchPageSize, requestedPage, cts.Token), searchLog, cts.Token);

            if (!IsCurrentSearchOperation(operationId) || !request.IsCurrent)
                return;

            if (response is null)
                throw new InvalidOperationException("Fish Audio voice search returned an empty response.");

            // Validate and detach provider data before changing the last successful
            // relationship. Queue one publication unit, then recheck its owner there.
            var pagination = VoiceSearchPagination.FromResponse(response, requestedPage, SearchPageSize);
            var metadata = (response.Items ?? []).Where(IsSelectableVoice).Select(model => VoiceMetadata.FromModel(model)).ToArray();
            var results = metadata.Select(CreateSearchItem).ToList();
            _runOnUiThread(() =>
            {
                if (!IsCurrentSearchOperation(operationId) || !request.IsCurrent) return;
                var highest = newSearch ? 1 : Math.Max(_committedPage?.HighestVisitedPage ?? 1, requestedPage);
                var page = new SearchPage(criteria, pagination, highest, results);
                _committedPage = page;
                _setSearchPagination(page.Pagination);
                if (!IsCurrentSearchOperation(operationId) || !request.IsCurrent) return;
                _setPageInput(requestedPage.ToString());
                if (!IsCurrentSearchOperation(operationId) || !request.IsCurrent) return;
                _setHasSearched(true);
                if (!IsCurrentSearchOperation(operationId) || !request.IsCurrent) return;
                _setSearchResults(page.Results);
                _syncPreviewStateToResults();
                TraceSearch(searchLog.Id, "published", requestedPage, page.Results.Count,
                    page.Results.Count(item => item.VoiceTag is not null));
                searchLog.Completed();

                // Covers/cache notifications are enrichment, after the complete
                // successful snapshot (and canonical page bound) is visible.
                for (var index = 0; index < results.Count && IsCurrentSearchOperation(operationId) && request.IsCurrent; index++)
                {
                    try
                    {
                        _metadataCache.Put(metadata[index], request.Scope);
                        if (!IsCurrentSearchOperation(operationId) || !request.IsCurrent) return;
                        ResolveCover(results[index]);
                    }
                    catch (Exception)
                    {
                        // Enrichment cannot turn a valid metadata response into a
                        // partially failed Apply. Never log remote URLs or text.
                        HostLog.Write(_context, log => log.LogWarning("Voice search display enrichment failed."));
                    }
                }
            });
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _runOnUiThread(() =>
            {
                if (!IsCurrentSearchOperation(operationId) || !request.IsCurrent) return;
                searchLog.Failed(ex);
                var retained = _committedPage is not null;
                _setPageInput((_committedPage?.Pagination.Page ?? 1).ToString());
                if (!IsCurrentSearchOperation(operationId) || !request.IsCurrent) return;
                ReportSearchFailure(ex, retained);
            });
        }
        finally
        {
            _runOnUiThread(() =>
            {
                if (IsCurrentSearchOperation(operationId)) _setSearching(false);
            });
            if (cts.IsCancellationRequested)
                searchLog.Cancelled();
            CompleteSearchOperation(cts);
            cts.Dispose();
        }
    }

    private void ReportSearchFailure(Exception error, bool retained)
    {
        const string prefix = "STranslate_Plugin_Tts_FishAudio_Search_";
        var message = FishAudioRequestPolicy.IsTimeout(error)
            ? _context.GetTranslation(prefix + "Timeout")
            : FishAudioRequestPolicy.GetUserFacingError(_context, error, prefix + "Failed");
        if (retained) message += " " + _context.GetTranslation(prefix + "Retained");
        _context.Snackbar.ShowError(message);
    }

    internal static bool MatchesRequestedVoice(ModelEntity model, string voiceId) =>
        IsSelectableVoice(model) && (string.IsNullOrEmpty(model.Id) || model.Id == voiceId);

    internal static bool IsSelectableVoice(ModelEntity model) =>
        string.IsNullOrWhiteSpace(model.Type) || string.Equals(model.Type, "tts", StringComparison.OrdinalIgnoreCase);

    private VoiceSearchItem MapSearchResult(ModelEntity model, string credentialScope, string? voiceId = null)
    {
        var metadata = VoiceMetadata.FromModel(model, voiceId);
        _metadataCache.Put(metadata, credentialScope);
        return MapMetadata(metadata);
    }

    private VoiceSearchItem MapMetadata(VoiceMetadata metadata)
    {
        var item = CreateSearchItem(metadata);
        ResolveCover(item);
        return item;
    }

    private static VoiceSearchItem CreateSearchItem(VoiceMetadata metadata) => new()
    {
        Id = metadata.VoiceId,
        Title = metadata.Title,
        Description = metadata.Description,
        AuthorName = metadata.AuthorName,
        TaskCount = metadata.TaskCount,
        Languages = metadata.Languages,
        VoiceTag = metadata.VoiceTag,
        VoiceTagChecked = metadata.VoiceTagChecked,
        CreatedAt = metadata.CreatedAt,
        SampleAudioUrl = metadata.SampleAudioUrl,
        CoverImage = metadata.CoverImage,
    };

    private void ResolveCover(VoiceSearchItem item) =>
        item.CoverUrl = _resolveCoverImageUrl(item.Id, item.CoverImage, 64, url => item.CoverUrl = url);

    private long BeginSearchOperation(out CancellationTokenSource cts)
    {
        var previous = _searchCancellationTokenSource;
        cts = new CancellationTokenSource();
        var operationId = Interlocked.Increment(ref _searchOperationId);
        _searchCancellationTokenSource = cts;
        CancelSearch(previous);
        return operationId;
    }

    private void CancelSearch(CancellationTokenSource? source)
    {
        try { source?.Cancel(); }
        catch (AggregateException error) { new OperationLog(_context, AudioOperation.Search).Failed(error, recoverable: true); }
        catch (ObjectDisposedException) { /* The previous request already completed. */ }
    }

    private bool IsCurrentSearchOperation(long operationId) =>
        !Volatile.Read(ref _isDisposed)
        && !_isFacadeDisposed()
        && Volatile.Read(ref _searchOperationId) == operationId;

    private void CompleteSearchOperation(CancellationTokenSource cts)
    {
        if (ReferenceEquals(_searchCancellationTokenSource, cts))
            _searchCancellationTokenSource = null;
    }

    private long BeginVoiceIdOperation(out CancellationTokenSource cts)
    {
        var previous = _voiceIdCancellationTokenSource;
        cts = new CancellationTokenSource();
        var operationId = Interlocked.Increment(ref _voiceIdOperationId);
        _voiceIdCancellationTokenSource = cts;
        previous?.Cancel();
        return operationId;
    }

    private bool IsCurrentVoiceIdOperation(long operationId) =>
        !Volatile.Read(ref _isDisposed)
        && !_isFacadeDisposed()
        && Volatile.Read(ref _voiceIdOperationId) == operationId;

    private void CompleteVoiceIdOperation(CancellationTokenSource cts)
    {
        if (ReferenceEquals(_voiceIdCancellationTokenSource, cts))
            _voiceIdCancellationTokenSource = null;
    }

    internal void InvalidateCredentials()
    {
        Interlocked.Increment(ref _searchOperationId);
        Interlocked.Increment(ref _voiceIdOperationId);
        var searchCancellation = _searchCancellationTokenSource;
        var voiceIdCancellation = _voiceIdCancellationTokenSource;
        _searchCancellationTokenSource = null;
        _voiceIdCancellationTokenSource = null;
        // Retain displayed results and the committed navigation state. Later explicit
        // requests capture the accepted key and use its separate metadata-cache scope.
        _setSearching(false);
        _setSubmittingVoiceId(false);
        CancelSearch(searchCancellation);
        voiceIdCancellation?.Cancel();
    }

    internal void InvalidateOperations()
    {
        ITimer? timer;
        lock (_voiceIdErrorGate)
        {
            if (_isDisposed)
                return;

            Volatile.Write(ref _isDisposed, true);
            ++_voiceIdErrorVersion;
            timer = _voiceIdErrorTimer;
            _voiceIdErrorTimer = null;
            Interlocked.Increment(ref _searchOperationId);
            Interlocked.Increment(ref _voiceIdOperationId);
        }
        timer?.Dispose();
    }

    public void Dispose()
    {
        InvalidateOperations();

        var searchCancellation = _searchCancellationTokenSource;
        var voiceIdCancellation = _voiceIdCancellationTokenSource;
        _searchCancellationTokenSource = null;
        _voiceIdCancellationTokenSource = null;
        // Disposal propagates the first callback failure after retiring both sources.
        try { searchCancellation?.Cancel(); }
        catch (Exception failure)
        {
            new OperationLog(_context, AudioOperation.Search).Failed(failure, recoverable: true);
            try { voiceIdCancellation?.Cancel(); }
            catch (Exception secondary) { new OperationLog(_context, AudioOperation.Lookup).Failed(secondary, recoverable: true); }
            throw;
        }
        voiceIdCancellation?.Cancel();
    }
}
