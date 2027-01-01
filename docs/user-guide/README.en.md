# Fish Audio TTS user guide

[Back to overview](../../.github/README.en.md) · [简体中文](README.md) · [繁體中文](README.zh-TW.md) · **English** · [日本語](README.ja.md) · [한국어](README.ko.md)

[Get started](#installation) · [Choose and manage voices](#voices) · [Models and costs](#playback-and-cost) · [Adjust speech](#configuration) · [Formats and networking](#audio-formats) · [Troubleshoot](#troubleshooting)

## 1. Get started

<a id="installation"></a>
### Install

In STranslate on Windows, open **Settings → Plugins → Marketplace**, search for **Fish Audio TTS**, and install it.

<a id="first-setup"></a>
### Complete a first reading

Search, ID lookup and public-sample previews work without a Key, but still need a connection. Speech synthesis and credit queries require a valid Fish Audio API Key.

When you first open settings for a new service, the guide highlights each section in turn. Edit the highlighted settings directly and collapse or expand the tips as needed. You can go back, move on or finish without entering a key or choosing a voice.

1. Create a key on the [official API Key page](https://fish.audio/app/developers/api-keys/) and paste it into **API Key** under **Account**. Keep it private and avoid extra spaces or line breaks. Select **Validate** to check the key.
2. Search under **Voice**. Select an avatar to hear a sample and the check mark to apply the voice. For a random voice, leave the selection empty or clear it.
3. Under **Language presets**, you can turn on **Auto-select voice** and choose **Default voice** → **Add language** to assign a voice to a language. Turning this off keeps your presets and uses only the default voice.
4. Choose a **Synthesis Model** and review the [cost](#playback-and-cost). If you applied a voice, select **Change** next to its name in the tip to change the default voice.
5. **Audio Output** defaults to MP3 at 128 kbps. Choose PCM for uncompressed audio. Opus starts with automatic bitrate selection.
6. Under **Prosody**, adjust speed and volume. The defaults of 1.00 and 0.00 dB keep the original speed and volume.
7. Under **Generation**, review latency mode, text normalization and context conditioning. You can keep the defaults for your first reading. Select **Finish**.

Return to STranslate and read a short sentence with **Fish Audio TTS** selected.

Each service saves its settings and guide progress separately. If you close settings, the guide resumes at the first unfinished tip. Select **Skip guide** and confirm to keep your edits and skip the remaining tips. Updates show only new, unfinished tips, even if you skipped an earlier guide. A duplicate service starts with the saved progress of the original.

### Optional: credits, manual installation and updates

Speech requires **Text to Speech**. Balance and voice access are optional.

We recommend a **Scoped** key with **Text to Speech**, [**Billing / Wallet Read**](https://docs.fish.audio/developer-guide/getting-started/api-keys-and-scopes) and **Voice Models → Read** enabled. A team owner or admin can enable balance access under **Customize → Billing & Compliance**. You can also create a **Classic** key with broader access.

To update an existing **Scoped** key, edit it in [API Keys](https://fish.audio/app/developers/api-keys/). Open **Customize → Billing & Compliance**, select **Billing / Wallet Read** and save.

The **API Key** card lists each missing permission on a separate row. Speech synthesis is required for validation. Balance and voice access are optional. Select the information icon at the right end of the first row for instructions covering the missing permissions. Follow the **API Keys** link, edit the current key, save and validate it again.

Without **Voice access**, the plugin retrieves public voices anonymously. Rate limits may be stricter. To use your key, select **Read** under **Customize → Voice Models**, save and validate again.

The plugin checks a correctly formatted key one second after you stop typing. Select **Validate** to check immediately. Success appears for four seconds. Opening settings checks the key silently if no result is available or the last result is at least 24 hours old. After an inconclusive check, wait one minute before reopening settings to retry.

The plugin checks every key at startup. Once it recognizes a Classic key, it skips permission checks when opening settings or finishing speech until the key changes or the service restarts. Manual validation remains available.

Use the refresh icon beside the balance to query it separately. Automatic balance checks at startup and after successful speech require a confirmed `billing:read` grant. Verify the key again after changing permissions.

The amount starts with `$` for US dollars (USD) and keeps the decimal places returned by Fish Audio, even for zero. The **Validate** button sits on the right in wide panels and below the description in narrow panels.

For manual installation, download `STranslate.Plugin.Tts.FishAudio.spkg` from [Releases](https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases), then import it through **Settings → Plugins → Install**.

Prefer stable STranslate; the verified compatibility baseline is v2.0.10. After an update, check your saved model, format and networking settings. See the [changelog](../../CHANGELOG.md) for changes.

The interface follows the host: Simplified Chinese, Traditional Chinese, English, Japanese, Korean, Russian or Turkish. There is no plugin language selector. Interface language differs from the languages a model can read; see the [official documentation](https://docs.fish.audio).

Select up to 262,144 UTF-8 bytes, including punctuation and markup. If the selection is too long, shorten it and try again. The current reading continues and the plugin sends none of the oversized text.

## 2. Choose and manage voices

<a id="voices"></a>
### Choose voices by language

Open **Default voice** next to **Voice** and select **Add language**. Selecting a language saves it immediately with a random voice. You can apply any voice, regardless of its language label. Select × on the card to return to random, or × in the menu to remove the preset.

**Auto-select voice** is on by default. Turn it off under **Misc** to hide the menu and use the default voice for all readings. Your presets stay saved. To turn it back on, go to **Misc** or use the switch in the **Language presets** tip during the guide.

The plugin identifies the language locally from the beginning of the text and uses one voice for the entire reading. Simplified and Traditional Chinese share one preset. Unknown languages and languages without a preset use the default voice. A random preset stays random. When you upgrade, your existing voice becomes the default.

The plugin loads the language detection model only when automatic selection is on and you have at least one preset. It prepares the model in the background. If you start reading right away, there may be a short wait.

### Find a voice through three entry points

A voice selects timbre; a model selects the synthesis engine. A voice's community “Model ID” identifies that voice asset, not an engine such as `s2.1-pro`.

| Tab | Action |
|---|---|
| **Search** | Enter a name, then click search or press Enter. |
| **By ID** | Copy an ID from the [official community](https://fish.audio/app/discovery) or a card title. Paste the ID alone, not a URL. Click the magnifier or press Enter to look it up, then click **Apply** on its result. |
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

Likes are saved on this computer, survive restart and are independent of your Fish Audio account. You can save up to 300. Remove one before adding another at the limit. Cached public voice cards can appear right after restart. After an upgrade or a full plugin cache clear, some cards may show only a Voice ID while offline. Open Likes when back online to refresh the current page as needed. To preview a voice, click Play to fetch its sample over the network. A failed lookup leaves the liked voice saved.

Newly liked voices appear first. Unlike and like a voice again to return it to the front; the order survives restart. Adding a Like from a later page keeps you on that page. Return to page one to see the newest addition.

In Search and Likes, use `‹` / `›` or enter a page number and press Enter or leave the field. Search totals can be estimates. If Fish Audio omits the total, the count covers only this page. Some pages may be unavailable. Try a more specific name to narrow the results.

Use the arrow beside the count to hide the list without losing your place. **Clear results** cancels the current search and removes its list. It keeps your search text, options, presets and Likes, and lets a playing sample finish.

Once a sample is playing from any card, Apply/Clear, Like/Unlike, queries, paging, panel changes and Key edits keep it playing. A matching card that appears again shows current progress and can Stop, even if sample information is temporarily missing. Playback ends with the sample, manual Stop, another preview, a playback failure or closing the plugin. While a sample is still loading, changing selection or the Key, or removing its source card, cancels that loading operation; click Preview again when needed.

## 3. Models and costs

<a id="playback-and-cost"></a>
### Confirm the model and your eligibility

Account registration, credits, capabilities and billing follow the [official documentation](https://docs.fish.audio) and [API pricing](https://docs.fish.audio/developer-guide/models-pricing/pricing-and-rate-limits).

New services use `s3-pro`. You can also select `drama-3`, `s2.1-pro` or `s2-pro`.

Paid models use credits at official rates. Deductions can lag, and the plugin has no hard spending limit. Voice previews play existing samples without running synthesis.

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

Long text can start playing before the full synthesis finishes. Emotion, pronunciation and speaker markup depend on model support; complex or unclosed markup can delay the start. See the [official documentation](https://docs.fish.audio) for syntax. The plugin is not a complete markup editor.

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
| Search, voice details, credits, preview samples | STranslate host HTTP networking. |
| Speech synthesis | Windows system default networking/proxy; the connection must permit HTTPS. |

There is no separate proxy switch or address field in the plugin. If Fish Audio is unreachable or search works while speech fails, check host networking and Windows system networking/proxy separately, make sure the proxy service is running and the firewall permits HTTPS, then check model/account permissions. Retry manually after fixing the cause. Do not delete settings or liked voices to repair a temporary connection failure.

## 6. Troubleshoot and recover

Check a rejected key. If verification is inconclusive, check the connection and account restrictions. For troubleshooting, increase the log level in STranslate Settings → About and filter for `STranslate.Plugin.Tts.FishAudio`. Remove sensitive data before sharing.

<a id="troubleshooting"></a>
### Keys, connection and playback

| Symptom | Next action |
|---|---|
| Search fails after entering a Key | Copy a valid key from the official page without extra whitespace/newlines, or clear the key to browse public voices. Synthesis and credits still require a valid key. |
| Changing the Key stops a lookup or loading | Old queries and previews still loading are canceled; an already playing sample continues. Existing voices, selection and likes stay. Later queries use the new key; start a new lookup or preview when needed. |
| Key editing is temporarily locked | Wait for the current speech or credit request to finish. |
| Balance unavailable | Check Billing / Wallet Read and network access, then select the refresh icon beside the balance. |
| Search works, speech fails | Check [both connections](#network-and-proxy), then model availability and account permissions. |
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
| A liked voice shows only its ID | That voice still needs a detail lookup. Check the host connection and reopen Likes after a short wait. Its saved ID remains available for removal. |
| Copying a Voice ID fails | Wait briefly and try the title again. If it still fails, copy the ID from the voice's [official community page](https://fish.audio/app/discovery). |
| A number returns to its old value | Enter a value within the [table's range](#configuration) and press Enter. Esc cancels an edit. |
| A save error repeats | Reopen settings to check the saved value. If the problem persists, report the error and steps. Keep your configuration. |
| Cards missing / no more pages | Expand the list first; if search is limited, use a more specific name. |
| Preview fails / no sample | Check host networking and look up the voice again. An unavailable sample is not replaced by synthesized audio. |

### Less frequent settings questions

- Loudness and bitrate follow the model and output format. Return to a supported choice to restore their saved values.
- An old Top P of zero becomes 0.05; Temperature zero remains valid. No reset is needed.
- **Clear cache** removes covers only, keeping selection and liked voices. Downloading covers again afterward is expected.

Do not delete settings or liked voices to repair a temporary connection failure. For unresolved problems, open an [issue](https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/issues) with plugin/host/Windows versions, steps, model, format, network conditions and sanitized errors. Exclude API Keys, complete signed URLs, proxy passwords and private text. Development and contribution guidance is in [CONTRIBUTING](../../.github/CONTRIBUTING.md).
