using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio.Caching;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Presentation;
using STranslate.Plugin.Tts.FishAudio.Runtime;
using STranslate.Plugin.Tts.FishAudio.Streaming;
using STranslate.Plugin.Tts.FishAudio.View;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using System.IO;
using System.Text.Json;
using System.Windows.Controls;

namespace STranslate.Plugin.Tts.FishAudio.Lifecycle;

internal sealed class PluginInitializationCoordinator : IDisposable
{
    private readonly object _persistenceGate = new();
    private readonly object _stateGate = new();
    private readonly Func<IPluginContext, Settings, SettingsWriteLease, StartupCreditRefreshCycle, SettingsViewModel> _viewModelFactory;
    private readonly Action<long>? _initializationGenerationDeclared;
    private readonly Action? _startupSettingsRevisionPublished;
    private readonly Action<long>? _initializationPublished;
    private readonly VoiceMetadataCache? _voiceMetadataCache;
    private Control? _settingUi;
    private InitializationState? _initializationState;
    private long _initializationGeneration;

    internal PluginInitializationCoordinator(
        Func<IPluginContext, Settings, SettingsWriteLease, StartupCreditRefreshCycle, SettingsViewModel> viewModelFactory,
        Action? startupSettingsRevisionPublished = null,
        Action<long>? initializationGenerationDeclared = null,
        Action<long>? initializationPublished = null,
        VoiceMetadataCache? voiceMetadataCache = null)
    {
        _viewModelFactory = viewModelFactory;
        _startupSettingsRevisionPublished = startupSettingsRevisionPublished;
        _initializationGenerationDeclared = initializationGenerationDeclared;
        _initializationPublished = initializationPublished;
        _voiceMetadataCache = voiceMetadataCache;
    }

    internal long InitializationGeneration
    {
        get
        {
            lock (_stateGate)
                return _initializationGeneration;
        }
    }

    internal Task PendingStartupTask
    {
        get
        {
            lock (_stateGate)
                return _initializationState?.PendingStartupTask ?? Task.CompletedTask;
        }
    }

    internal Control GetSettingUI()
    {
        while (true)
        {
            _ = GetOrCreateSettingsViewModel();
            Control? settingUi;
            lock (_stateGate)
                settingUi = _settingUi;

            if (settingUi is null)
            {
                var candidate = new SettingsView();
                candidate.EnablePageChecks();
                lock (_stateGate)
                {
                    _settingUi ??= candidate;
                    settingUi = _settingUi;
                }
            }

            SynchronizeSettingUiDataContext();
            return settingUi;
        }
    }

    internal SettingsViewModel GetOrCreateSettingsViewModel()
    {
        while (true)
        {
            InitializationState state;
            lock (_stateGate)
            {
                state = GetRequiredInitializationState();
                if (state.ViewModel is not null)
                    return state.ViewModel;
            }

            var viewModel = CreateSettingsViewModel(state);
            var published = false;
            lock (_persistenceGate)
            {
                lock (_stateGate)
                {
                    if (ReferenceEquals(_initializationState, state))
                    {
                        _initializationState = state with { ViewModel = viewModel };
                        published = true;
                    }
                }
            }

            if (!published)
            {
                viewModel.Dispose();
                continue;
            }

            SynchronizeSettingUiDataContext();
            lock (_stateGate)
            {
                if (ReferenceEquals(_initializationState?.ViewModel, viewModel))
                    return viewModel;
            }
        }
    }

