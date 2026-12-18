using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio.Configuration;

namespace STranslate.Plugin.Tts.FishAudio.ViewModel;

public partial class SettingsViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGuiding))]
    [NotifyPropertyChangedFor(nameof(IsFullEditor))]
    [NotifyPropertyChangedFor(nameof(IsAccountStep))]
    [NotifyPropertyChangedFor(nameof(IsVoiceStep))]
    [NotifyPropertyChangedFor(nameof(IsModelStep))]
    [NotifyPropertyChangedFor(nameof(ShowGuideBack))]
    [NotifyPropertyChangedFor(nameof(ShowAccount))]
    [NotifyPropertyChangedFor(nameof(ShowVoice))]
    [NotifyPropertyChangedFor(nameof(ShowVoiceBrowser))]
    [NotifyPropertyChangedFor(nameof(ShowModel))]
    [NotifyPropertyChangedFor(nameof(RecommendFreeModel))]
    [NotifyCanExecuteChangedFor(nameof(GuideNextCommand))]
    public partial int GuideStep { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GuideNextCommand))]
    public partial bool IsConfirmingSkip { get; private set; }

    public bool IsGuiding => GuideStep != 0;
    public bool IsFullEditor => !IsGuiding;
    public bool IsAccountStep => GuideStep == 1;
    public bool IsVoiceStep => GuideStep == 2;
    public bool IsModelStep => GuideStep == 3;
    public bool ShowGuideBack => GuideStep > 1;
    public bool ShowAccount => GuideStep is 0 or 1;
    public bool ShowVoice => GuideStep is 0 or 2 or 3;
    public bool ShowVoiceBrowser => GuideStep is 0 or 2;
    public bool ShowModel => GuideStep is 0 or 3;
    public bool RecommendFreeModel => GuideStep == 3 && FishAudioModelPolicy.IsSupported(FishAudioModelPolicy.S3ProFreeModel);

    private bool CanContinue => !_isDisposed && IsGuiding && !IsConfirmingSkip;

    private void InitializeGuide()
    {
        // A service owns its progress even when no credentials or voice have been saved.
        if (!_settings.IsReadOnly && _settings.Guide is GuideProgress.Account or GuideProgress.Voice or GuideProgress.Model)
            GuideStep = (int)_settings.Guide;
    }

    partial void OnGuideStepChanged(int oldValue, int newValue)
    {
        if (oldValue is 2 or 3)
            StopGuidePreview();
        IsConfirmingSkip = false;
        if (!IsFavoritesMode)
            return;
        if (oldValue == 2 && !ShowVoiceBrowser)
            CancelFavoritePageLoad();
        else if (oldValue is 1 or 3 && ShowVoiceBrowser)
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
        SaveGuideProgress(GuideStep switch
        {
            1 => GuideProgress.Voice,
            2 => GuideProgress.Model,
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
}
