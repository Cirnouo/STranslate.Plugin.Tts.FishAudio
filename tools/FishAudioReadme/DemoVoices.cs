using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Extensions.Logging.Abstractions;
using STranslate.Plugin;
using STranslate.Plugin.Tts.FishAudio.Caching;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.Model;
using STranslate.Plugin.Tts.FishAudio.ViewModel;

namespace FishAudioReadme;

internal sealed class DemoVoices
{
    internal static readonly string Directory = Path.Combine(AppContext.BaseDirectory, "Fixtures");
    private readonly VoiceMetadata[] _voices;

    internal DemoVoices(string locale)
    {
        string[] order = locale switch
        {
            "zh-CN" or "zh-TW" => ["Misuzu", "Shiroko", "FurinaZh", "Miku", "Ai", "Kurisu"],
            "ja" => ["Miku", "Rin", "FurinaJa", "Jinx", "Gojo", "Misuzu"],
            _ => ["Rin", "Jinx", "FurinaEn", "Miku", "Gojo", "Misuzu"]
        };
        var json = File.ReadAllBytes(Path.Combine(Directory, "voices.json"));
        var catalog = JsonSerializer.Deserialize<Dictionary<string, ModelEntity>>(json)!;
        _voices = order.Select(key =>
        {
            var voice = catalog[key];
            if (!SettingsValidation.IsValidVoiceIdFormat(voice.Id) || string.IsNullOrWhiteSpace(voice.Title)
                || voice.Languages.Count == 0) throw new InvalidDataException();
            var portrait = new FileInfo(Cover(voice.Id));
            if (portrait.Length is <= 0 or > CoverImageCacheService.MaxCachedImageBytes) throw new InvalidDataException();
            using var input = portrait.OpenRead();
            _ = new JpegBitmapDecoder(input, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.Single();
            voice.CoverImage = $"coverimage/{voice.Id}";
            return VoiceMetadata.FromModel(voice);
        }).ToArray();
    }

    private static string Cover(string id) => Path.Combine(Directory, CoverImageCacheService.DirectoryName, id + ".jpg");

    private VoiceSearchItem Card(VoiceMetadata voice) => new()
    {
        Id = voice.VoiceId,
        Title = voice.Title,
        Description = voice.Description,
        AuthorName = voice.AuthorName,
        TaskCount = voice.TaskCount,
        Languages = voice.Languages,
        VoiceTag = voice.VoiceTag,
        CreatedAt = voice.CreatedAt,
        CoverUrl = Cover(voice.VoiceId),
        PreviewNeedsVoiceLookup = true,
        IsFavorite = voice == _voices[2] || voice == _voices[^1],
        IsApplied = voice == _voices[0]
    };

    internal SettingsViewModel Create(ResourceDictionary language)
    {
        var selected = _voices[0];
        var sample = _voices[2];
        var settings = new Settings
        {
            Guide = GuideProgress.Completed,
            AutoSelectVoice = true,
            VoiceId = selected.VoiceId,
            CachedVoice = selected.ToCachedVoice(),
            LanguageVoices =
            {
                [sample.Languages.Single()] = new VoiceProfile { VoiceId = sample.VoiceId, CachedVoice = sample.ToCachedVoice() },
                ["fr"] = new VoiceProfile()
            },
            FavoriteVoiceIds = [sample.VoiceId, _voices[^1].VoiceId],
            Speed = 0.9,
            Volume = 1.5,
            SelectedModel = "s2.1-pro",
            Normalize = true
        };
        return new SettingsViewModel(OfflineHost.Create(language), settings, null, null,
            previewAudioPlayerFactory: () => throw new InvalidOperationException())
        {
            SearchResults = _voices.Skip(1).Append(selected).Select(Card).ToList(),
            SearchResultCount = _voices.Length,
            SearchResultCountText = _voices.Length.ToString(),
            SearchTotalPages = 1,
            SearchPageLimitText = "1",
            HasSearched = true
        };
    }

    internal void ShowLookup(SettingsViewModel vm)
    {
        vm.BrowseMode = VoiceBrowseMode.ById;
        vm.VoiceIdInput = _voices[^1].VoiceId;
        vm.ByIdResults = [Card(_voices[^1])];
    }
}

// No host profile, HTTP client, clipboard or audio player is available here.
internal class OfflineHost : DispatchProxy
{
    private ResourceDictionary _language = null!;
    private readonly PluginMetaData _metadata = new();

    public OfflineHost()
    {
        // The host SDK owns the setter. Point only this simulated host at the copied fixtures.
        typeof(PluginMetaData).GetProperty(nameof(PluginMetaData.PluginCacheDirectoryPath))!
            .SetValue(_metadata, DemoVoices.Directory);
    }

    internal static IPluginContext Create(ResourceDictionary language)
    {
        var context = Create<IPluginContext, OfflineHost>();
        ((OfflineHost)context)._language = language;
        return context;
    }

    protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
    {
        "get_MetaData" => _metadata,
        "get_Logger" => NullLogger.Instance,
        "get_HttpService" => Create<IHttpService, OfflineHost>(),
        nameof(IPluginContext.GetTranslation) => _language[args![0]!] ?? args[0],
        _ => throw new InvalidOperationException("Unexpected host operation")
    };
}
