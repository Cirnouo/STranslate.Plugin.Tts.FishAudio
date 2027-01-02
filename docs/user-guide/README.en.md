# Fish Audio TTS user guide

[Back to overview](../../.github/README.en.md) · [简体中文](README.md) · [繁體中文](README.zh-TW.md) · **English** · [日本語](README.ja.md) · [한국어](README.ko.md)

[Get started](#installation) · [Create an API key](#api-key) · [Choose and manage voices](#voices) · [Models and costs](#playback-and-cost) · [Adjust speech](#configuration) · [Formats and networking](#audio-formats) · [Troubleshoot](#troubleshooting)

## 1. Get started

<a id="installation"></a>
### Install

In STranslate on Windows, open **Settings → Plugins → Marketplace**, search for **Fish Audio TTS**, and install it.

<a id="api-key"></a>
### Create an API key and choose permissions

You can search public voices, look up IDs and preview samples online without a key. To read your own text aloud, create a Fish Audio key. If you already have one, [validate it in the plugin](#first-setup).

1. Sign in to [API Keys on fish.audio](https://fish.audio/app/developers/api-keys/), check the selected team and click **Create API Key**. If you cannot find Text to Speech, check the site. The key creation page on fish.ai does not offer this permission.
2. Choose **Scoped**. If the permissions are collapsed, click **Customize**. For speech alone, select **Inference → Text to Speech**. Add either optional permission below if you need it.
3. You can set a spending limit and expiration date for this key. Click **Create**, copy the entire key and store it securely. **You can only see it once.** Keep it out of screenshots and issue reports.

| Feature and permission in Fish Audio | Without this permission |
|---|---|
| **Speech synthesis (required)**<br>Inference → Text to Speech (`tts:write`) | Validation fails and the plugin cannot read aloud. |
| **Voice access (optional)**<br>Voice Models → Read (`models:read`) | Only anonymous access to public voices is available. Rate limits may be stricter. |
| **Balance checks (optional)**<br>Billing & Compliance → Billing / Wallet Read (`billing:read`) | You can still read aloud, but the plugin cannot show your balance. Only a team owner or admin can grant this permission. |

**If your key lacks a permission**, select the info icon beside the first missing permission on the **API Key** card. In the same team's [API Keys](https://fish.audio/app/developers/api-keys/), find the **Scoped** key, click **Edit**, add the permissions you need and click **Save changes**. Return to the plugin and select **Validate**.

Existing **Classic** keys also work. They have broader access and their permissions cannot be edited individually. See [Fish Audio's guide to permissions and spending limits](https://docs.fish.audio/developer-guide/getting-started/api-keys-and-scopes).

<a id="first-setup"></a>
### Complete a first reading

When you first open settings for a new service, the guide highlights each section in turn. Edit the highlighted settings directly and collapse or expand the tips as needed. You can go back, move on or finish without entering a key or choosing a voice.

1. Paste the complete key into **Account → API Key** without extra spaces or line breaks. The plugin checks a correctly formatted key one second after you stop typing. Select **Validate** to check immediately. Continue if only **Balance checks** or **Voice access** are missing.
2. Search under **Voice**. Select an avatar to hear a sample and the check mark to apply the voice. For a random voice, leave the selection empty or clear it.
3. For your first reading, select **Next** on the **Language presets (experimental)** step. After you [add a preset](#voices), the plugin selects a voice based on the language of the opening words. Language detection can be wrong and delay playback.
4. Choose a **Synthesis Model** and review the [cost](#playback-and-cost). If you applied a voice, select **Change** next to its name in the tip to change the default voice.
5. **Audio Output** defaults to MP3 at 128 kbps. Choose PCM for uncompressed audio. Opus starts with automatic bitrate selection.
6. Under **Prosody**, adjust speed and volume. The defaults of 1.00 and 0.00 dB keep the original speed and volume.
7. Under **Generation**, review latency mode, text normalization and context conditioning. You can keep the defaults for your first reading. Select **Finish**.

Return to STranslate and read a short sentence with **Fish Audio TTS** selected.

Each service saves its settings and guide progress separately. If you close settings, the guide resumes at the first unfinished tip. Select **Skip guide** and confirm to keep your edits and skip the remaining tips. Updates show only new, unfinished tips, even if you skipped an earlier guide. A duplicate service starts with the saved progress of the original.

### Optional: credits, manual installation and updates

**Validate** checks the key and its permissions without synthesizing speech or querying your balance. The plugin checks your key at startup. Opening settings triggers a background check if the result is missing or at least 24 hours old. If the check is inconclusive, reopen settings after one minute. Once the plugin recognizes a Classic key, it skips permission checks on opening settings and after speech until the key changes or the service restarts. You can still validate manually.

With **Billing / Wallet Read**, select the refresh button beside your balance to check your API credit in USD. The plugin also checks it at startup and after successful speech. If the permission is missing, the button is hidden. [Update permissions and validate again](#api-key) to restore it.

For manual installation, download `STranslate.Plugin.Tts.FishAudio.spkg` from [Releases](https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases), then import it through **Settings → Plugins → Install**.

Prefer stable STranslate; the verified compatibility baseline is v2.0.10. After an update, check your saved model, format and networking settings. See the [changelog](../../CHANGELOG.md) for changes.

The interface follows the host: Simplified Chinese, Traditional Chinese, English, Japanese, Korean, Russian or Turkish. There is no plugin language selector. Interface language differs from the languages a model can read; see the [official documentation](https://docs.fish.audio/developer-guide/models-pricing/models-overview).

## 2. Choose and manage voices

<a id="voices"></a>
### Choose voices by language

Open **Default voice** next to **Voice** and select **Add language**. Selecting a language saves it immediately with a random voice. You can apply any voice, regardless of its language label. Select × on the card to return to random, or × in the menu to remove the preset.

**Auto-select voice (experimental)** is on by default. With presets, the plugin checks the language before reading, so playback starts a little later. It can misidentify the language, especially in short or multilingual text. To use one voice every time, turn this setting off under **Misc** and apply a default voice. The menu disappears and your presets stay saved. You can turn the feature back on under **Misc** or in the guide.

The plugin identifies the language locally from the beginning of the text and uses one voice for the entire reading. Simplified and Traditional Chinese share one preset. Unknown languages and languages without a preset use the default voice. A random preset stays random. When you upgrade, your existing voice becomes the default.

The plugin loads the language detection model only when automatic selection is on and you have at least one preset. It prepares the model in the background. If you start reading right away, there may be a short wait.

### Find a voice through three entry points

A voice selects timbre; a model selects the synthesis engine. A voice's community “Model ID” identifies that voice asset, not an engine such as `s2.1-pro`.

| Tab | Action |
|---|---|
| **Search** | Enter a name, then click search or press Enter. |
| **By ID** | Copy an ID from the [voice library](https://fish.audio/app/voice-library/) or a card title. Paste the ID alone, not a URL. Click the magnifier or press Enter to look it up, then click **Apply** on its result. |
| **Likes** | Open locally saved voices. Cached public voice cards can appear immediately. |

| To do this | Action |
|---|---|
| Hear a sample | Hover over a voice card and click Play on its avatar. During loading or playback, click the square to cancel or stop; it stays available after the pointer leaves. The avatar remains visible beneath the translucent control. After playback ends, Play appears only while the card is hovered. Preview plays an existing public sample without applying the voice or synthesizing your text. |
| Use the voice for reading | Click the tick, **Apply**. To return to random voice, click the cross, **Clear**. Your model and liked voices remain. Random voice does not mean free. |
| Save it for later | Click Like or Unlike to save or remove a voice. Removing it does not clear the voice currently in use. A random voice has no fixed ID to save. |
| Copy its Voice ID | Click the **card title** or the copy icon beside it to copy the full ID. |

A blue icon beside the title indicates a male voice and a pink icon indicates a female voice. Both reflect Fish Audio tags. You can still use voices with no clear tag.

Open **Search adjustments** and choose one or more languages. Select **All** or deselect the last language to remove this filter. Selecting every language individually still limits the search to the listed languages. Fish Audio determines how they combine. Choose **Relevance first**, **Most used first**, or **Newest first**.

Under **Tag**, choose **Male** or **Female** to have Fish Audio filter voices before paging. **All** is the default. This filter leaves By ID and Likes unchanged.

When search options are collapsed, chips beside the funnel icon show your selections. Select **+N** to see the remaining conditions in a pop-up without moving the results. To remove a filter, click the **×** on the right side of its chip below the search box or in the pop-up. Results stay unchanged until you search again.

Changing languages, tags or sort order keeps the current results. Click the magnifier or press Enter in the search field to search from page one with your latest choices. Click **Search adjustments** again or press Esc to collapse the options. Your choices last for this settings session. If the search fails, the previous list and page stay in place. Paging always uses the last successful search.

Search, By ID, Likes and the selected voice use the same language labels in a separate single-line row: a flag plus a name in the interface language. Wider cards show more labels, with no fixed limit of three; click `+N` to open exactly the remaining N languages in a popup. Names stay visible; only a first label whose full name cannot fit is shortened with an ellipsis (hover for its full name). Missing language metadata hides the row. Labels come from Fish Audio voice metadata, not a fixed synthesis-language whitelist, speaker nationality or a complete account of the engine's language capabilities. Unknown language codes keep their text with a generic icon.

The lower-right date uses your system time zone (`yyyy-MM-dd`); hover for the complete timestamp and UTC offset. Missing or invalid dates show `—`.

The card shows the first nonblank line of the voice description. A trailing `…` means there is more. Hover over the description to read the full text. Empty descriptions take up no space.

Each Fish Audio service has its own Likes list. Existing services keep a copy of your previous likes when you upgrade. Adding a service starts an empty list. Duplicating a saved service copies its likes, and you can then edit the two lists independently.

Likes are saved on this computer, survive restart and are independent of your Fish Audio account. You can save up to 300. Remove one before adding another at the limit. Cached public voice cards can appear right after restart. Offline, a voice without cached details may show only its ID. Open Likes when back online to refresh the current page as needed. To preview a voice, click Play to fetch its sample over the network. A failed lookup leaves the liked voice saved.

Newly liked voices appear first. Unlike and like a voice again to return it to the front; the order survives restart. Adding a Like from a later page keeps you on that page. Return to page one to see the newest addition.

In Search and Likes, use `‹` / `›` or enter a page number and press Enter or leave the field. Search totals can be estimates. If Fish Audio omits the total, the count covers only this page. Some pages may be unavailable. Try a more specific name to narrow the results.

Use the arrow beside the count to hide the list without losing your place. **Clear results** cancels the current search and removes its list. It keeps your search text, options, presets and Likes, and lets a playing sample finish.

Once a sample is playing from any card, Apply/Clear, Like/Unlike, queries, paging, panel changes and Key edits keep it playing. A matching card that appears again shows current progress and can Stop, even if sample information is temporarily missing. Playback ends when the sample finishes, you stop it, you start another preview, you leave a voice step in the guide, playback fails or the plugin closes. While a sample is still loading, changing selection or the Key, or removing its source card, cancels that loading operation; click Preview again when needed.

## 3. Models and costs

<a id="playback-and-cost"></a>
### Confirm the model and your eligibility

Check your API credit in [API Billing](https://fish.audio/app/developers/billing/) and review [pricing and limits](https://docs.fish.audio/developer-guide/models-pricing/pricing-and-rate-limits) before reading aloud. Fish Audio Plus and Pro web app credits do not cover API requests.

New services use `s3-pro`. You can also select `drama-3`, `s2.1-pro` or `s2-pro`.

All four models charge by the UTF-8 byte length of the text, including spaces, punctuation and tags. The plugin sends the entire selection at once. Charges can appear later. The plugin has no spending limit of its own. You can set one when creating the key, but requests already in progress may take you slightly over it. To hear a voice without synthesizing text, select its avatar to play an existing sample.

Select up to 262,144 UTF-8 bytes, including punctuation and markup. If the selection is too long, shorten it and try again. The current reading continues and the plugin sends none of the oversized text.

At startup, the plugin applies upgrades in version order, then checks each setting. It keeps valid choices and restores defaults for invalid ones. A missing or unsupported model returns to `s3-pro` after the change is saved. Check the model and price before reading aloud.

### Stop, replace and check credits

Stopping in STranslate or starting new speech cancels the previous playback. New speech waits for the old output to be released. Closing or reloading the plugin also stops its playback. Running speech uses its starting settings; later changes apply next time.

**Stopping does not guarantee zero charges.**

The provider may already have generated or charged for audio. A disconnect, timeout or playback error does not automatically trigger another synthesis or a model switch; decide whether to retry after fixing the cause. Balance updates can lag; an old balance is not a cost safeguard. Server queues, model generation and networking affect when audio starts.

## 4. Adjust speech

<a id="configuration"></a>
### Four everyday controls

Edits save automatically. These are new-configuration defaults; change one setting at a time to compare the result.

| Setting | Default | Range | Effect |
|---|---|---|---|
| Speed | 1.0 | 0.5–2.0 | Makes speech slower or faster. |
| Volume | 0 dB | -10–+10 dB | Changes synthesis gain; 0 dB means no gain change, not mute. |
| Expressiveness (Temperature) | 0.7 | 0–1 | Higher is more varied, lower more consistent; zero is valid. |
| Diversity (Top P) | 0.7 | 0.05–1 | Adjusts sampling diversity; this is the plugin's allowed range. |

S3 Pro manages sampling on the server. The two sampling sliders are disabled and your values are retained.

Click the slider track or drag the thumb to adjust a value. For finer control, focus the slider and use the arrow keys to change the value by 0.01 at a time. The read-only number beside the slider shows two decimal places. The mouse wheel scrolls the page.

### Other options

| Option | Default and use |
|---|---|
| Normalize Loudness | On. Shown only for `s3-pro`, `s2.1-pro` and `s2-pro`. Other models hide it while keeping the value; returning restores it. |
| Latency Mode | Balanced by default. Quality First and Low Latency are also available. |
| Text Normalization | On by default to make numbers and units easier to read aloud. |
| Context Conditioning | On by default. Earlier passages in the same request help keep the voice consistent. |

Playback can start while audio is still arriving. The plugin sends markup as written. Support varies by model. See [emotion cues](https://docs.fish.audio/developer-guide/core-features/emotions) and [pronunciation controls](https://docs.fish.audio/developer-guide/core-features/fine-grained-control) for syntax.

## 5. Choose formats and configure networking

<a id="audio-formats"></a>
<a id="pcm-or-mp3"></a>
### PCM, MP3 or Opus?

| Format | When to choose it |
|---|---|
| PCM | Uncompressed audio avoids compression artifacts and uses the most data. |
| MP3 | Widely supported. Choose 192, 128 or 64 kbps. The default is 128 kbps. Higher rates usually preserve more detail and use more data. |
| Opus | Usually uses less data than MP3 for similar speech quality. Auto lets Fish Audio choose the bitrate by default. You can also choose 64, 48, 32 or 24 kbps. |

Upgrading keeps your supported format and valid MP3 bitrate. The plugin remembers MP3 and Opus bitrates separately. PCM hides both controls.

If Opus fails to play, try MP3. Reading again starts a new synthesis request and may incur another charge. Stopping playback cannot recall the full text already submitted.

<a id="network-and-proxy"></a>
### Check the two connections separately

Voice browsing, previews and formal synthesis have separate connection requirements. Saved card details can appear offline. Refreshing details and downloading a sample require the host's network connection.

| Feature | Network settings used |
|---|---|
| API key validation, search, voice details, credits, preview samples | STranslate host HTTP networking. |
| Speech synthesis | Windows system default networking/proxy; the connection must permit HTTPS. |

There is no separate proxy switch or address field in the plugin. If Fish Audio is unreachable or search works while speech fails, check host networking and Windows system networking/proxy separately, make sure the proxy service is running and the firewall permits HTTPS, then check model/account permissions. Retry manually after fixing the cause. Do not delete settings or liked voices to repair a temporary connection failure.

## 6. Troubleshoot and recover

Check a rejected key. If verification is inconclusive, check the connection and account restrictions. For troubleshooting, increase the log level in STranslate Settings → About and filter for `STranslate.Plugin.Tts.FishAudio`. Remove sensitive data before sharing.

<a id="troubleshooting"></a>
### Keys, connection and playback

| Symptom | Next action |
|---|---|
| Key rejected or lost | Check that you pasted the whole key and that it has not expired or been revoked. If you no longer have it, [create a new key](#api-key) and update the plugin. |
| Speech synthesis permission missing | Enable **Text to Speech** on your key, save and validate again. See [permissions](#api-key). |
| Changing the Key stops a lookup or loading | Old queries and previews still loading are canceled; an already playing sample continues. Existing voices, selection and likes stay. Later queries use the new key; start a new lookup or preview when needed. |
| API Key field temporarily locked | Wait for speech, key validation or a balance check to finish. |
| Balance unavailable | If the refresh button is missing, [check the permission and validate again](#api-key). If it is visible, check host networking and select refresh. |
| Search or preview works but speech fails | Public voices allow anonymous access. Validate your key, then check [API credit and key spending limits](#playback-and-cost), model availability and [both connections](#network-and-proxy). |
| A setting returns to its default at startup | The plugin resets each invalid setting independently and keeps your valid choices. If changes do not save, check whether the service settings are read-only. |
| Long wait before audio | Check system networking and the output device, and compare PCM and MP3. Model generation and server queues can also affect startup. |
| Speech synthesis interrupted | If the stream fails after PCM playback starts, the plugin tries to finish the audio already received. The ending may be missing. You can stop at any time. There is no automatic retry. |
| Silent or interrupted audio | Check Windows output selection, system/app volume and device connection. Fix the cause, then decide whether to retry manually. Volume 0 dB is not mute. |
| Charges after stopping / balance unchanged | Stopping does not reverse provider charges. Wait and refresh the balance, then check the official bill; see [cost limits](#playback-and-cost). |

<a id="voices-favorites-and-saving"></a>

### Voices, liked voices and saving

| Symptom | Next action |
|---|---|
| ID paste rejected | Copy the ID alone without a URL or extra text. Look it up after pasting, then apply. |
| ID lookup error disappears | Errors clear after five seconds, or when you edit the ID or start another lookup. Clearing does not mean the lookup succeeded. Check the ID or connection, look it up again, then apply the result. |
| ID found but selection unchanged | Click the result's tick, **Apply**. Preview and Like do not apply it. |
| Cannot add a liked voice | At 300, remove one first. Otherwise retry saving; if the error repeats, keep your existing liked voices and report the error and steps. |
| The Likes list fails to load | Select **Reload** to try again. Keep your saved list. |
| A liked voice shows only its ID | That voice still needs a detail lookup. Check the host connection and reopen Likes after a short wait. Its saved ID remains available for removal. |
| Copying a Voice ID fails | Wait briefly and try the title again. If it still fails, copy the ID from its listing in the [voice library](https://fish.audio/app/voice-library/). |
| Cannot edit the number beside a slider | The number is read-only. Focus the slider and use the arrow keys to adjust it by 0.01. See the [control ranges](#configuration). |
| A save error repeats | Reopen settings to check the saved value. If the problem persists, report the error and steps. Keep your configuration. |
| Cards missing / no more pages | Expand the list first; if search is limited, use a more specific name. |
| Preview fails / no sample | Check host networking and look up the voice again. An unavailable sample is not replaced by synthesized audio. |

### Less frequent settings questions

- Loudness and bitrate follow the model and output format. Return to a supported choice to restore their saved values.
- An old Top P of zero becomes 0.05; Temperature zero remains valid. No reset is needed.
- **Clear cache** removes covers only, keeping selection and liked voices. Downloading covers again afterward is expected.

Do not delete settings or liked voices to repair a temporary connection failure. For unresolved problems, open an [issue](https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/issues) with plugin/host/Windows versions, steps, model, format, network conditions and sanitized errors. Exclude API Keys, complete signed URLs, proxy passwords and private text. Development and contribution guidance is in [CONTRIBUTING](../../.github/CONTRIBUTING.md).
