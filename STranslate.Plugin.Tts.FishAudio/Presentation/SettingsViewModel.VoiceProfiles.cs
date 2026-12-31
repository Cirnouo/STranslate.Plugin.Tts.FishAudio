using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Streaming;

namespace STranslate.Plugin.Tts.FishAudio.ViewModel;

public partial class SettingsViewModel
{
    // The editor's target is transient. An empty key selects the top-level default.
    public string VoiceProfileLanguage { get; private set; } = "";
    public bool AutoSelectVoice
    {
        get => _settings.AutoSelectVoice;
        set
        {
            if (value == _settings.AutoSelectVoice) return;
            var saved = SaveVoiceProfiles(candidate =>
            {
                candidate.AutoSelectVoice = value;
                return true;
            });
            if (saved && !value) SelectDefaultVoiceProfile();
            // Re-read the committed value, including after a failed host write.
            OnPropertyChanged();
        }
    }

    internal event Action? VoiceProfilesChanged;
    private long _voiceDisplayRevision;

    private static VoiceProfile? FindVoiceProfile(Settings settings, string language) =>
        language.Length == 0 ? settings.DefaultVoice : settings.LanguageVoices.GetValueOrDefault(language);

    private VoiceProfile? EditedVoiceProfile(Settings settings) => FindVoiceProfile(settings, VoiceProfileLanguage);

    internal void SelectDefaultVoiceProfile() => SelectVoiceProfile("");

    internal bool SelectVoiceProfile(string language)
    {
        if (_isDisposed) return false;
        VoiceProfile? profile;
        lock (_settings)
            profile = FindVoiceProfile(_settings, language)?.Copy();
        if (profile is null) return false;
        if (language == VoiceProfileLanguage) return true;

        VoiceProfileLanguage = language;
        // Changing the target also retires pending work when both profiles use the same ID.
        if (VoiceId == profile.VoiceId)
            _previewRefreshCoordinator.CancelDisplayPreviewOperation();
        SetVoiceIdWithoutSaving(profile.VoiceId);
        OnPropertyChanged(nameof(VoiceProfileLanguage));
        ApplyCachedVoice(profile.CachedVoice);
        return true;
    }

    internal bool AddVoiceProfile(string language)
    {
        if (!VoiceSearchCriteria.PresetLanguages.Contains(language, StringComparer.Ordinal)
            || _settings.LanguageVoices.ContainsKey(language)) return false;
        return SaveVoiceProfiles(candidate => candidate.LanguageVoices.TryAdd(language, new VoiceProfile()))
            && SelectVoiceProfile(language);
    }

    internal bool RemoveVoiceProfile(string language)
    {
        if (string.IsNullOrEmpty(language) || !_settings.LanguageVoices.ContainsKey(language)
            || !SaveVoiceProfiles(candidate => candidate.LanguageVoices.Remove(language)))
            return false;
        if (VoiceProfileLanguage == language)
            SelectDefaultVoiceProfile();
        else
            VoiceProfilesChanged?.Invoke();
        return true;
    }

    private bool SaveSelectedVoice(string voiceId, CachedVoiceInfo? cached)
    {
        var language = VoiceProfileLanguage;
        var saved = SaveVoiceProfiles(candidate =>
        {
            if (FindVoiceProfile(candidate, language) is not { } profile) return false;
            profile.VoiceId = voiceId;
            profile.CachedVoice = cached;
            return true;
        });
        // The host can synchronously reenter the editor from Save. Only the originating
        // target may publish the selected card, even when the new target uses the same ID.
        if (saved && VoiceProfileLanguage != language)
            VoiceProfilesChanged?.Invoke();
        return saved && VoiceProfileLanguage == language;
    }

    private bool SaveVoiceProfiles(Func<Settings, bool> update)
    {
        if (_isDisposed) return false;
        // The public unleased facade updates the host object in place. Restore its
        // assignments on rejection. Production uses SettingsStore's detached candidate.
        var before = _settingsWriteLease is null ? SettingsStore.CaptureSnapshot(_settings) : null;
        try
        {
            if (!_settings.IsReadOnly && UpdateSettingsAndSave(update) && !_isDisposed)
            {
                TextLanguage.WarmUpIfConfigured(_settings);
                return true;
            }
        }
        catch (Exception error)
        {
            HostLog.Write(_context, log => log.LogWarning("Fish Audio could not save a voice profile ({ErrorType})", error.GetType().Name));
        }
        if (before is not null)
        {
            _settings.AutoSelectVoice = before.AutoSelectVoice;
            _settings.VoiceId = before.VoiceId;
            _settings.CachedVoice = before.CachedVoice;
            _settings.LanguageVoices = before.LanguageVoices;
        }
        if (!_isDisposed)
            _context.Snackbar.ShowError(_context.GetTranslation("STranslate_Plugin_Tts_FishAudio_Profile_SaveFailed"));
        return false;
    }

    // Keep signed sample URLs and other unused metadata out of popup row objects.
    internal IEnumerable<(string Language, bool IsRandom, string Title, string CoverUrl)> GetVoiceProfiles()
    {
        var snapshot = SettingsStore.CaptureSnapshot(_settings);
        foreach (var language in VoiceSearchCriteria.PresetLanguages.Prepend(""))
        {
            if (FindVoiceProfile(snapshot, language) is not { } profile) continue;
            var id = profile.VoiceId;
            var cached = profile.CachedVoice;
            var random = !SettingsValidation.IsValidVoiceIdFormat(id);
            var title = string.IsNullOrEmpty(cached?.Title) ? id : cached.Title;
            var cover = random || string.IsNullOrEmpty(cached?.CoverImage) ? ""
                : language == VoiceProfileLanguage ? CachedVoiceCoverUrl ?? ""
                : ResolveCoverImageUrl(id, cached.CoverImage, 64);
            yield return (language, random, title, cover);
        }
    }
}
