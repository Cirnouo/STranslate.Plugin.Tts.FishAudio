using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio.Configuration;

namespace STranslate.Plugin.Tts.FishAudio.ViewModel;

public partial class SettingsViewModel
{
    // Display order is independent of the stored progress values. Terminal states have no page.
    private static readonly GuideProgress[] GuideSteps =
    [
        GuideProgress.Account, GuideProgress.Voice, GuideProgress.Model,
        GuideProgress.Audio, GuideProgress.Prosody, GuideProgress.Generation,
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGuiding))]
    [NotifyPropertyChangedFor(nameof(IsFullEditor))]
    [NotifyPropertyChangedFor(nameof(IsAccountStep))]
    [NotifyPropertyChangedFor(nameof(IsVoiceStep))]
    [NotifyPropertyChangedFor(nameof(IsModelStep))]
    [NotifyPropertyChangedFor(nameof(IsAudioStep))]
    [NotifyPropertyChangedFor(nameof(IsProsodyStep))]
    [NotifyPropertyChangedFor(nameof(IsGenerationStep))]
    [NotifyPropertyChangedFor(nameof(IsLastStep))]
    [NotifyPropertyChangedFor(nameof(ShowGuideBack))]
    [NotifyPropertyChangedFor(nameof(ShowVoiceBrowser))]
    [NotifyPropertyChangedFor(nameof(RecommendFreeModel))]
    [NotifyCanExecuteChangedFor(nameof(GuideNextCommand))]
    [NotifyCanExecuteChangedFor(nameof(GuideBackCommand))]
    public partial int GuideStep { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GuideNextCommand))]
    [NotifyCanExecuteChangedFor(nameof(GuideBackCommand))]
    public partial bool IsConfirmingSkip { get; private set; }

    public bool IsGuiding => GuideStep != 0;
    public bool IsFullEditor => !IsGuiding;
    public bool IsAccountStep => CurrentGuidePage == GuideProgress.Account;
    public bool IsVoiceStep => CurrentGuidePage == GuideProgress.Voice;
    public bool IsModelStep => CurrentGuidePage == GuideProgress.Model;
    public bool IsAudioStep => CurrentGuidePage == GuideProgress.Audio;
    public bool IsProsodyStep => CurrentGuidePage == GuideProgress.Prosody;
    public bool IsGenerationStep => CurrentGuidePage == GuideProgress.Generation;
    public int GuideStepCount => GuideSteps.Length;
    public bool IsLastStep => GuideStep == GuideStepCount;
    public bool ShowGuideBack => GuideStep > 1;
    public bool ShowVoiceBrowser => IsFullEditor || IsVoiceStep;
    public bool RecommendFreeModel => IsModelStep && FishAudioModelPolicy.IsSupported(FishAudioModelPolicy.S3ProFreeModel);

    private GuideProgress? CurrentGuidePage => IsGuiding ? GuideSteps[GuideStep - 1] : null;
    private bool CanContinue => !_isDisposed && IsGuiding && !IsConfirmingSkip;
    private bool CanGoBack => CanContinue && ShowGuideBack;

    private static int StepNumber(GuideProgress progress) => Array.IndexOf(GuideSteps, progress) + 1;

    private void InitializeGuide()
    {
        // A service owns its progress even when no credentials or voice have been saved.
        if (!_settings.IsReadOnly)
            GuideStep = StepNumber(_settings.Guide);
    }

    partial void OnGuideStepChanged(int oldValue, int newValue)
    {
        var leavingVoice = oldValue == StepNumber(GuideProgress.Voice);
        if (leavingVoice)
            StopGuidePreview();
        IsConfirmingSkip = false;
        if (!IsFavoritesMode)
            return;
        if (leavingVoice && !ShowVoiceBrowser)
            CancelFavoritePageLoad();
        else if (!leavingVoice && oldValue != 0 && ShowVoiceBrowser)
            ReloadFavorites();
    }

    internal void LeaveGuidePage()
    {
        if (_isDisposed || !IsGuiding) return;
        StopGuidePreview();
        IsConfirmingSkip = false;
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
        SaveGuideProgress(IsLastStep ? GuideProgress.Completed : GuideSteps[GuideStep]);
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void GuideBack()
    {
        if (CanGoBack)
            SaveGuideProgress(GuideSteps[GuideStep - 2]);
    }

    [RelayCommand]
    private void RequestSkip()
    {
        if (!CanContinue) return;
        IsConfirmingSkip = true;
        if (IsVoiceStep)
            StopGuidePreview();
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
        if (_isDisposed) return;
        if (!saved)
        {
            _context.Snackbar.ShowError(_context.GetTranslation("STranslate_Plugin_Tts_FishAudio_Guide_SaveFailed"));
            return;
        }

        GuideStep = StepNumber(progress);
    }
}
