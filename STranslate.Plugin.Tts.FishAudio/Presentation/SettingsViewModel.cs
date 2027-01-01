using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.Caching;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Model;
using STranslate.Plugin.Tts.FishAudio.Presentation;
using STranslate.Plugin.Tts.FishAudio.Runtime;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Windows;

namespace STranslate.Plugin.Tts.FishAudio.ViewModel;

public partial class SettingsViewModel : ObservableObject, IDisposable
{
    internal const string PreviewUnavailableKey = PreviewRefreshCoordinator.PreviewUnavailableKey;
    internal const string PreviewPlaybackFailedKey = "STranslate_Plugin_Tts_FishAudio_Preview_PlaybackFailed";
    internal const string PreviewRefreshFailedKey = PreviewRefreshCoordinator.PreviewRefreshFailedKey;

    private readonly IPluginContext _context;
    private readonly Settings _settings;
    private readonly SettingsWriteLease? _settingsWriteLease;
    private readonly PreviewPlaybackController _previewPlayback;
    private readonly PreviewRefreshCoordinator _previewRefreshCoordinator;
    private readonly CoverImageCacheDisplayManager _coverImageCacheDisplay;
    private readonly CreditRefreshCoordinator _creditRefreshCoordinator;
    private readonly VoiceDiscoveryCoordinator _voiceDiscoveryCoordinator;
    private readonly Action<string> _copyVoiceIdToClipboard;
    private readonly Func<string> _readClipboard;

    private const int ClearCoverImageCacheTimeoutSeconds = 10;
    private static readonly TimeSpan CoverImageDownloadTimeout = TimeSpan.FromSeconds(10);

    internal static Action<Action>? UiThreadInvokerOverride { get; set; }