    internal void Init(IPluginContext context)
    {
        long generation;
        lock (_stateGate)
            generation = ++_initializationGeneration;

        _initializationGenerationDeclared?.Invoke(generation);

        InitializationState? preparedState = null;
        InitializationState? previousState = null;
        TaskCompletionSource? publicationCompletion = null;
        var published = false;
        try
        {
            lock (_persistenceGate)
            {
                InitializationState? transitionState;
                bool shouldRecreateViewModel;
                lock (_stateGate)
                {
                    if (generation != _initializationGeneration)
                        return;

                    transitionState = _initializationState;
                    shouldRecreateViewModel = transitionState?.ViewModel is not null || _settingUi is not null;
                }

                if (transitionState is not null)
                    SettingsStore.Retire(transitionState.Settings, transitionState.SettingsWriteLease);

                Settings? replacementSettings = null;
                var replacementWriteLease = default(SettingsWriteLease);
                try
                {
                    replacementSettings = SettingsStore.Load(context, out replacementWriteLease);
                    var audioPlayer = context.AudioPlayer;
                    var cancellationTokenSource = new CancellationTokenSource();
                    var cancellationToken = cancellationTokenSource.Token;
                    var startupCreditRefreshCycle = StartupCreditRefreshCycle.Start(context, replacementSettings, cancellationToken);
                    var identity = new object();
                    publicationCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    var metadataRefreshTask = RunStartupRefreshAsync(
                        publicationCompletion.Task,
                        startupCreditRefreshCycle.SelfCompletion,
                        identity,
                        context,
                        replacementSettings,
                        replacementWriteLease,
                        cancellationToken);
                    var pendingStartupTask = Task.WhenAll(metadataRefreshTask, startupCreditRefreshCycle.Completion);
                    preparedState = new InitializationState(
                        identity,
                        generation,
                        SettingsRevision: 0,
                        context,
                        replacementSettings,
                        replacementWriteLease,
                        audioPlayer,
                        ViewModel: null,
                        cancellationTokenSource,
                        startupCreditRefreshCycle,
                        pendingStartupTask);

                    if (shouldRecreateViewModel)
                        preparedState = preparedState with { ViewModel = CreateSettingsViewModel(preparedState) };

                    var settingsCommitted = false;
                    while (true)
                    {
                        var needsViewModel = false;
                        lock (_stateGate)
                        {
                            needsViewModel = preparedState.ViewModel is null
                                && (_initializationState?.ViewModel is not null || _settingUi is not null);
                        }

                        if (needsViewModel)
                        {
                            preparedState = preparedState with { ViewModel = CreateSettingsViewModel(preparedState) };
                            continue;
                        }

                        if (!settingsCommitted)
                        {
                            SettingsStore.Commit(context, replacementSettings, replacementWriteLease);
                            settingsCommitted = true;
                        }

                        lock (_stateGate)
                        {
                            needsViewModel = preparedState.ViewModel is null
                                && (_initializationState?.ViewModel is not null || _settingUi is not null);
                            if (!needsViewModel)
                            {
                                previousState = _initializationState;
                                previousState?.StartupCreditRefreshCycle.Invalidate();
                                _initializationState = preparedState;
                                published = true;
                                break;
                            }
                        }
                    }

                    if (!published)
                    {
                        SettingsStore.Restore(
                            transitionState?.Settings,
                            transitionState?.SettingsWriteLease ?? default,
                            replacementSettings,
                            replacementWriteLease);
                    }
                }
                catch
                {
                    SettingsStore.Restore(
                        transitionState?.Settings,
                        transitionState?.SettingsWriteLease ?? default,
                        replacementSettings,
                        replacementWriteLease);
                    throw;
                }
            }

            if (!published)
            {
                RetireInitializationState(preparedState);
                publicationCompletion?.TrySetCanceled();
                return;
            }

            TextLanguage.WarmUpIfConfigured(preparedState!.Settings);
            _initializationPublished?.Invoke(preparedState.Generation);
            publicationCompletion!.TrySetResult();
            try
            {
                RetireInitializationState(previousState);
            }
            finally
            {
                SynchronizeSettingUiDataContext();
            }
        }
        catch (Exception failure)
        {
            bool unavailable;
            lock (_stateGate)
                unavailable = _initializationState is null && generation == _initializationGeneration;
            HostLog.Write(context, log => log.Log(unavailable ? LogLevel.Critical : LogLevel.Error,
                "Fish Audio initialization generation {Generation} failed, active service unavailable={Unavailable} ({ErrorType})",
                generation, unavailable, failure.GetType().Name));
            if (!published)
            {
                RetireInitializationState(preparedState);
                publicationCompletion?.TrySetCanceled();
            }

            throw;
        }
    }

