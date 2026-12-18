using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio.Configuration;

namespace STranslate.Plugin.Tts.FishAudio.ViewModel;

public partial class SettingsViewModel
{
    private readonly Func<SettingsViewModel, string, CancellationToken, Task>? _playGuideAudio;
    private CancellationTokenSource? _guidePlayback;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGuiding))]
    [NotifyPropertyChangedFor(nameof(IsFullEditor))]
    [NotifyPropertyChangedFor(nameof(IsAccountStep))]
    [NotifyPropertyChangedFor(nameof(IsVoiceStep))]
    [NotifyPropertyChangedFor(nameof(IsReadingStep))]
    [NotifyPropertyChangedFor(nameof(ShowGuideBack))]
    [NotifyPropertyChangedFor(nameof(ShowAccount))]
    [NotifyPropertyChangedFor(nameof(ShowVoice))]
    [NotifyPropertyChangedFor(nameof(ShowVoiceBrowser))]
    [NotifyPropertyChangedFor(nameof(ShowModel))]
    [NotifyPropertyChangedFor(nameof(RecommendFreeModel))]
    [NotifyPropertyChangedFor(nameof(ShowPlaybackCost))]
    [NotifyCanExecuteChangedFor(nameof(GuideNextCommand))]
    [NotifyCanExecuteChangedFor(nameof(GuidePlayCommand))]
    public partial int GuideStep { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GuideNextCommand))]
    [NotifyCanExecuteChangedFor(nameof(GuidePlayCommand))]
    public partial bool IsConfirmingSkip { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GuidePlayCommand))]
    [NotifyCanExecuteChangedFor(nameof(ToggleDisplayPreviewCommand))]
    [NotifyCanExecuteChangedFor(nameof(ToggleSearchItemPreviewCommand))]
    public partial bool IsGuidePlaying { get; private set; }

    public bool IsGuiding => GuideStep != 0;
    public bool IsFullEditor => !IsGuiding;
    public bool IsAccountStep => GuideStep == 1;
    public bool IsVoiceStep => GuideStep == 2;
    public bool IsReadingStep => GuideStep == 3;
    public bool ShowGuideBack => GuideStep > 1;
    public bool ShowAccount => GuideStep is 0 or 1;
    public bool ShowVoice => GuideStep is 0 or 2 or 3;
    public bool ShowVoiceBrowser => GuideStep is 0 or 2;
    public bool ShowModel => GuideStep is 0 or 3;
    public bool RecommendFreeModel => GuideStep == 3 && FishAudioModelPolicy.IsSupported(FishAudioModelPolicy.S3ProFreeModel);
    public bool ShowPlaybackCost => GuideStep == 3 && SelectedModel != FishAudioModelPolicy.S3ProFreeModel;

    private bool HasGuideVoice => SettingsValidation.IsValidVoiceIdFormat(VoiceId) && VoiceId == _settings.VoiceId;
    private bool CanContinue => !_isDisposed && !IsConfirmingSkip && IsApiKeyVerified && (GuideStep switch
    {
        1 => true,
        2 => HasGuideVoice,
        3 => HasGuideVoice && FishAudioModelPolicy.IsSupported(SelectedModel),
        _ => false,
    });

    private void InitializeGuide()
    {
        // The service composition root supplies playback. Standalone settings
        // editors have no service lifetime and retain their normal UI.
        if (_playGuideAudio is null || _settings.IsReadOnly ||
            _settings.Guide is not (GuideProgress.Account or GuideProgress.Voice or GuideProgress.Reading))
            return;

        GuideStep = RestoredStep();
    }

    private void RestoreVerifiedGuide()
    {
        if (!_isDisposed && IsGuiding && IsApiKeyVerified)
            GuideStep = RestoredStep();
    }

    private int RestoredStep() => !IsApiKeyVerified || _settings.Guide == GuideProgress.Account
        ? 1 : _settings.Guide == GuideProgress.Reading && HasGuideVoice ? 3 : 2;

    private void RefreshGuide(string property)
    {
        if (!IsGuiding || _isDisposed) return;
        if (!IsApiKeyVerified && GuideStep > 1)
            GuideStep = 1;
        else if (GuideStep == 3 && !HasGuideVoice)
            GuideStep = 2;

        if (property == nameof(SelectedModel))
            OnPropertyChanged(nameof(ShowPlaybackCost));
        GuideNextCommand.NotifyCanExecuteChanged();
        GuidePlayCommand.NotifyCanExecuteChanged();
    }

    partial void OnGuideStepChanged(int oldValue, int newValue)
    {
        if (oldValue is 2 or 3) StopGuideMedia();
        IsConfirmingSkip = false;
    }

    internal void LeaveGuidePage()
    {
        if (_isDisposed || !IsGuiding) return;
        StopGuideMedia();
        IsConfirmingSkip = false;
    }

    private void StopGuideMedia()
    {
        StopGuideAudio();
        StopGuidePreview();
    }

    private void StopGuidePreview()
    {
        _previewRefreshCoordinator.CancelDisplayPreviewOperation();
        _previewPlayback.Stop();
    }

    [RelayCommand(CanExecute = nameof(CanContinue))]
    private void GuideNext()
    {
        if (!CanContinue) return;
        SaveGuideProgress(GuideStep switch
        {
            1 when RestoredStep() == 3 => GuideProgress.Reading,
            1 => GuideProgress.Voice,
            2 => GuideProgress.Reading,
            _ => GuideProgress.Completed,
        });
    }

    [RelayCommand]
    private void GuideBack()
    {
        if (GuideStep is 2 or 3 && !IsConfirmingSkip)
            SaveGuideProgress(GuideStep == 3 ? GuideProgress.Voice : GuideProgress.Account);
    }

    [RelayCommand]
    private void RequestSkip()
    {
        if (!_isDisposed && IsGuiding) IsConfirmingSkip = true;
    }

    [RelayCommand]
    private void CancelSkip() => IsConfirmingSkip = false;

    [RelayCommand]
    private void ConfirmSkip()
    {
        if (IsGuiding && IsConfirmingSkip) SaveGuideProgress(GuideProgress.Skipped);
    }

    private void SaveGuideProgress(GuideProgress progress)
    {
        if (_isDisposed || !IsGuiding || _settings.IsReadOnly) return;
        var saved = false;
        try { saved = UpdateSettingsAndSave(settings => settings.Guide = progress); }
        catch (Exception ex)
        {
            _context.Logger?.LogError("Saving guide progress failed: {Type}", ex.GetType().Name);
        }
        if (!saved)
        {
            _context.Snackbar.ShowError(_context.GetTranslation("STranslate_Plugin_Tts_FishAudio_Guide_SaveFailed"));
            return;
        }

        GuideStep = progress is GuideProgress.Completed or GuideProgress.Skipped ? 0 : (int)progress;
    }

    private bool CanPlayGuide(string? text) => !_isDisposed && GuideStep == 3 && !IsConfirmingSkip
        && (IsGuidePlaying || CanContinue && !string.IsNullOrWhiteSpace(text));

    [RelayCommand(CanExecute = nameof(CanPlayGuide), AllowConcurrentExecutions = true)]
    private async Task GuidePlayAsync(string? text)
    {
        if (!CanPlayGuide(text) || _playGuideAudio is null) return;
        if (IsGuidePlaying)
        {
            StopGuideAudio();
            return;
        }

        StopGuidePreview();
        using var playback = new CancellationTokenSource();
        _guidePlayback = playback;
        IsGuidePlaying = true;
        try
        {
            await _playGuideAudio(this, text!, playback.Token);
        }
        catch (OperationCanceledException) { /* User stop, host replacement or service retirement. */ }
        catch (ObjectDisposedException) when (_isDisposed) { }
        finally
        {
            if (Interlocked.CompareExchange(ref _guidePlayback, null, playback) == playback && !_isDisposed)
                IsGuidePlaying = false;
        }
    }

    private void StopGuideAudio()
    {
        // Only cancel our own caller token. A later host request has its own.
        try { Volatile.Read(ref _guidePlayback)?.Cancel(); }
        catch (ObjectDisposedException) { }
        catch (AggregateException ex)
        {
            _context.Logger?.LogWarning("Stopping guide playback failed: {Type}", ex.GetType().Name);
        }
    }
}