    // ── API ──

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearApiKeyCommand))]
    [NotifyCanExecuteChangedFor(nameof(ValidateApiKeyCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshCreditCommand))]
    public partial string ApiKey { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PasteApiKeyCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearApiKeyCommand))]
    [NotifyPropertyChangedFor(nameof(IsApiKeyInputEnabled))]
    public partial bool IsApiKeyInputLocked { get; set; }

    public bool IsApiKeyInputEnabled => !IsApiKeyInputLocked;

    // ── 账户信息 ──

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ValidateApiKeyCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshCreditCommand))]
    public partial bool IsLoadingCredit { get; set; }

    [ObservableProperty]
    public partial string UserCredit { get; set; }

    [ObservableProperty]
    public partial bool IsApiKeyVerified { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCreditCommand))]
    public partial bool IsBillingRestricted { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMissingPermissions), nameof(HasMultipleMissingPermissions))]
    public partial bool NeedsBillingPermission { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMissingPermissions), nameof(HasMultipleMissingPermissions))]
    public partial bool NeedsVoicePermission { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCreditCommand))]
    [NotifyPropertyChangedFor(nameof(HasMissingPermissions), nameof(HasMultipleMissingPermissions))]
    public partial bool IsSpeechRestricted { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCreditCommand))]
    [NotifyPropertyChangedFor(nameof(HasMissingPermissions), nameof(HasMultipleMissingPermissions))]
    public partial bool IsKeyRejected { get; private set; }

    public bool HasMissingPermissions => !IsKeyRejected && (IsSpeechRestricted || NeedsBillingPermission || NeedsVoicePermission);

    public bool HasMultipleMissingPermissions => !IsKeyRejected && (IsSpeechRestricted && NeedsBillingPermission
        || NeedsVoicePermission && (IsSpeechRestricted || NeedsBillingPermission));

    private bool _anonymousVoiceAccess;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValidatingApiKey))]
    [NotifyPropertyChangedFor(nameof(ShowValidationSuccess))]
    [NotifyPropertyChangedFor(nameof(IsValidationRejected))]
    [NotifyPropertyChangedFor(nameof(IsValidationUnverified))]
    [NotifyPropertyChangedFor(nameof(HasValidationError))]
    internal partial ValidationFeedback ValidationStatus { get; private set; }

    public bool IsValidatingApiKey => ValidationStatus == ValidationFeedback.Checking;
    public bool ShowValidationSuccess => ValidationStatus == ValidationFeedback.Success;
    public bool IsValidationRejected => ValidationStatus == ValidationFeedback.Rejected;
    public bool IsValidationUnverified => ValidationStatus == ValidationFeedback.Unverified;
    public bool HasValidationError => IsValidationRejected || IsValidationUnverified;

    // ── 声音选择 ──

    [ObservableProperty]
    public partial string VoiceId { get; set; }

    public string SelectedModel
    {
        get => _settings.SelectedModel;
        set => SelectSynthesisModel(value);
    }

    public string? SelectedAvailableModel
    {
        get => FishAudioModelPolicy.IsSupported(SelectedModel) ? SelectedModel : null;
        set
        {
            if (value is not null)
                SelectSynthesisModel(value);
        }
    }

    // ── 已选声音展示 ──

    [ObservableProperty]
    public partial string? CachedVoiceId { get; set; }

    [ObservableProperty]
    public partial string? CachedVoiceTitle { get; set; }

    [ObservableProperty]
    public partial string? CachedVoiceDescription { get; set; }

    [ObservableProperty]
    public partial string? CachedVoiceCoverUrl { get; set; }

    [ObservableProperty]
    public partial string? CachedVoiceAuthor { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CachedVoiceHasPreviewSample))]
    public partial string? CachedVoiceSampleUrl { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CachedVoiceHasPreviewSample))]
    public partial bool CachedVoicePreviewNeedsVoiceLookup { get; set; }

    public bool CachedVoiceHasPreviewSample =>
        CachedVoicePreviewNeedsVoiceLookup || !string.IsNullOrEmpty(CachedVoiceSampleUrl);

    [ObservableProperty]
    public partial int CachedVoiceTaskCount { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<string> CachedVoiceLanguages { get; set; } = Array.Empty<string>();

    [ObservableProperty]
    public partial string? CachedVoiceTag { get; set; }

    [ObservableProperty]
    public partial DateTimeOffset? CachedVoiceCreatedAt { get; set; }

    // ── 韵律 ──

    [ObservableProperty]
    public partial double Speed { get; set; }

    private double _volume;
    public double Volume
    {
        get => _volume;
        set
        {
            // Canonicalize before SetProperty's equality check and auto-save;
            // WPF may publish its uncoerced value through a two-way binding.
            var canonical = value is > -.005 and < .005
                && SettingsNormalizer.RoundToPrecision((decimal)value, 2) == 0d ? 0d : value;
            SetProperty(ref _volume, canonical);
        }
    }

    [ObservableProperty]
    public partial bool NormalizeLoudness { get; set; }

    public bool IsNormalizeLoudnessEnabled => FishAudioModelPolicy.SupportsNormalizeLoudness(SelectedModel);

    // ── 音频输出 ──

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMp3BitrateEnabled))]
    [NotifyPropertyChangedFor(nameof(IsOpusBitrateEnabled))]
    public partial string AudioFormat { get; set; }

    public bool IsMp3BitrateEnabled => string.Equals(AudioFormat, "mp3", StringComparison.Ordinal);

    [ObservableProperty]
    public partial int Mp3Bitrate { get; set; }

    public bool IsOpusBitrateEnabled => string.Equals(AudioFormat, "opus", StringComparison.Ordinal);

    [ObservableProperty]
    public partial int OpusBitrate { get; set; }

    // ── 生成参数 ──

    [ObservableProperty]
    public partial double Temperature { get; set; }

    [ObservableProperty]
    public partial double TopP { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EffectiveLatency))]
    public partial string SelectedLatency { get; set; }

    public string EffectiveLatency
    {
        get => SelectedLatency;
        set
        {
            if (value != EffectiveLatency && EffectiveLatencies.Contains(value, StringComparer.Ordinal))
                SelectedLatency = value;
        }
    }

    public bool IsSamplingConfigurable => FishAudioModelPolicy.SupportsSamplingControls(SelectedModel);

    [ObservableProperty]
    public partial bool Normalize { get; set; }

    [ObservableProperty]
    public partial bool ConditionOnPreviousChunks { get; set; }

    // ── 声音搜索 ──

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearSearchQueryCommand))]
    [NotifyPropertyChangedFor(nameof(HasUnsubmittedSearch))]
    public partial string SearchQuery { get; set; }

    public IReadOnlyList<string> SearchLanguages { get; private set; } = Array.AsReadOnly(Array.Empty<string>());
    public string SearchSort { get; private set; } = "score";
    public string? SearchTag { get; private set; }
    public bool HasSearchAdjustments => SearchLanguages.Count != 0 || SearchSort != "score" || SearchTag is not null;

    public bool HasUnsubmittedSearch => _voiceDiscoveryCoordinator.HasUnsubmittedSearch;

    internal void EditSearchOptions(IEnumerable<string>? languages, string sort, string? tag = null) =>
        _voiceDiscoveryCoordinator.EditSearchOptions(languages, sort, tag);

    private void ApplySearchOptions(VoiceSearchOptions options)
    {
        SearchLanguages = options.Languages;
        SearchSort = options.SortParameter;
        SearchTag = options.Tag;
        OnPropertyChanged(nameof(SearchLanguages));
        OnPropertyChanged(nameof(SearchSort));
        OnPropertyChanged(nameof(SearchTag));
        OnPropertyChanged(nameof(HasSearchAdjustments));
        OnPropertyChanged(nameof(HasUnsubmittedSearch));
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SearchVoicesCommand))]
    public partial bool IsSearching { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSearchMode))]
    [NotifyPropertyChangedFor(nameof(IsByIdMode))]
    [NotifyPropertyChangedFor(nameof(IsFavoritesMode))]
    public partial VoiceBrowseMode BrowseMode { get; set; }

    public bool IsSearchMode => BrowseMode == VoiceBrowseMode.Search;
    public bool IsByIdMode => BrowseMode == VoiceBrowseMode.ById;
    public bool IsFavoritesMode => BrowseMode == VoiceBrowseMode.Favorites;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnsubmittedSearch))]
    [NotifyPropertyChangedFor(nameof(DisplayedSearchCount))]
    public partial List<VoiceSearchItem> SearchResults { get; set; }

    public int DisplayedSearchCount => _voiceDiscoveryCoordinator.DisplayedSearchCount ?? SearchResultCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPrevPage))]
    [NotifyPropertyChangedFor(nameof(ShowNextPage))]
    public partial int SearchPage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNextPage))]
    [NotifyPropertyChangedFor(nameof(ShowPagination))]
    public partial int SearchTotalPages { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayedSearchCount))]
    public partial int SearchResultCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNextPage))]
    [NotifyPropertyChangedFor(nameof(ShowPagination))]
    public partial bool SearchHasNextPage { get; set; }

    [ObservableProperty]
    public partial string SearchResultCountText { get; set; } = "?";

    [ObservableProperty]
    public partial string SearchPageLimitText { get; set; } = "?";

    [ObservableProperty]
    public partial bool SearchHasUncertainExtent { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPagination))]
    public partial bool HasSearched { get; set; }

    public bool ShowPrevPage => SearchPage > 1;
    public bool ShowNextPage => SearchHasNextPage;
    public bool ShowPagination => HasSearched && (SearchPage > 1 || SearchHasNextPage || SearchTotalPages > 1);

    // ── 通过 ID 选择 ──

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearVoiceIdInputCommand))]
    public partial string VoiceIdInput { get; set; }

    [ObservableProperty]
    public partial string? VoiceIdError { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SubmitVoiceIdCommand))]
    public partial bool IsSubmittingVoiceId { get; set; }

    // ── 试听 ──

    [ObservableProperty]
    public partial string? PreviewingVoiceId { get; set; }

    [ObservableProperty]
    public partial double PreviewProgress { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDisplayVoicePreviewActive))]
    public partial bool IsDisplayVoicePreviewing { get; set; }

    [ObservableProperty]
    public partial string? PreparingPreviewVoiceId { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDisplayVoicePreviewActive))]
    public partial bool IsDisplayVoicePreparing { get; set; }

    public bool IsDisplayVoicePreviewActive => IsDisplayVoicePreparing || IsDisplayVoicePreviewing;

    private readonly List<VoiceSearchItem> _previewStateItems = [];
    private bool _isDisposed;
    private bool _suppressSettingsSave;

    // ── 分页输入 ──

    [ObservableProperty]
    public partial string PageInput { get; set; }

    public int SearchPageInputMaximum => _voiceDiscoveryCoordinator.PageInputMaximum;

    // ── 缓存 ──

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearCoverImageCacheCommand))]
    public partial bool IsClearingCoverImageCache { get; set; }

    [ObservableProperty]
    public partial string CoverImageCacheSizeText { get; set; }

    // ── 静态选项 ──

    public IReadOnlyList<string> Models => FishAudioModelPolicy.AvailableModels;
    public IReadOnlyList<string> EffectiveLatencies => SettingsNormalizer.Latencies;
    public static IReadOnlyList<int> OpusBitrates { get; } = SettingsNormalizer.OpusBitrates;
    public static IReadOnlyList<int> Mp3Bitrates { get; } = SettingsNormalizer.Mp3Bitrates;
    public static IReadOnlyList<string> AudioFormats { get; } = SettingsNormalizer.AudioFormats;

    public SettingsViewModel(
        IPluginContext context,
        Settings settings,
        DateTimeOffset? nowUtc = null)
        : this(context, settings, null, null, nowUtc, null)
    {
    }

    internal SettingsViewModel(
        IPluginContext context,
        Settings settings,
        Func<Task>? clearCoverImageCacheAsync,
        TimeSpan? clearCoverImageCacheTimeout,
        DateTimeOffset? nowUtc = null,
        Func<IPreviewAudioPlayer>? previewAudioPlayerFactory = null,
        StartupCreditRefreshCycle? startupCreditRefreshCycle = null,
        SettingsWriteLease? settingsWriteLease = null,
        VoiceMetadataCache? voiceMetadataCache = null,
        Action<string>? copyVoiceIdToClipboard = null,
        TimeProvider? discoveryTimeProvider = null,
        TimeProvider? creditTimeProvider = null,
        bool enableGuide = false,
        Func<string>? readClipboard = null)
    {
        _context = context;
        _settings = settings;
        _settingsWriteLease = settingsWriteLease;
        _copyVoiceIdToClipboard = copyVoiceIdToClipboard ?? Clipboard.SetText;
        _readClipboard = readClipboard ?? Clipboard.GetText;
        _voiceMetadataCache = voiceMetadataCache ?? new VoiceMetadataCache();
        _favoriteStore = new FavoriteVoiceStore(context.MetaData?.PluginCacheDirectoryPath, settings, SaveFavoriteIds);
        _creditRefreshCoordinator = new CreditRefreshCoordinator(
            context,
            settings,
            value => IsApiKeyInputLocked = value,
            value => IsLoadingCredit = value,
            value => UserCredit = value,
            RunOnUiThread,
            () => _isDisposed,
            value => IsApiKeyVerified = value,
            value => IsBillingRestricted = value,
            value => ValidationStatus = value,
            creditTimeProvider, ApplyKeyPermissions);
        _previewPlayback = new PreviewPlaybackController(
            HostLog.Get(context),
            ApplyPreviewPlaybackState,
            HandlePreviewPlaybackFailed,
            previewAudioPlayerFactory,
            runOnUiThread: RunOnUiThread);
        _coverImageCacheDisplay = new CoverImageCacheDisplayManager(
            context,
            DownloadCoverImageAsync,
            clearCoverImageCacheAsync,
            clearCoverImageCacheTimeout ?? TimeSpan.FromSeconds(ClearCoverImageCacheTimeoutSeconds),
            RunOnUiThread);
        _voiceDiscoveryCoordinator = new VoiceDiscoveryCoordinator(
            context: context,
            getSearchQuery: () => SearchQuery,
            getPageInput: () => PageInput,
            getVoiceIdInput: () => VoiceIdInput,
            setSearching: value => IsSearching = value,
            setSearchPagination: ApplySearchPagination,
            setPageInput: value => PageInput = value,
            setHasSearched: value => HasSearched = value,
            setSearchResults: value => SearchResults = value,
            resolveCoverImageUrl: ResolveCoverImageUrl,
            syncPreviewStateToResults: SyncPreviewStateToResults,
            setVoiceIdWithoutSaving: SetVoiceIdWithoutSaving,
            persistSelectedVoice: SaveSelectedVoice,
            applyCachedVoice: ApplyCachedVoice,
            setVoiceIdError: value => VoiceIdError = value,
            setSubmittingVoiceId: value => IsSubmittingVoiceId = value,
            isFacadeDisposed: () => _isDisposed,
            setByIdResult: item => ByIdResults = item is null ? [] : [item],
            metadataCache: _voiceMetadataCache, captureRequest: CaptureVoiceRequest,
            timeProvider: discoveryTimeProvider, runOnUiThread: RunOnUiThread,
            setDraftOptions: ApplySearchOptions);
        _previewRefreshCoordinator = new PreviewRefreshCoordinator(
            context: context,
            getCachedVoiceId: () => CachedVoiceId,
            getCachedVoiceSampleUrl: () => CachedVoiceSampleUrl,
            getCachedVoicePreviewNeedsVoiceLookup: () => CachedVoicePreviewNeedsVoiceLookup,
            getVoiceId: () => VoiceId,
            getSettingsVoiceId: () => EditedVoiceProfile(_settings)?.VoiceId ?? "",
            getProfileLanguage: () => VoiceProfileLanguage,
            getSearchResults: GetVoiceCards,
            getPreviewingVoiceId: () => _previewPlayback.PreviewingVoiceId,
            stopPreview: _previewPlayback.Stop,
            togglePreview: _previewPlayback.Toggle,
            updateSettingsAndSave: update => UpdateSettingsAndSave(update),
            applyCachedVoice: ApplyCachedVoice,
            resolveCoverImageUrl: ResolveCoverImageUrl,
            isFacadeDisposed: () => _isDisposed,
            applyPreparingState: ApplyPreviewPreparingState,
            runOnUiThread: RunOnUiThread,
            metadataCache: _voiceMetadataCache, captureRequest: CaptureVoiceRequest);

        ApiKey = settings.ApiKey;
        VoiceId = settings.VoiceId;
        Speed = settings.Speed;
        Volume = settings.Volume;
        NormalizeLoudness = settings.NormalizeLoudness;
        Temperature = settings.Temperature;
        TopP = settings.TopP;
        SelectedLatency = settings.Latency;
        Normalize = settings.Normalize;
        AudioFormat = settings.AudioFormat;
        Mp3Bitrate = settings.Mp3Bitrate;
        OpusBitrate = settings.OpusBitrate;
        ConditionOnPreviousChunks = settings.ConditionOnPreviousChunks;

        NeedsVoicePermission = settings.CredentialIdentity.IsModelAccessDenied;
        UserCredit = "";
        SearchQuery = "";
        SearchResults = [];
        SearchPage = 1;
        PageInput = "1";
        VoiceIdInput = "";
        BrowseMode = VoiceBrowseMode.Search;
        ReloadFavorites();
        CoverImageCacheSizeText = _coverImageCacheDisplay.GetFormattedCacheSize();

        ApplyCachedVoice(settings.CachedVoice);

        PropertyChanged += OnPropertyChanged;
        SubscribeToVoiceMetadataUpdates();
        if (enableGuide)
            InitializeGuide();
        if (startupCreditRefreshCycle is not null)
            AttachStartupCreditRefresh(startupCreditRefreshCycle);
    }

    // ── API Key ──

    private bool CanClearApiKey => !_isDisposed && !IsApiKeyInputLocked && !string.IsNullOrEmpty(ApiKey);
    private bool CanClearSearchQuery => !_isDisposed && !string.IsNullOrEmpty(SearchQuery);
    private bool CanClearVoiceIdInput => !_isDisposed && !string.IsNullOrEmpty(VoiceIdInput);

    [RelayCommand(CanExecute = nameof(CanClearApiKey))]
    private void ClearApiKey()
    {
        if (CanClearApiKey) ApiKey = string.Empty;
    }

    [RelayCommand(CanExecute = nameof(CanClearSearchQuery))]
    private void ClearSearchQuery()
    {
        if (CanClearSearchQuery) SearchQuery = string.Empty;
    }

    [RelayCommand(CanExecute = nameof(CanClearVoiceIdInput))]
    private void ClearVoiceIdInput()
    {
        if (CanClearVoiceIdInput) VoiceIdInput = string.Empty;
    }

    private bool CanPasteApiKey => !_isDisposed && !IsApiKeyInputLocked;

    private string ReadClipboard()
    {
        if (_isDisposed) return "";
        try { return _readClipboard(); }
        catch (Exception failure)
        {
            new OperationLog(_context, AudioOperation.Clipboard).Failed(failure);
            if (!_isDisposed)
                _context.Snackbar.ShowError(_context.GetTranslation("STranslate_Plugin_Tts_FishAudio_Clipboard_ReadFailed"));
            return "";
        }
    }

    [RelayCommand(CanExecute = nameof(CanPasteApiKey))]
    private void PasteApiKey()
    {
        if (!CanPasteApiKey) return;
        var text = ReadClipboard().Trim();
        if (CanPasteApiKey && text.Length != 0) ApiKey = text;
    }

    [RelayCommand]
    private void PasteVoiceId()
    {
        var text = ReadClipboard();
        if (!_isDisposed && SettingsValidation.IsValidVoiceIdPaste(text))
            VoiceIdInput = text;
    }

    private bool CanCopyVoiceId(string? voiceId) => !_isDisposed && SettingsValidation.IsValidVoiceIdFormat(voiceId ?? "");

    [RelayCommand(CanExecute = nameof(CanCopyVoiceId))]
    private void CopyVoiceId(string? voiceId)
    {
        if (!CanCopyVoiceId(voiceId)) return;
        try
        {
            _copyVoiceIdToClipboard(voiceId!);
            _context.Snackbar.ShowSuccess(_context.GetTranslation("STranslate_Plugin_Tts_FishAudio_CopyVoiceId_Success"));
        }
        catch (Exception exception)
        {
            new OperationLog(_context, AudioOperation.Clipboard).Failed(exception);
            _context.Snackbar.ShowError(_context.GetTranslation("STranslate_Plugin_Tts_FishAudio_CopyVoiceId_Failed"));
        }
    }

    // ── 账户命令 ──

    private VoiceRequest CaptureVoiceRequest() => new(_settings, OnVoiceAccessChanged);

    internal void OnVoiceAccessChanged(CredentialIdentity credential)
    {
        RunOnUiThread(() =>
        {
            if (_isDisposed || !ReferenceEquals(credential, _settings.CredentialIdentity)
                || !credential.UsesAnonymousVoices) return;
            // The operation discovering this denial still owns its retry. Its
            // peers recheck their own route before publishing any metadata.
            _anonymousVoiceAccess = true;
            if (credential.IsRejected) _creditRefreshCoordinator.OnVoiceAuthenticationRejected(credential);
            else NeedsVoicePermission = credential.IsModelAccessDenied;
        });
    }

    private void ApplyKeyPermissions(KeyPermissions? permissions)
    {
        var credential = _settings.CredentialIdentity;
        IsKeyRejected = credential.IsRejected;
        NeedsBillingPermission = !IsKeyRejected && credential.IsBillingRestricted && !credential.WalletAuthenticationFailed;
        NeedsVoicePermission = credential.IsModelAccessDenied;
        IsSpeechRestricted = !IsKeyRejected && permissions is { CanSynthesize: false };

        var anonymous = credential.UsesAnonymousVoices;
        if (_anonymousVoiceAccess == anonymous) return;
        _anonymousVoiceAccess = anonymous;
        InvalidateVoiceCredentials();
    }

    private void InvalidateVoiceCredentials()
    {
        SubscribeToVoiceMetadataUpdates();
        _voiceDiscoveryCoordinator.InvalidateCredentials();
        _previewRefreshCoordinator.CancelDisplayPreviewOperation();
        CancelFavoritePageLoad();
    }

    private bool CanQueryBalance => CanRefreshCredit && !IsKeyRejected && !IsBillingRestricted && !IsSpeechRestricted;

    private bool CanRefreshCredit => !_isDisposed && !IsLoadingCredit && !string.IsNullOrWhiteSpace(ApiKey);

    [RelayCommand(CanExecute = nameof(CanRefreshCredit))]
    private Task ValidateApiKeyAsync() => _creditRefreshCoordinator.ValidateApiKeyAsync();

    [RelayCommand(CanExecute = nameof(CanQueryBalance))]
    private Task RefreshCreditAsync() => _creditRefreshCoordinator.RefreshCreditAsync();

    internal Task CheckOnOpenAsync() => _creditRefreshCoordinator.CheckOnOpenAsync();

    internal void PublishInspection(CredentialIdentity credential, long revision, bool refreshBalance) =>
        _creditRefreshCoordinator.PublishInspection(credential, revision, refreshBalance);

    internal Task RefreshCreditSilentlyAsync(CredentialIdentity? expected = null) => _creditRefreshCoordinator.RefreshCreditSilentlyAsync(expected);

    internal void BeginApiKeyOperation()
    {
        _creditRefreshCoordinator.BeginApiKeyOperation();
    }

    internal void EndApiKeyOperation()
    {
        _creditRefreshCoordinator.EndApiKeyOperation();
    }

    internal void AttachStartupCreditRefresh(StartupCreditRefreshCycle startupCreditRefreshCycle)
    {
        _creditRefreshCoordinator.AttachStartupCreditRefresh(startupCreditRefreshCycle);
    }

    // ── 选择模式切换 ──

    internal static CachedVoiceInfo CreateCachedVoiceInfo(ModelEntity model) =>
        VoiceDiscoveryCoordinator.CreateCachedVoiceInfo(model);

    internal static bool TryApplyRefreshedCachedVoice(
        Settings settings,
        string expectedVoiceId,
        CachedVoiceInfo cached) =>
        PreviewRefreshCoordinator.TryApplyRefreshedCachedVoice(settings, expectedVoiceId, cached);

    internal void ApplyRefreshedCachedVoice(string expectedVoiceId, CachedVoiceInfo cached, string? expectedApiKey = null,
        object? expectedCredentialIdentity = null, string? publishedLanguage = null)
    {
        string apiKey;
        object credentialIdentity;
        lock (_settings)
        {
            apiKey = expectedApiKey ?? _settings.VoiceApiKey;
            credentialIdentity = expectedCredentialIdentity ?? _settings.CredentialIdentity;
        }
        RunOnUiThread(() =>
        {
            var language = publishedLanguage ?? "";
            lock (_settings)
            {
                if (_isDisposed || !ReferenceEquals(_settings.CredentialIdentity, credentialIdentity)
                    || _settings.VoiceApiKey != apiKey || FindVoiceProfile(_settings, language) is not { } profile
                    || profile.VoiceId != expectedVoiceId
                    || publishedLanguage is not null && !ReferenceEquals(profile.CachedVoice?.MetadataIdentity, cached.MetadataIdentity))
                    return;
            }
            if (language.Length == 0)
            {
                if (VoiceProfileLanguage.Length == 0 && VoiceId == expectedVoiceId)
                    ApplyCachedVoice(cached);
                else
                    VoiceProfilesChanged?.Invoke();
            }
            else if (VoiceProfileLanguage == language && CachedVoiceId == expectedVoiceId && !string.IsNullOrEmpty(cached.Title))
                CachedVoiceTag = cached.VoiceTag;
        });
    }

    [RelayCommand]
    private void SwitchToSearch()
    {
        BrowseMode = VoiceBrowseMode.Search;
    }

    [RelayCommand]
    private void SwitchToById()
    {
        BrowseMode = VoiceBrowseMode.ById;
    }

    // ── 声音搜索命令 ──

    private bool CanSearchVoices => true;

    [RelayCommand(CanExecute = nameof(CanSearchVoices), AllowConcurrentExecutions = true)]
    private Task SearchVoicesAsync() => _voiceDiscoveryCoordinator.SearchVoicesAsync();

    [RelayCommand]
    private void ClearSearchResults() => _voiceDiscoveryCoordinator.ClearSearchResults();

    [RelayCommand]
    private Task NextPageAsync() => _voiceDiscoveryCoordinator.NextPageAsync();

    [RelayCommand]
    private Task PrevPageAsync() => _voiceDiscoveryCoordinator.PrevPageAsync();

    [RelayCommand]
    private Task CommitPageInputAsync() => _voiceDiscoveryCoordinator.CommitPageInputAsync();

    [RelayCommand]
    private void SelectVoice(VoiceSearchItem? item)
    {
        if (_isDisposed || item is null || !GetVoiceCards().Contains(item)
            || !SettingsValidation.IsValidVoiceIdFormat(item.Id))
            return;
        if (string.Equals(item.Id, VoiceId, StringComparison.Ordinal))
            ClearVoice();
        else
            _voiceDiscoveryCoordinator.SelectVoice(item);
    }

    // ── 通过 ID 选择 ──

    private bool CanSubmitVoiceId => true;

    [RelayCommand(CanExecute = nameof(CanSubmitVoiceId), AllowConcurrentExecutions = true)]
    private Task SubmitVoiceIdAsync() => _voiceDiscoveryCoordinator.SubmitVoiceIdAsync();

    // ── 试听系统 ──

    private bool CanPreviewVoice => !_isDisposed;

    [RelayCommand(AllowConcurrentExecutions = true, CanExecute = nameof(CanPreviewVoice))]
    private Task ToggleDisplayPreviewAsync() => CanPreviewVoice
        ? _previewRefreshCoordinator.ToggleDisplayPreviewAsync() : Task.CompletedTask;

    [RelayCommand(AllowConcurrentExecutions = true, CanExecute = nameof(CanPreviewVoice))]
    private Task ToggleSearchItemPreviewAsync(VoiceSearchItem? item) => CanPreviewVoice
        ? _previewRefreshCoordinator.ToggleSearchItemPreviewAsync(item) : Task.CompletedTask;

    private void ApplyPreviewPlaybackState(string? voiceId, double progress)
    {
        PreviewingVoiceId = voiceId;
        PreviewProgress = progress;
        UpdatePreviewState();
    }

    private void ApplyPreviewPreparingState(string? voiceId)
    {
        PreparingPreviewVoiceId = voiceId;
        UpdatePreviewState();
    }

    internal void ReportLinkFailure(string failureKey)
    {
        if (!_isDisposed)
            _context.Snackbar.ShowError(_context.GetTranslation(failureKey));
    }

    private void HandlePreviewPlaybackFailed(Exception? exception)
    {
        if (_isDisposed)
            return;

        var key = FishAudioRequestPolicy.IsNetworkAvailable()
            ? PreviewPlaybackFailedKey
            : FishAudioRequestPolicy.NetworkUnavailableKey;
        _context.Snackbar.ShowError(_context.GetTranslation(key));
    }

    private void UpdatePreviewState()
    {
        IsDisplayVoicePreviewing = CachedVoiceId is not null && CachedVoiceId == PreviewingVoiceId;
        IsDisplayVoicePreparing = CachedVoiceId is not null && CachedVoiceId == PreparingPreviewVoiceId;

        foreach (var item in _previewStateItems)
        {
            item.IsBeingPreviewed = false;
            item.IsPreparingPreview = false;
            item.PreviewProgress = 0;
        }
        _previewStateItems.Clear();

        foreach (var item in GetVoiceCards())
        {
            item.IsBeingPreviewed = PreviewingVoiceId is not null && item.Id == PreviewingVoiceId;
            item.IsPreparingPreview = PreparingPreviewVoiceId is not null && item.Id == PreparingPreviewVoiceId;
            item.PreviewProgress = item.IsBeingPreviewed ? PreviewProgress : 0;
            if (item.IsBeingPreviewed || item.IsPreparingPreview) _previewStateItems.Add(item);
        }
    }

    private void SyncPreviewStateToResults() => UpdatePreviewState();

    // ── 清除声音 ──

    [RelayCommand]
    private void ClearVoice()
    {
        if (!SaveSelectedVoice("", null)) return;

        SetVoiceIdWithoutSaving("");
        ApplyCachedVoice(null);
    }

    private void ApplyCachedVoice(CachedVoiceInfo? cached)
    {
        var revision = ++_voiceDisplayRevision;
        if (cached is null || string.IsNullOrEmpty(cached.Title))
        {
            CachedVoiceId = SettingsValidation.IsValidVoiceIdFormat(VoiceId) ? VoiceId : null;
            CachedVoiceTitle = CachedVoiceId;
            CachedVoiceDescription = null;
            CachedVoiceCoverUrl = null;
            CachedVoiceAuthor = null;
            CachedVoiceSampleUrl = null;
            CachedVoicePreviewNeedsVoiceLookup = false;
            CachedVoiceTaskCount = 0;
            CachedVoiceLanguages = [];
            CachedVoiceTag = null;
            CachedVoiceCreatedAt = null;
            UpdatePreviewState();
            VoiceProfilesChanged?.Invoke();
            return;
        }

        CachedVoiceId = VoiceId;
        CachedVoiceTitle = cached.Title;
        CachedVoiceDescription = cached.Description;
        var cachedVoiceId = CachedVoiceId;
        CachedVoiceCoverUrl = ResolveCoverImageUrl(cachedVoiceId, cached.CoverImage, 128, url =>
        {
            if (!_isDisposed && revision == _voiceDisplayRevision && CachedVoiceId == cachedVoiceId)
                CachedVoiceCoverUrl = url;
        });
        CachedVoiceAuthor = cached.AuthorName;
        CachedVoiceSampleUrl = cached.SampleAudioUrl;
        CachedVoicePreviewNeedsVoiceLookup = cached.PreviewNeedsVoiceLookup;
        CachedVoiceTaskCount = cached.TaskCount;
        CachedVoiceLanguages = VoiceLanguageMetadata.Normalize(cached.Languages);
        CachedVoiceTag = cached.VoiceTag;
        CachedVoiceCreatedAt = cached.CreatedAt;

        UpdatePreviewState();
        VoiceProfilesChanged?.Invoke();
    }

    // ── 缓存管理 ──

    private bool CanClearCoverImageCache => !IsClearingCoverImageCache;

    [RelayCommand(CanExecute = nameof(CanClearCoverImageCache))]
    private async Task ClearCoverImageCacheAsync()
    {
        await _coverImageCacheDisplay.ClearAsync(
            value => IsClearingCoverImageCache = value,
            RefreshCoverImageCacheDisplay,
            RefreshCoverImageCacheSize);
    }

    private void RefreshCoverImageCacheDisplay()
    {
        RefreshCoverImageCacheSize();

        foreach (var item in GetVoiceCards())
            item.CoverUrl = FishAudioApi.BuildCoverUrl(item.CoverImage);

        if (!string.IsNullOrEmpty(CachedVoiceId) && EditedVoiceProfile(_settings)?.CachedVoice is { } cached)
            CachedVoiceCoverUrl = FishAudioApi.BuildCoverUrl(cached.CoverImage, 128);
    }

    private string ResolveCoverImageUrl(string voiceId, string coverImage, int displayWidth, Action<string>? onCacheReady = null)
    {
        return _coverImageCacheDisplay.ResolveCoverImageUrl(
            voiceId,
            coverImage,
            displayWidth,
            onCacheReady,
            RefreshCoverImageCacheSize);
    }

    private Task<Stream> DownloadCoverImageAsync(string url, CancellationToken ct) =>
        _context.HttpService.GetAsStreamAsync(url, new Options { Timeout = CoverImageDownloadTimeout }, ct);

    private void RefreshCoverImageCacheSize()
    {
        CoverImageCacheSizeText = _coverImageCacheDisplay.GetFormattedCacheSize();
    }

    private static void RunOnUiThread(Action action)
    {
        if (UiThreadInvokerOverride is not null)
        {
            UiThreadInvokerOverride(action);
            return;
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
            action();
        else
            dispatcher.BeginInvoke(action);
    }

    private void ApplySearchPagination(VoiceSearchPagination pagination)
    {
        // Publish the canonical bound before any new page draft reaches the view.
        OnPropertyChanged(nameof(SearchPageInputMaximum));
        SearchPage = pagination.Page;
        SearchTotalPages = pagination.LastAccessiblePage
            ?? (pagination.HasNextPage ? checked(pagination.Page + 1) : pagination.Page);
        SearchResultCount = pagination.ReportedTotal ?? 0;
        SearchResultCountText = pagination.ReportedTotal is { } total
            ? (pagination.IsTotalExact ? total.ToString() : $"≈{total}")
            : "?";
        var exactPageCount = pagination.IsTotalExact && !pagination.IsWindowLimited
            && pagination.ReportedTotal is { } exactTotal
            && pagination.LastAccessiblePage == Math.Max(1, ((long)exactTotal + 5) / 6);
        SearchPageLimitText = pagination.LastAccessiblePage is { } lastPage
            ? (exactPageCount ? lastPage.ToString() : $"≤{lastPage}")
            : "?";
        SearchHasUncertainExtent = !exactPageCount;
        SearchHasNextPage = pagination.HasNextPage;
    }

    // ── 属性变更 → 自动保存 ──

    private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        Action<Settings> updateSettings;
        switch (e.PropertyName)
        {
            case nameof(SearchResults):
            case nameof(ByIdResults):
            case nameof(FavoriteResults):
                _previewRefreshCoordinator.OnVoiceCardsChanged();
                SyncFavoriteState();
                SyncPreviewStateToResults();
                return;
            case nameof(VoiceIdInput):
                _voiceDiscoveryCoordinator.InvalidateVoiceIdInput();
                return;
            case nameof(BrowseMode):
                if (!IsFavoritesMode)
                    CancelFavoritePageLoad();
                return;
            case nameof(ApiKey):
                if (_suppressSettingsSave)
                    return;
                var previousKey = _settings.ApiKey;
                try
                {
                    if (!UpdateSettingsAndSave(settings => settings.ApiKey = ApiKey))
                    {
                        RestoreApiKeyDraft(_settings.ApiKey);
                        ShowSaveFailure();
                        return;
                    }
                }
                catch (Exception error)
                {
                    if (_settingsWriteLease is null)
                    {
                        _settings.ApiKey = previousKey;
                    }
                    RestoreApiKeyDraft(_settings.ApiKey);
                    ShowSaveFailure(error);
                    return;
                }
                if (_settingsWriteLease is null && !string.Equals(previousKey, _settings.ApiKey, StringComparison.Ordinal))
                {
                    // The legacy facade saves the same settings object directly.
                    // Its publication identity changes only after that save succeeds.
                    lock (_settings)
                        _settings.CredentialIdentity = new CredentialIdentity();
                }
                if (!string.Equals(previousKey, _settings.ApiKey, StringComparison.Ordinal))
                    _creditRefreshCoordinator.OnCredentialsChanged();
                InvalidateVoiceCredentials();
                return;
            case nameof(VoiceId):
                if (!_suppressSettingsSave && !SaveSelectedVoice(VoiceId, null))
                {
                    SetVoiceIdWithoutSaving(EditedVoiceProfile(_settings)?.VoiceId ?? "");
                    return;
                }
                SyncFavoriteState();
                _previewRefreshCoordinator.CancelDisplayPreviewOperation();
                if (!_suppressSettingsSave) ApplyCachedVoice(null);
                return;
            case nameof(Speed): updateSettings = settings => settings.Speed = Speed; break;
            case nameof(Volume): updateSettings = settings => settings.Volume = Volume; break;
            case nameof(NormalizeLoudness): updateSettings = settings => settings.NormalizeLoudness = NormalizeLoudness; break;
            case nameof(Temperature): updateSettings = settings => settings.Temperature = Temperature; break;
            case nameof(TopP): updateSettings = settings => settings.TopP = TopP; break;
            case nameof(SelectedLatency): updateSettings = settings => settings.Latency = SelectedLatency; break;
            case nameof(Normalize): updateSettings = settings => settings.Normalize = Normalize; break;
            case nameof(AudioFormat): updateSettings = settings => settings.AudioFormat = AudioFormat; break;
            case nameof(Mp3Bitrate): updateSettings = settings => settings.Mp3Bitrate = Mp3Bitrate; break;
            case nameof(OpusBitrate): updateSettings = settings => settings.OpusBitrate = OpusBitrate; break;
            case nameof(ConditionOnPreviousChunks): updateSettings = settings => settings.ConditionOnPreviousChunks = ConditionOnPreviousChunks; break;
            default: return;
        }

        if (_suppressSettingsSave || _isDisposed) return;
        var previous = _settingsWriteLease is null ? SettingsStore.CaptureSnapshot(_settings) : _settings;
        Exception? failure = null;
        try
        {
            if (!_settings.IsReadOnly && UpdateSettingsAndSave(updateSettings)) return;
        }
        catch (Exception error) { failure = error; }

        // Only the edited property rolls back. Other settings may have been updated reentrantly.
        _suppressSettingsSave = true;
        try
        {
            switch (e.PropertyName)
            {
                case nameof(Speed): Speed = previous.Speed; break;
                case nameof(Volume): Volume = previous.Volume; break;
                case nameof(NormalizeLoudness): NormalizeLoudness = previous.NormalizeLoudness; break;
                case nameof(Temperature): Temperature = previous.Temperature; break;
                case nameof(TopP): TopP = previous.TopP; break;
                case nameof(SelectedLatency): SelectedLatency = previous.Latency; break;
                case nameof(Normalize): Normalize = previous.Normalize; break;
                case nameof(AudioFormat): AudioFormat = previous.AudioFormat; break;
                case nameof(Mp3Bitrate): Mp3Bitrate = previous.Mp3Bitrate; break;
                case nameof(OpusBitrate): OpusBitrate = previous.OpusBitrate; break;
                case nameof(ConditionOnPreviousChunks): ConditionOnPreviousChunks = previous.ConditionOnPreviousChunks; break;
            }
            if (_settingsWriteLease is null) updateSettings(_settings);
        }
        finally { _suppressSettingsSave = false; }
        ShowSaveFailure(failure);
    }

    private void ShowSaveFailure(Exception? error = null)
    {
        if (_isDisposed) return;
        if (error is not null) new OperationLog(_context, AudioOperation.Save).Failed(error);
        _context.Snackbar.ShowError(_context.GetTranslation("STranslate_Plugin_Tts_FishAudio_Settings_SaveFailed"));
    }

    private void SelectSynthesisModel(string model)
    {
        if (_isDisposed || !FishAudioModelPolicy.IsSupported(model) || model == SelectedModel)
            return;

        var previous = SelectedModel;
        var saved = false;
        try
        {
            saved = !_settings.IsReadOnly && UpdateSettingsAndSave(settings => settings.SelectedModel = model);
        }
        catch (Exception exception)
        {
            if (_settingsWriteLease is null)
                _settings.SelectedModel = previous;
            HostLog.Write(_context, log => log.LogWarning("Fish Audio could not save the synthesis model ({ErrorType})", exception.GetType().Name));
        }

        if (_isDisposed)
            return;
        if (!saved)
        {
            RestoreModelSelection();
            return;
        }

        OnPropertyChanged(nameof(SelectedModel));
        OnPropertyChanged(nameof(SelectedAvailableModel));
        OnPropertyChanged(nameof(IsNormalizeLoudnessEnabled));
        OnPropertyChanged(nameof(IsSamplingConfigurable));
    }

    private void RestoreModelSelection()
    {
        var dispatcher = System.Windows.Threading.Dispatcher.FromThread(Thread.CurrentThread);
        if (dispatcher is null)
            OnPropertyChanged(nameof(SelectedAvailableModel));
        else
            // Restore after the ComboBox finishes publishing the rejected selection.
            dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.DataBind,
                new Action(() =>
                {
                    if (!_isDisposed)
                        OnPropertyChanged(nameof(SelectedAvailableModel));
                }));
        _context.Snackbar.ShowError(_context.GetTranslation("STranslate_Plugin_Tts_FishAudio_Model_SaveFailed"));
    }

    private void RestoreApiKeyDraft(string apiKey)
    {
        _suppressSettingsSave = true;
        try { ApiKey = apiKey; }
        finally { _suppressSettingsSave = false; }
    }

    private bool UpdateSettingsAndSave(Action<Settings> update) =>
        UpdateSettingsAndSave(candidate =>
        {
            update(candidate);
            return true;
        });

    private bool UpdateSettingsAndSave(Func<Settings, bool> update)
    {
        if (_settingsWriteLease is { } writeLease)
        {
            return SettingsStore.TryUpdateAndSave(
                _context,
                _settings,
                writeLease,
                update);
        }

        if (!update(_settings))
            return false;

        SettingsStore.Save(_context, _settings);
        return true;
    }

    private void SetVoiceIdWithoutSaving(string voiceId)
    {
        _suppressSettingsSave = true;
        try
        {
            VoiceId = voiceId;
        }
        finally
        {
            _suppressSettingsSave = false;
        }
    }

    public void Dispose()
    {
        lock (_favoritesPersistenceGate)
            _isDisposed = true;
        CancelFavoritePageLoad();
        _voiceMetadataCache.MetadataUpdated -= _metadataUpdatedHandler;
        _favoriteStore.Dispose();
        _creditRefreshCoordinator.InvalidateStartupCreditRefresh();
        PropertyChanged -= OnPropertyChanged;
        _voiceDiscoveryCoordinator.InvalidateOperations();
        _previewRefreshCoordinator.Dispose();
        IsSearching = false;
        IsSubmittingVoiceId = false;
        ValidationStatus = ValidationFeedback.None;
        Exception? failure = null;
        foreach (var owner in new IDisposable[] { _voiceDiscoveryCoordinator, _previewPlayback, _creditRefreshCoordinator })
        {
            try { owner.Dispose(); }
            catch (Exception error) { failure ??= error; }
        }
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }
}