    internal async Task RecheckAfterSynthesisAsync(OperationSnapshot operation, bool successful)
    {
        var credential = operation.Settings.CredentialIdentity;
        var token = operation.LifetimeToken;
        Settings settings;
        SettingsViewModel? model;
        lock (_stateGate)
        {
            if (token.IsCancellationRequested || _initializationState is not { } state
                || !ReferenceEquals(credential, state.Settings.CredentialIdentity)) return;
            settings = state.Settings;
            model = state.ViewModel;
        }

        try
        {
            if (credential.IsClassic)
            {
                // Reuse the effective grant, including any later wallet denial.
                if (successful && model is not null)
                    await model.RefreshCreditSilentlyAsync(credential).ConfigureAwait(false);
                return;
            }
            var revision = credential.BeginCheck(TimeProvider.System);
            if (revision == 0) return;
            var permissions = await KeyInspection.CheckSilentlyAsync(
                operation.Context, settings, credential, revision, TimeProvider.System, token, InspectionTrigger.AfterSpeech).ConfigureAwait(false);
            if (permissions is null && !credential.IsRejected) return;
            lock (_stateGate)
            {
                if (token.IsCancellationRequested || _initializationState is not { } state
                    || !ReferenceEquals(credential, state.Settings.CredentialIdentity)) return;
                model = state.ViewModel;
            }
            model?.PublishInspection(credential, revision, successful && permissions is not null);
        }
        catch (Exception ex)
        {
            HostLog.Write(operation.Context, log => log.LogWarning("Post-playback check failed: {Type}", ex.GetType().Name));
        }
    }

    internal OperationSnapshot CaptureOperationSnapshot()
    {
        OperationSnapshot snapshot;
        lock (_stateGate)
        {
            var state = GetRequiredInitializationState();
            snapshot = new OperationSnapshot(
                state.Context,
                state.Settings,
                state.ViewModel,
                state.AudioPlayer,
                state.StartupRefreshCancellationTokenSource.Token);
        }
        // Never acquire the settings persistence gate while holding _stateGate.
        // Retirement cancels this captured lifetime if initialization overtakes us.
        return snapshot with { Settings = SettingsStore.CaptureSnapshot(snapshot.Settings) };
    }

    public void Dispose()
    {
        InitializationState? state;
        lock (_persistenceGate)
        {
            lock (_stateGate)
            {
                _initializationGeneration++;
                state = _initializationState;
                state?.StartupCreditRefreshCycle.Invalidate();
                _initializationState = null;
            }

            if (state is not null)
                SettingsStore.Retire(state.Settings, state.SettingsWriteLease);
        }

        try
        {
            RetireInitializationState(state);
        }
        finally
        {
            SynchronizeSettingUiDataContext();
        }
    }

    private SettingsViewModel CreateSettingsViewModel(InitializationState state) =>
        _viewModelFactory(
            state.Context,
            state.Settings,
            state.SettingsWriteLease,
            state.StartupCreditRefreshCycle);

