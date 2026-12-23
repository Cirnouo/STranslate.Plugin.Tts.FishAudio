namespace STranslate.Plugin.Tts.FishAudio.Configuration;

// These names are durable identities. New items default to pending, independent of display order.
internal enum GuideItem { Account, DefaultVoice, LanguagePresets, Model, Audio, Prosody, Generation }

internal sealed class GuideProgress
{
    internal static readonly IReadOnlyList<GuideItem> Order = Array.AsReadOnly<GuideItem>(
    [
        GuideItem.Account, GuideItem.DefaultVoice, GuideItem.LanguagePresets, GuideItem.Model,
        GuideItem.Audio, GuideItem.Prosody, GuideItem.Generation,
    ]);

    internal Dictionary<string, int> Items { get; } = Order.ToDictionary(item => item.ToString(), _ => 0, StringComparer.Ordinal);
    internal IEnumerable<GuideItem> Pending => Order.Where(item => Items[item.ToString()] == 0);
    internal void Complete(GuideItem item) => Items[item.ToString()] = 1;

    internal static GuideProgress Completed
    {
        get
        {
            var progress = new GuideProgress();
            foreach (var item in Order) progress.Complete(item);
            return progress;
        }
    }

    internal static GuideProgress UpgradeLegacy()
    {
        // Never infer completion of newly introduced items from a legacy cursor or skip.
        var progress = new GuideProgress();
        foreach (var item in new[] { GuideItem.Account, GuideItem.Model, GuideItem.Audio, GuideItem.Prosody, GuideItem.Generation })
            progress.Complete(item);
        return progress;
    }

    internal GuideProgress Copy()
    {
        var copy = new GuideProgress();
        foreach (var (key, value) in Items) copy.Items[key] = value;
        return copy;
    }

    internal bool Matches(GuideProgress other) => Items.Count == other.Items.Count &&
        Items.All(pair => other.Items.TryGetValue(pair.Key, out var value) && value == pair.Value);
}
