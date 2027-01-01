using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.Caching;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Presentation;

namespace STranslate.Plugin.Tts.FishAudio.ViewModel;

public enum VoiceBrowseMode { Search, ById, Favorites }

public partial class SettingsViewModel
{
    private const int FavoritePageSize = 6;
    private readonly VoiceMetadataCache _voiceMetadataCache;
    private readonly FavoriteVoiceStore _favoriteStore;
    private readonly object _favoritesPersistenceGate = new();
    private FavoriteVoiceState _favoriteState = FavoriteVoiceState.Empty;
    private IReadOnlyList<string> FavoriteIds => _favoriteState.Ids;
    private CancellationTokenSource? _favoritePageCancellation;
    private long _favoritePageGeneration;
    private string? _favoritePageDisplayScope;
    private Action<string, VoiceMetadata>? _metadataUpdatedHandler;

    internal Task PendingFavoriteMetadataTask { get; private set; } = Task.CompletedTask;

    [ObservableProperty]
    public partial List<VoiceSearchItem> ByIdResults { get; set; } = [];

    [ObservableProperty]
    public partial List<VoiceSearchItem> FavoriteResults { get; set; } = [];

    [ObservableProperty]
    public partial string? FavoritesError { get; set; }

    [ObservableProperty]
    public partial bool CanRetryFavorites { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowFavoritePrevPage))]
    [NotifyPropertyChangedFor(nameof(ShowFavoriteNextPage))]
    public partial int FavoritePage { get; set; } = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowFavoriteNextPage))]
    [NotifyPropertyChangedFor(nameof(ShowFavoritePagination))]
    public partial int FavoriteTotalPages { get; set; } = 1;

    [ObservableProperty]
    public partial int FavoriteCount { get; set; }

    [ObservableProperty]
    public partial string FavoritePageInput { get; set; } = "1";

    public bool ShowFavoritePrevPage => FavoritePage > 1;
    public bool ShowFavoriteNextPage => FavoritePage < FavoriteTotalPages;
    public bool ShowFavoritePagination => FavoriteTotalPages > 1;
    public bool IsSelectedVoiceFavorite => SettingsValidation.IsValidVoiceIdFormat(VoiceId)
        && FavoriteIds.Contains(VoiceId, StringComparer.Ordinal);

    [RelayCommand]
    private void ToggleSelectedVoiceFavorite() => ToggleFavoriteId(VoiceId);

    [RelayCommand]
    private void SwitchToFavorites()
    {
        BrowseMode = VoiceBrowseMode.Favorites;
        ReloadFavorites();
    }

    [RelayCommand]
    private void FavoriteNextPage()
    {
        if (ShowFavoriteNextPage)
            ShowFavoritePage(FavoritePage + 1);
    }

    [RelayCommand]
    private void FavoritePrevPage()
    {
        if (ShowFavoritePrevPage)
            ShowFavoritePage(FavoritePage - 1);
    }

    [RelayCommand]
    private void CommitFavoritePageInput()
    {
        if (PageInputDraft.TryGetPage(FavoritePageInput, out var page) && page <= FavoriteTotalPages && page != FavoritePage)
            ShowFavoritePage(page);
        else
            FavoritePageInput = FavoritePage.ToString();
    }

    [RelayCommand]
    private void ToggleFavorite(VoiceSearchItem? item)
    {
        if (item is not null)
            ToggleFavoriteId(item.Id);
    }

    private bool SaveFavoriteIds(string[] ids)
    {
        var previous = _settingsWriteLease is null ? _settings.FavoriteVoiceIds : null;
        try
        {
            return UpdateSettingsAndSave(candidate => candidate.FavoriteVoiceIds = ids);
        }
        catch
        {
            // Standalone editors mutate their settings directly before saving.
            if (previous is not null)
                _settings.FavoriteVoiceIds = previous;
            throw;
        }
    }

    private void ToggleFavoriteId(string voiceId)
    {
        if (_isDisposed || !SettingsValidation.IsValidVoiceIdFormat(voiceId))
            return;
        if (_settings.IsReadOnly)
        {
            ShowFavoriteError("Favorites_ReadOnly");
            return;
        }
        if (_settings.FavoriteVoiceImportPending)
        {
            ShowFavoriteError("Favorites_LoadFailed");
            return;
        }
        var add = !FavoriteIds.Contains(voiceId, StringComparer.Ordinal);
        var credential = CaptureFavoriteCredential();
        FavoriteVoiceSnapshot? snapshot = null;
        var sequence = 0L;
        if (add && _voiceMetadataCache.TryGetObservation(voiceId, out var metadata, out var observation, credential.Scope, includeExpired: true))
        {
            snapshot = CreateFavoriteSnapshot(metadata, observation.ObservedAtUtc);
            if (snapshot is not null || metadata.IsKnownNonPublic)
                sequence = observation.Sequence;
        }
        FavoriteVoiceState? savedState = null;
        try
        {
            // Acquire generation authorization before the profile and cache locks.
            // SaveFavoriteIds reenters the same SettingsStore persistence gate.
            void Save()
            {
                var current = IsCurrentFavoriteCredential(credential);
                savedState = _favoriteStore.SetFavorite(voiceId, add, current ? snapshot : null, current ? sequence : 0);
            }

            lock (_favoritesPersistenceGate)
            {
                if (_isDisposed)
                    return;
                if (_settingsWriteLease is { } lease)
                {
                    if (!SettingsStore.TryExecuteWithWriteLease(_settings, lease, Save))
                        return;
                }
                else
                {
                    Save();
                }
            }
            if (_isDisposed)
                return;
            FavoritesError = null;
            _favoriteState = savedState!;
            RefreshFavoriteCards();
            SyncFavoriteState();
        }
        catch (FavoriteVoiceLimitException)
        {
            ShowFavoriteError("Favorites_Limit");
        }
        catch (Exception error)
        {
            new OperationLog(_context, AudioOperation.Favorites).Failed(error);
            ShowFavoriteError("Favorites_SaveFailed");
        }
    }

    [RelayCommand]
    private void RetryFavorites()
    {
        if (_isDisposed || !CanRetryFavorites || !IsFavoritesMode) return;
        if (_settings.FavoriteVoiceImportPending && _settingsWriteLease is { } lease)
        {
            try { SettingsStore.RetryFavoriteImport(_context, _settings, lease); }
            catch (Exception error) { new OperationLog(_context, AudioOperation.Favorites).Failed(error); }
        }
        ReloadFavorites();
    }

    private void ReloadFavorites()
    {
        if (_isDisposed)
            return;
        try
        {
            _favoriteState = _favoriteStore.ReadState(includeMetadata: IsFavoritesMode && ShowVoiceBrowser);
            CanRetryFavorites = false;
            FavoritesError = _settings.IsReadOnly
                ? _context.GetTranslation("STranslate_Plugin_Tts_FishAudio_Favorites_ReadOnly")
                : null;
        }
        catch (Exception error)
        {
            // Keep any already-displayed IDs on a failed reload. Never replace a broken file.
            CanRetryFavorites = true;
            FavoritesError = _context.GetTranslation("STranslate_Plugin_Tts_FishAudio_Favorites_Unavailable");
            if (IsFavoritesMode)
            {
                new OperationLog(_context, AudioOperation.Favorites).Failed(error);
                ShowFavoriteError("Favorites_LoadFailed");
            }
        }
        RefreshFavoriteCards();
        SyncFavoriteState();
    }

    private void ShowFavoriteError(string suffix) =>
        _context.Snackbar.ShowError(_context.GetTranslation("STranslate_Plugin_Tts_FishAudio_" + suffix));

    private List<VoiceSearchItem> GetVoiceCards() => [.. SearchResults, .. ByIdResults, .. FavoriteResults];

    private void SyncFavoriteState()
    {
        var ids = FavoriteIds.ToHashSet(StringComparer.Ordinal);
        foreach (var card in GetVoiceCards())
        {
            card.IsFavorite = ids.Contains(card.Id);
            card.IsApplied = SettingsValidation.IsValidVoiceIdFormat(VoiceId)
                && string.Equals(card.Id, VoiceId, StringComparison.Ordinal);
        }
        OnPropertyChanged(nameof(IsSelectedVoiceFavorite));
    }

    private void RefreshFavoriteCards()
    {
        FavoriteCount = FavoriteIds.Count;
        FavoriteTotalPages = Math.Max(1, (FavoriteCount + FavoritePageSize - 1) / FavoritePageSize);
        ShowFavoritePage(Math.Min(FavoritePage, FavoriteTotalPages));
    }

    private void ShowFavoritePage(int page)
    {
        var generation = CancelFavoritePageLoad();
        if (generation != _favoritePageGeneration)
            return;
        var credential = CaptureFavoriteCredential();
        var now = _voiceMetadataCache.UtcNow;
        var isVisible = IsFavoritesMode && ShowVoiceBrowser;
        var canRetainPageMetadata = string.Equals(_favoritePageDisplayScope, credential.Scope, StringComparison.Ordinal);
        FavoritePage = page;
        if (generation != _favoritePageGeneration)
            return;
        FavoritePageInput = page.ToString();
        if (generation != _favoritePageGeneration)
            return;
        var state = _favoriteState;
        var previous = FavoriteResults.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var pending = new List<FavoriteLookup>(FavoritePageSize);
        var removals = new List<FavoriteVoiceSnapshotUpdate>();
        var cards = new List<VoiceSearchItem>(FavoritePageSize);
        foreach (var id in state.Ids.Reverse().Skip((page - 1) * FavoritePageSize).Take(FavoritePageSize))
        {
            if (generation != _favoritePageGeneration)
                return;
            var found = previous.TryGetValue(id, out var card);
            card ??= new VoiceSearchItem { Id = id };
            cards.Add(card);
            card.IsFavorite = true;
            if (generation != _favoritePageGeneration)
                return;
            if (_voiceMetadataCache.TryGetObservation(id, out var metadata, out var observation, credential.Scope))
            {
                if (isVisible && metadata.IsKnownNonPublic && state.Snapshots.ContainsKey(id))
                    removals.Add(new FavoriteVoiceSnapshotUpdate(id, state.Memberships[id], null, observation.Sequence));
                ApplyMetadata(card, metadata);
                continue;
            }

            var freshSnapshot = false;
            if (state.Snapshots.TryGetValue(id, out var snapshot))
            {
                ApplyMetadata(card, new VoiceMetadata(id, snapshot.Title, snapshot.Description, snapshot.CoverImage,
                    snapshot.AuthorName, snapshot.TaskCount, null, snapshot.Languages, snapshot.CreatedAt,
                    VoiceTag: snapshot.VoiceTag, VoiceTagChecked: snapshot.VoiceTagChecked),
                    previewNeedsVoiceLookup: snapshot.HasPreviewSample, resolveCover: isVisible);
                var age = now - snapshot.ObservedAtUtc;
                freshSnapshot = (snapshot.VoiceTagChecked || snapshot.VoiceTag is not null)
                    && age >= TimeSpan.Zero && age < VoiceMetadataCache.Lifetime;
            }
            else if (!found || !canRetainPageMetadata)
            {
                ResetMetadataPlaceholder(card);
            }

            if (!freshSnapshot && !_voiceMetadataCache.HasFavoriteFailureCooldown(id, credential.Scope))
                pending.Add(new FavoriteLookup(card, state.Memberships[id]));
        }

        if (generation != _favoritePageGeneration)
            return;
        _favoritePageDisplayScope = credential.Scope;
        FavoriteResults = cards;
        if (removals.Count != 0)
            SaveFavoriteSnapshots(removals, generation, credential);
        if (!isVisible || !IsCurrentFavoritePage(generation, credential) || FavoritesError is not null || pending.Count == 0)
            return;

        var cancellation = new CancellationTokenSource();
        _favoritePageCancellation = cancellation;
        foreach (var lookup in pending.Where(lookup => !lookup.Card.HasMetadata))
            lookup.Card.IsLoadingMetadata = true;
        PendingFavoriteMetadataTask = LoadFavoritePageAsync(pending, generation, credential, cancellation);
    }

    private async Task LoadFavoritePageAsync(IReadOnlyList<FavoriteLookup> lookups, long generation,
        FavoriteCredential credential, CancellationTokenSource cancellation)
    {
        try
        {
            // Capture the cancellation token once before requests can publish or reenter.
            var token = cancellation.Token;
            var results = await Task.WhenAll(lookups.Select(lookup => LoadFavoriteMetadataAsync(lookup, generation, credential, token)));
            var updates = results.OfType<FavoriteVoiceSnapshotUpdate>().ToArray();
            // Only public snapshots are shared. A sibling may have switched
            // the page to anonymous access while these lookups were in flight.
            var current = CaptureFavoriteCredential();
            if (updates.Length != 0 && ReferenceEquals(current.Identity, credential.Identity)
                && IsCurrentFavoritePage(generation, current))
                SaveFavoriteSnapshots(updates, generation, current);
        }
        finally
        {
            Interlocked.CompareExchange(ref _favoritePageCancellation, null, cancellation);
            cancellation.Dispose();
        }
    }

    private async Task<FavoriteVoiceSnapshotUpdate?> LoadFavoriteMetadataAsync(FavoriteLookup lookup,
        long generation, FavoriteCredential credential, CancellationToken token)
    {
        var card = lookup.Card;
        var request = CaptureVoiceRequest();
        if (!ReferenceEquals(request.Identity, credential.Identity)) return null;
        credential = new FavoriteCredential(request.ApiKey, request.Identity);
        try
        {
            if (!IsCurrentFavoriteCard(lookup, generation, credential))
                return null;
            var model = await request.ExecuteAsync(
                key => FishAudioApi.GetModelAsync(_context, key, card.Id, token),
                new OperationLog(_context, AudioOperation.Favorites), token);
            credential = new FavoriteCredential(request.ApiKey, request.Identity);
            if (!request.IsCurrent || !IsCurrentFavoriteCard(lookup, generation, credential))
                return null;
            if (model is null || !string.Equals(model.Id, card.Id, StringComparison.Ordinal)
                || !VoiceDiscoveryCoordinator.IsSelectableVoice(model))
            {
                _voiceMetadataCache.RecordFavoriteFailure(card.Id, credential.Scope);
                if (!card.HasMetadata)
                    card.MetadataError = _context.GetTranslation("STranslate_Plugin_Tts_FishAudio_Voice_NotFound");
                return null;
            }

            var metadata = VoiceMetadata.FromModel(model);
            var observation = _voiceMetadataCache.Put(metadata, credential.Scope, notify: false);
            UpdateSelectedTag(metadata, credential, CaptureSelectedTagTarget(metadata));
            if (!IsCurrentFavoriteCard(lookup, generation, credential)) return null;
            if (metadata.IsKnownNonPublic)
                SaveFavoriteSnapshots([new(card.Id, lookup.Membership, null, observation.Sequence)], generation, credential);
            foreach (var currentCard in GetVoiceCards().Where(item => item.Id == card.Id))
            {
                if (!IsCurrentFavoriteCard(lookup, generation, credential))
                    return null;
                ApplyMetadata(currentCard, metadata);
            }
            if (!IsCurrentFavoriteCard(lookup, generation, credential))
                return null;
            var snapshot = CreateFavoriteSnapshot(metadata, observation.ObservedAtUtc);
            if (snapshot is not null)
                return new FavoriteVoiceSnapshotUpdate(card.Id, lookup.Membership, snapshot, observation.Sequence);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception)
        {
            credential = new FavoriteCredential(request.ApiKey, request.Identity);
            if (request.IsCurrent && IsCurrentFavoriteCard(lookup, generation, credential))
            {
                _voiceMetadataCache.RecordFavoriteFailure(card.Id, credential.Scope);
                if (!card.HasMetadata)
                    card.MetadataError = FishAudioRequestPolicy.GetUserFacingError(_context, exception);
            }
        }
        finally
        {
            var current = CaptureFavoriteCredential();
            if (ReferenceEquals(current.Identity, request.Identity) && IsCurrentFavoriteCard(lookup, generation, current))
                card.IsLoadingMetadata = false;
        }
        return null;
    }

    private FavoriteCredential CaptureFavoriteCredential()
    {
        string apiKey;
        object identity;
        lock (_settings)
        {
            apiKey = _settings.VoiceApiKey;
            identity = _settings.CredentialIdentity;
        }
        return new FavoriteCredential(apiKey, identity);
    }

    private bool IsCurrentFavoriteCredential(FavoriteCredential credential)
    {
        lock (_settings)
            return ReferenceEquals(_settings.CredentialIdentity, credential.Identity)
                && string.Equals(_settings.VoiceApiKey, credential.ApiKey, StringComparison.Ordinal);
    }

    private bool IsCurrentFavoritePage(long generation, FavoriteCredential credential) =>
        !_isDisposed && IsFavoritesMode && ShowVoiceBrowser && generation == Volatile.Read(ref _favoritePageGeneration)
        && IsCurrentFavoriteCredential(credential);

    private bool IsCurrentFavoriteCard(FavoriteLookup lookup, long generation, FavoriteCredential credential) =>
        IsCurrentFavoritePage(generation, credential) && FavoriteResults.Contains(lookup.Card)
        && _favoriteState.Memberships.TryGetValue(lookup.Card.Id, out var current) && ReferenceEquals(current, lookup.Membership);

    internal static FavoriteVoiceSnapshot? CreateFavoriteSnapshot(VoiceMetadata metadata, DateTimeOffset observedAtUtc)
    {
        if (!string.Equals(metadata.Visibility, "public", StringComparison.Ordinal))
            return null;
        return new FavoriteVoiceSnapshot
        {
            VoiceId = metadata.VoiceId,
            Title = metadata.Title,
            Description = metadata.Description,
            AuthorName = metadata.AuthorName,
            TaskCount = metadata.TaskCount,
            Languages = metadata.Languages,
            VoiceTag = metadata.VoiceTag,
            VoiceTagChecked = metadata.VoiceTagChecked,
            CreatedAt = metadata.CreatedAt,
            CoverImage = metadata.CoverImage,
            HasPreviewSample = PreviewAudioUrlPolicy.TryCreateAllowedUri(metadata.SampleAudioUrl, out _),
            ObservedAtUtc = observedAtUtc,
        }.Normalize();
    }

    private void SaveFavoriteSnapshots(IReadOnlyList<FavoriteVoiceSnapshotUpdate> updates,
        long? generation, FavoriteCredential credential)
    {
        bool CanSave() => generation is { } page
            ? IsCurrentFavoritePage(page, credential)
            : !_isDisposed && IsCurrentFavoriteCredential(credential);

        try
        {
            lock (_favoritesPersistenceGate)
            {
                if (!CanSave())
                    return;

                void SaveIfCurrent()
                {
                    if (!CanSave())
                        return;
                    var snapshots = _favoriteStore.UpdateSnapshots(updates);
                    _favoriteState = _favoriteState with { Snapshots = snapshots };
                }

                if (_settingsWriteLease is { } lease)
                    SettingsStore.TryExecuteWithWriteLease(_settings, lease, SaveIfCurrent);
                else
                    SaveIfCurrent();
            }
        }
        catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException or
            System.Text.Json.JsonException or System.IO.InvalidDataException)
        {
            // A cache failure does not change an accepted bookmark or the displayed card.
        }
    }

    private long CancelFavoritePageLoad()
    {
        var generation = Interlocked.Increment(ref _favoritePageGeneration);
        var cancellation = Interlocked.Exchange(ref _favoritePageCancellation, null);
        foreach (var card in FavoriteResults)
            card.IsLoadingMetadata = false;
        try { cancellation?.Cancel(); }
        catch (ObjectDisposedException) { } // The worker finished before cancellation.
        catch (AggregateException ex)
        {
            // The generation has already retired this page. Finish publishing the new view.
            HostLog.Write(_context, log => log.LogWarning("Favorite page cancellation failed: {Type}", ex.GetType().Name));
        }
        return generation;
    }

    private sealed record FavoriteLookup(VoiceSearchItem Card, object Membership);

    private sealed class FavoriteCredential(string apiKey, object identity)
    {
        internal string ApiKey { get; } = apiKey;
        internal object Identity { get; } = identity;
        internal string Scope { get; } = VoiceMetadataCache.CredentialScope(apiKey);
    }

    private static void ResetMetadataPlaceholder(VoiceSearchItem card)
    {
        card.HasMetadata = false;
        card.IsLoadingMetadata = false;
        card.MetadataError = null;
        card.Title = card.Id;
        card.Description = "";
        card.AuthorName = "";
        card.TaskCount = 0;
        card.Languages = [];
        card.VoiceTagChecked = false;
        card.VoiceTag = null;
        card.CreatedAt = null;
        card.SampleAudioUrl = null;
        card.PreviewNeedsVoiceLookup = false;
        card.CoverImage = "";
        card.CoverUrl = "";
    }

    private void SubscribeToVoiceMetadataUpdates()
    {
        _voiceMetadataCache.MetadataUpdated -= _metadataUpdatedHandler;
        object credentialIdentity;
        lock (_settings)
            credentialIdentity = _settings.CredentialIdentity;
        // Cache notifications snapshot their subscribers. A reentrant key edit must
        // leave that old snapshot bound to its original accepted publication identity.
        _metadataUpdatedHandler = (scope, metadata) => OnVoiceMetadataUpdated(scope, metadata, credentialIdentity);
        _voiceMetadataCache.MetadataUpdated += _metadataUpdatedHandler;
    }

    private void OnVoiceMetadataUpdated(string credentialScope, VoiceMetadata metadata, object credentialIdentity)
    {
        var target = CaptureSelectedTagTarget(metadata);
        RunOnUiThread(() =>
        {
            var credential = CaptureFavoriteCredential();
            if (_isDisposed || !ReferenceEquals(credential.Identity, credentialIdentity) || credentialScope != credential.Scope
                || !_voiceMetadataCache.TryGetObservation(metadata.VoiceId, out var current, out var observation, credentialScope)
                || !ReferenceEquals(current, metadata))
                return;
            // Selected preview performs its own complete leased update after
            // subscribers have had a chance to invalidate the operation.
            if (!observation.SelectedPreview)
                UpdateSelectedTag(metadata, credential, target);
            if (_isDisposed || !IsCurrentFavoriteCredential(credential)) return;
            if (metadata.IsKnownNonPublic && _favoriteState.Memberships.TryGetValue(metadata.VoiceId, out var membership))
            {
                SaveFavoriteSnapshots([new(metadata.VoiceId, membership, null, observation.Sequence)], null, credential);
            }
            foreach (var card in GetVoiceCards().Where(card => card.Id == metadata.VoiceId))
                ApplyMetadata(card, metadata);
        });
    }

    private void ApplyMetadata(VoiceSearchItem card, VoiceMetadata metadata, bool previewNeedsVoiceLookup = false, bool resolveCover = true)
    {
        card.Title = string.IsNullOrEmpty(metadata.Title) ? card.Id : metadata.Title;
        card.Description = metadata.Description;
        card.AuthorName = metadata.AuthorName;
        card.TaskCount = metadata.TaskCount;
        card.Languages = metadata.Languages;
        card.VoiceTagChecked = metadata.VoiceTagChecked;
        card.VoiceTag = metadata.VoiceTag;
        card.CreatedAt = metadata.CreatedAt;
        card.SampleAudioUrl = metadata.SampleAudioUrl;
        card.PreviewNeedsVoiceLookup = previewNeedsVoiceLookup;
        card.CoverImage = metadata.CoverImage;
        card.HasMetadata = true;
        card.IsLoadingMetadata = false;
        card.MetadataError = null;
        if (resolveCover)
            ResolveCardCover(card);
    }

    private void ResolveCardCover(VoiceSearchItem card)
    {
        var coverImage = card.CoverImage;
        card.CoverUrl = ResolveCoverImageUrl(card.Id, coverImage, 64, url =>
        {
            if (!_isDisposed && card.CoverImage == coverImage && GetVoiceCards().Contains(card))
                card.CoverUrl = url;
        });
    }

}