    private async Task RunStartupRefreshAsync(
        Task publicationTask,
        Task selfCompletion,
        object identity,
        IPluginContext context,
        Settings settings,
        SettingsWriteLease settingsWriteLease,
        CancellationToken cancellationToken)
    {
        try
        {
            await publicationTask.WaitAsync(cancellationToken);
            await selfCompletion.WaitAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            await RefreshSelectedVoiceMetadataOnStartupAsync(
                identity,
                context,
                settings,
                settingsWriteLease,
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            HostLog.Write(context, log => log.LogWarning("Fish Audio startup refresh failed ({ErrorType})", ex.GetType().Name));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private sealed record StartupVoiceTarget(string Language, VoiceProfile Source)
    {
        internal VoiceProfile? Current(Settings settings)
        {
            var profile = Language.Length == 0 ? settings.DefaultVoice
                : settings.AutoSelectVoice ? settings.LanguageVoices.GetValueOrDefault(Language) : null;
            return profile is not null && profile.VoiceId == Source.VoiceId
                && ReferenceEquals(profile.CachedVoice?.MetadataIdentity, Source.CachedVoice?.MetadataIdentity)
                ? profile : null;
        }
    }

    private static IEnumerable<StartupVoiceTarget> StartupVoiceTargets(Settings settings)
    {
        // The existing default detail refresh also supplies tags. Only legacy, enabled
        // preset assignments need extra requests, bounded by the fixed preset list.
        if (!string.IsNullOrWhiteSpace(settings.VoiceId) && SettingsValidation.IsValidVoiceIdFormat(settings.VoiceId))
            yield return new("", settings.DefaultVoice);

        if (!settings.UsesLanguagePresets) yield break;
        foreach (var language in VoiceSearchCriteria.PresetLanguages)
            if (settings.LanguageVoices.TryGetValue(language, out var profile)
                && profile.CachedVoice is { NeedsVoiceTag: true }
                && SettingsValidation.IsValidVoiceIdFormat(profile.VoiceId))
                yield return new(language, profile);
    }

    private async Task RefreshSelectedVoiceMetadataOnStartupAsync(
        object identity,
        IPluginContext context,
        Settings settings,
        SettingsWriteLease settingsWriteLease,
        CancellationToken cancellationToken)
    {
        var requested = SettingsStore.CaptureSnapshot(settings);
        if (requested.IsReadOnly) return;
        var requests = StartupVoiceTargets(requested).GroupBy(target => target.Source.VoiceId, StringComparer.Ordinal).ToArray();
        if (requests.Length == 0) return;
        if (!FishAudioRequestPolicy.IsNetworkAvailable())
        {
            HostLog.Write(context, log => log.LogWarning("Startup voice refresh skipped: Network unavailable"));
            return;
        }

        using var favoriteStore = _voiceMetadataCache is null ? null : new FavoriteVoiceStore(context.MetaData?.PluginCacheDirectoryPath, settings);
        void Notify(CredentialIdentity credential)
        {
            if (TryGetCurrentViewModel(identity, out var current)) current?.OnVoiceAccessChanged(credential);
        }

        // Serial requests share one initialization lifetime and never prefetch the
        // favorites list. Recheck each target before starting its own detail lookup.
        foreach (var targets in requests)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var request = new VoiceRequest(settings, Notify);
            bool SameCredential(Settings candidate) => request.IsCurrent
                && ReferenceEquals(request.Identity, requested.CredentialIdentity)
                && ReferenceEquals(candidate.CredentialIdentity, request.Identity) && candidate.VoiceApiKey == request.ApiKey;

            var current = SettingsStore.CaptureSnapshot(settings);
            if (!SameCredential(current)) return;
            if (!targets.Any(target => target.Current(current) is not null)) continue;

            var voiceId = targets.Key;
            var membership = ReadFavoriteMembership(favoriteStore, voiceId);
            try
            {
                long CurrentObservation() =>
                    _voiceMetadataCache is { } cacheIndex && cacheIndex.TryGetObservation(voiceId, out _, out var observation,
                        request.Scope, includeExpired: true) ? observation.Sequence : 0;
                var previous = CurrentObservation();
                var indexed = voiceId != requested.VoiceId && _voiceMetadataCache is { } index
                    && index.TryGet(voiceId, out var hit, request.Scope) && hit.VoiceTagChecked ? hit : null;
                var model = indexed is null
                    ? await request.ExecuteAsync(key =>
                    {
                        previous = CurrentObservation();
                        return FishAudioApi.GetModelAsync(context, key, voiceId, cancellationToken);
                    }, new OperationLog(context, AudioOperation.Lookup), cancellationToken)
                    : null;
                cancellationToken.ThrowIfCancellationRequested();
                if (CurrentObservation() != previous) continue;
                if (indexed is null && (model is null || !VoiceDiscoveryCoordinator.MatchesRequestedVoice(model, voiceId)
                    || string.IsNullOrEmpty(model.Id) && string.IsNullOrEmpty(model.Title)))
                    continue;
                var observed = indexed?.ToCachedVoice() ?? SettingsViewModel.CreateCachedVoiceInfo(model!);

                if (!SameCredential(SettingsStore.CaptureSnapshot(settings))
                    || !TryReserveCurrentSettingsRevision(identity, settings, settingsWriteLease, out var settingsRevision))
                    return;

                _startupSettingsRevisionPublished?.Invoke();
                var committed = new Dictionary<string, CachedVoiceInfo>(StringComparer.Ordinal);
                if (!TrySaveStartupSettings(identity, settingsRevision, context, settings, settingsWriteLease, candidate =>
                {
                    if (cancellationToken.IsCancellationRequested || !SameCredential(candidate)
                        || CurrentObservation() != previous)
                        return false;
                    foreach (var target in targets)
                    {
                        if (target.Current(candidate) is not { } profile) continue;
                        if (target.Language.Length == 0 && !string.IsNullOrEmpty(observed.Title))
                            profile.CachedVoice = observed;
                        else if (profile.CachedVoice is { } existing)
                            existing.ObserveVoiceTag(observed.VoiceTag);
                        else
                            continue;
                        committed.Add(target.Language, profile.CachedVoice);
                    }
                    return committed.Count != 0;
                }))
                    continue;

                if (_voiceMetadataCache is { } cache && model is not null && model.Id == voiceId)
                {
                    // A new selection, account or index observation can win after the host save.
                    lock (_persistenceGate)
                    {
                        SettingsStore.TryExecuteWithWriteLease(settings, settingsWriteLease, () =>
                        {
                            if (cancellationToken.IsCancellationRequested
                                || !IsCurrentSettingsRevision(identity, settingsRevision, settings, settingsWriteLease))
                                return;
                            var latest = SettingsStore.CaptureSnapshot(settings);
                            if (!SameCredential(latest) || CurrentObservation() != previous
                                || !committed.Any(pair => IsPublished(latest, pair.Key, pair.Value)))
                                return;

                            var metadata = VoiceMetadata.FromModel(model);
                            var observation = cache.Put(metadata, request.Scope, notify: false);
                            if (membership is not null)
                                UpdateFavoriteSnapshot(favoriteStore!, metadata, membership, observation);
                        });
                    }
                }

                if (TryGetCurrentViewModel(identity, out var viewModel) && viewModel is not null)
                    foreach (var (language, cached) in committed)
                        viewModel.ApplyRefreshedCachedVoice(voiceId, cached, request.ApiKey, requested.CredentialIdentity, language);

                bool IsPublished(Settings latest, string language, CachedVoiceInfo cached)
                {
                    var profile = language.Length == 0 ? latest.DefaultVoice : latest.LanguageVoices.GetValueOrDefault(language);
                    return profile is not null && profile.VoiceId == voiceId && ReferenceEquals(profile.CachedVoice?.MetadataIdentity, cached.MetadataIdentity);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                HostLog.Write(context, log => log.LogWarning("Startup voice refresh failed ({ErrorType})", ex.GetType().Name));
            }
        }
    }

    private static object? ReadFavoriteMembership(FavoriteVoiceStore? store, string voiceId)
    {
        try
        {
            return store?.ReadState(includeMetadata: false).Memberships.GetValueOrDefault(voiceId);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static void UpdateFavoriteSnapshot(FavoriteVoiceStore store, VoiceMetadata metadata, object membership,
        VoiceMetadataObservation observation)
    {
        try
        {
            var snapshot = SettingsViewModel.CreateFavoriteSnapshot(metadata, observation.ObservedAtUtc);
            if (snapshot is not null || metadata.IsKnownNonPublic)
                store.UpdateSnapshots([new(metadata.VoiceId, membership, snapshot, observation.Sequence)]);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            // Favorite persistence is optional during selected-voice startup refresh.
        }
    }

    private InitializationState GetRequiredInitializationState() =>
        _initializationState
        ?? throw new InvalidOperationException("The Fish Audio plugin has not been initialized.");

    private bool TryGetCurrentViewModel(object identity, out SettingsViewModel? viewModel)
    {
        lock (_stateGate)
        {
            if (!ReferenceEquals(_initializationState?.Identity, identity))
            {
                viewModel = null;
                return false;
            }

            viewModel = _initializationState.ViewModel;
            return true;
        }
    }

    private bool TryReserveCurrentSettingsRevision(
        object identity,
        Settings settings,
        SettingsWriteLease settingsWriteLease,
        out long settingsRevision)
    {
        var isCurrent = false;
        var localSettingsRevision = 0L;
        var leaseIsActive = SettingsStore.TryUpdate(
            settings,
            settingsWriteLease,
            () =>
            {
                lock (_stateGate)
                {
                    var state = _initializationState;
                    if (!ReferenceEquals(state?.Identity, identity)
                        || !ReferenceEquals(state.Settings, settings)
                        || state.SettingsWriteLease != settingsWriteLease)
                    {
                        return;
                    }

                    isCurrent = true;
                    localSettingsRevision = state.SettingsRevision + 1;
                    _initializationState = state with { SettingsRevision = localSettingsRevision };
                }
            });

        settingsRevision = localSettingsRevision;
        return leaseIsActive && isCurrent;
    }

    private bool IsCurrentSettingsRevision(object identity, long settingsRevision, Settings settings, SettingsWriteLease settingsWriteLease)
    {
        lock (_stateGate)
        {
            return _initializationState is { } state
                && ReferenceEquals(state.Identity, identity)
                && ReferenceEquals(state.Settings, settings)
                && state.SettingsWriteLease == settingsWriteLease
                && state.SettingsRevision == settingsRevision;
        }
    }

    private bool TrySaveStartupSettings(
        object identity,
        long settingsRevision,
        IPluginContext context,
        Settings settings,
        SettingsWriteLease settingsWriteLease,
        Func<Settings, bool> update)
    {
        lock (_persistenceGate)
        {
            if (!IsCurrentSettingsRevision(identity, settingsRevision, settings, settingsWriteLease))
                return false;

            try
            {
                var saved = SettingsStore.TryUpdateAndSave(
                    context,
                    settings,
                    settingsWriteLease,
                    update);
                if (saved)
                    RotateCurrentSettingsPublicationCredential(identity, settingsRevision, settings, settingsWriteLease);
                else
                    RollBackCurrentSettingsRevision(identity, settingsRevision, settings, settingsWriteLease);

                return saved;
            }
            catch
            {
                RollBackCurrentSettingsRevision(identity, settingsRevision, settings, settingsWriteLease);
                throw;
            }
        }
    }

    private void RotateCurrentSettingsPublicationCredential(
        object identity,
        long settingsRevision,
        Settings settings,
        SettingsWriteLease settingsWriteLease)
    {
        lock (_stateGate)
        {
            var state = _initializationState;
            if (ReferenceEquals(state?.Identity, identity)
                && ReferenceEquals(state.Settings, settings)
                && state.SettingsWriteLease == settingsWriteLease
                && state.SettingsRevision == settingsRevision)
            {
                _initializationState = state with { };
            }
        }
    }

    private void RollBackCurrentSettingsRevision(
        object identity,
        long settingsRevision,
        Settings settings,
        SettingsWriteLease settingsWriteLease)
    {
        lock (_stateGate)
        {
            var state = _initializationState;
            if (ReferenceEquals(state?.Identity, identity)
                && ReferenceEquals(state.Settings, settings)
                && state.SettingsWriteLease == settingsWriteLease
                && state.SettingsRevision == settingsRevision)
            {
                _initializationState = state with { SettingsRevision = settingsRevision - 1 };
            }
        }
    }

    private void SynchronizeSettingUiDataContext()
    {
        while (true)
        {
            Control? settingUi;
            object? identity;
            SettingsViewModel? viewModel;
            lock (_stateGate)
            {
                settingUi = _settingUi;
                if (settingUi is null)
                    return;

                identity = _initializationState?.Identity;
                viewModel = _initializationState?.ViewModel;
            }

            settingUi.DataContext = viewModel;

            lock (_stateGate)
            {
                if (ReferenceEquals(_settingUi, settingUi)
                    && ReferenceEquals(_initializationState?.Identity, identity)
                    && ReferenceEquals(_initializationState?.ViewModel, viewModel))
                {
                    return;
                }
            }
        }
    }

    private static void RetireInitializationState(InitializationState? state)
    {
        if (state is null)
            return;

        try
        {
            state.ViewModel?.Dispose();
        }
        finally
        {
            try
            {
                state.StartupRefreshCancellationTokenSource.Cancel();
            }
            finally
            {
                _ = state.PendingStartupTask.ContinueWith(
                    _ => state.StartupRefreshCancellationTokenSource.Dispose(),
                    TaskScheduler.Default);
            }
        }
    }

    internal sealed record OperationSnapshot(
        IPluginContext Context,
        Settings Settings,
        SettingsViewModel? ViewModel,
        IAudioPlayer AudioPlayer,
        CancellationToken LifetimeToken);

    private sealed record InitializationState(
        object Identity,
        long Generation,
        long SettingsRevision,
        IPluginContext Context,
        Settings Settings,
        SettingsWriteLease SettingsWriteLease,
        IAudioPlayer AudioPlayer,
        SettingsViewModel? ViewModel,
        CancellationTokenSource StartupRefreshCancellationTokenSource,
        StartupCreditRefreshCycle StartupCreditRefreshCycle,
        Task PendingStartupTask);
}
