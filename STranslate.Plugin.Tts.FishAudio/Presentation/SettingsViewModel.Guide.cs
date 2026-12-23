using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio.Configuration;

namespace STranslate.Plugin.Tts.FishAudio.ViewModel;

public partial class SettingsViewModel
{
    private GuideItem[] _guideSteps = [];
    private readonly record struct GuideLocation(int Step, bool ChangeDefault = false);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GuideStep))]
    [NotifyPropertyChangedFor(nameof(IsGuiding))]
    [NotifyPropertyChangedFor(nameof(IsFullEditor))]
    [NotifyPropertyChangedFor(nameof(IsAccountStep))]
    [NotifyPropertyChangedFor(nameof(IsVoiceStep))]
    [NotifyPropertyChangedFor(nameof(IsDefaultVoiceStep))]
    [NotifyPropertyChangedFor(nameof(IsLanguagePresetsStep))]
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
    private partial GuideLocation Location { get; set; }

    public int GuideStep => Location.Step;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GuideNextCommand))]
    [NotifyCanExecuteChangedFor(nameof(GuideBackCommand))]
    public partial bool IsConfirmingSkip { get; private set; }

    public bool IsGuiding => GuideStep != 0;
    public bool IsFullEditor => !IsGuiding;
    public bool IsAccountStep => CurrentGuidePage == GuideItem.Account;
    public bool IsVoiceStep => IsDefaultVoiceStep || IsLanguagePresetsStep;
    public bool IsDefaultVoiceStep => CurrentGuidePage == GuideItem.DefaultVoice;
    public bool IsLanguagePresetsStep => CurrentGuidePage == GuideItem.LanguagePresets;
    public bool IsModelStep => CurrentGuidePage == GuideItem.Model;
    public bool IsAudioStep => CurrentGuidePage == GuideItem.Audio;
    public bool IsProsodyStep => CurrentGuidePage == GuideItem.Prosody;
    public bool IsGenerationStep => CurrentGuidePage == GuideItem.Generation;
    public int GuideStepCount => _guideSteps.Length;
    public bool IsLastStep => IsGuiding && !Location.ChangeDefault && GuideStep == GuideStepCount;
    public bool ShowGuideBack => !Location.ChangeDefault && GuideStep > 1;
    public bool ShowVoiceBrowser => IsFullEditor || IsVoiceStep;
    public bool RecommendFreeModel => IsModelStep && FishAudioModelPolicy.IsSupported(FishAudioModelPolicy.S3ProFreeModel);

    private GuideItem? CurrentGuidePage => PageAt(Location);
    private GuideItem? PageAt(GuideLocation location) => location.ChangeDefault ? GuideItem.DefaultVoice
        : location.Step == 0 ? null : _guideSteps[location.Step - 1];
    private bool CanContinue => !_isDisposed && IsGuiding && !IsConfirmingSkip;
    private bool CanGoBack => CanContinue && ShowGuideBack;

    private void InitializeGuide()
    {
        if (_settings.IsReadOnly) return;
        _guideSteps = _settings.Guide.Pending.ToArray();
        if (_guideSteps.Length != 0)
            Location = new(1);
    }

    partial void OnLocationChanged(GuideLocation oldValue, GuideLocation newValue)
    {
        var leavingVoice = PageAt(oldValue) is GuideItem.DefaultVoice or GuideItem.LanguagePresets;
        if (IsDefaultVoiceStep || IsModelStep)
            SelectDefaultVoiceProfile();
        if (leavingVoice)
            StopGuidePreview();
        IsConfirmingSkip = false;
        if (!IsFavoritesMode)
            return;
        if (leavingVoice && !ShowVoiceBrowser)
            CancelFavoritePageLoad();
        else if (!leavingVoice && oldValue.Step != 0 && ShowVoiceBrowser)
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
        if (Location.ChangeDefault)
        {
            Location = new(GuideStep);
            return;
        }
        var current = _guideSteps[GuideStep - 1];
        if (_settings.Guide.Pending.Contains(current) && !SaveGuideProgress([current])) return;
        Location = IsLastStep ? default : new(GuideStep + 1);
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void GuideBack()
    {
        if (CanGoBack)
            Location = new(GuideStep - 1);
    }

    [RelayCommand]
    private void GuideChangeVoice()
    {
        if (!CanContinue || !IsModelStep) return;
        var defaultIndex = Array.IndexOf(_guideSteps, GuideItem.DefaultVoice);
        // A resumed round can start on Model. A manual visit must not reopen completed tips.
        Location = defaultIndex >= 0 ? new(defaultIndex + 1) : new(GuideStep, ChangeDefault: true);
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
        if (IsGuiding && IsConfirmingSkip && SaveGuideProgress(_guideSteps))
            Location = default;
    }

    private bool SaveGuideProgress(GuideItem[] completed)
    {
        if (_isDisposed || !IsGuiding || _settings.IsReadOnly) return false;
        var saved = false;
        try
        {
            saved = UpdateSettingsAndSave(settings =>
            {
                foreach (var item in completed) settings.Guide.Complete(item);
            });
        }
        catch (Exception ex)
        {
            _context.Logger?.LogError("Saving guide progress failed: {Type}", ex.GetType().Name);
        }
        if (_isDisposed) return false;
        if (!saved)
        {
            _context.Snackbar.ShowError(_context.GetTranslation("STranslate_Plugin_Tts_FishAudio_Guide_SaveFailed"));
            return false;
        }
        return true;
    }
}
