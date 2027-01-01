<div align="center">
  <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio"><img src="../docs/assets/icon.svg" alt="Fish Audio TTS" width="88" height="88" /></a>
  <h1>Fish Audio TTS</h1>
  <p><b>Listen to the original or the translation in <a href="https://github.com/ZGGSONG/STranslate">STranslate</a> with a voice you choose.</b></p>
  <p><a href="../README.md">简体中文</a> · <a href="README.zh-TW.md">繁體中文</a> · <b>English</b> · <a href="README.ja.md">日本語</a> · <a href="README.ko.md">한국어</a> · <a href="README.ru.md">Русский</a> · <a href="README.tr.md">Türkçe</a></p>
  <p>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases"><img alt="Release" src="https://img.shields.io/github/v/release/Cirnouo/STranslate.Plugin.Tts.FishAudio?label=Release&amp;color=67ac09" /></a>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/Cirnouo/STranslate.Plugin.Tts.FishAudio/total?label=Downloads&amp;color=007ec6" /></a>
    <a href="https://app.codecov.io/gh/Cirnouo/STranslate.Plugin.Tts.FishAudio"><img alt="Codecov" src="https://img.shields.io/codecov/c/github/Cirnouo/STranslate.Plugin.Tts.FishAudio/main?label=Codecov&amp;logo=codecov&amp;logoColor=FF0077" /></a>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/actions/workflows/validation.yml"><img alt="CI" src="https://img.shields.io/github/actions/workflow/status/Cirnouo/STranslate.Plugin.Tts.FishAudio/validation.yml?branch=main&amp;label=CI&amp;logo=github&amp;logoColor=white" /></a>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/actions/workflows/codeql.yml"><img alt="CodeQL" src="https://img.shields.io/github/actions/workflow/status/Cirnouo/STranslate.Plugin.Tts.FishAudio/codeql.yml?branch=main&amp;label=CodeQL&amp;logo=github&amp;logoColor=white" /></a>
    <a href="../LICENSE"><img alt="License" src="https://img.shields.io/github/license/Cirnouo/STranslate.Plugin.Tts.FishAudio?label=License" /></a>
  </p>
  <a href="../docs/assets/en/voices.png#gh-light-mode-only">
    <picture>
      <source media="(max-width: 640px)" srcset="../docs/assets/en/discover-narrow.png" />
      <img src="../docs/assets/en/discover.png" width="100%" alt="Selected voice, search results, language tags and sample playback in light and dark themes." />
    </picture>
  </a>
  <a href="../docs/assets/en/voices-dark.png#gh-dark-mode-only">
    <picture>
      <source media="(max-width: 640px)" srcset="../docs/assets/en/discover-narrow-dark.png" />
      <img src="../docs/assets/en/discover-dark.png" width="100%" alt="Selected voice, search results, language tags and sample playback in light and dark themes." />
    </picture>
  </a>
  <p><a href="#installation">Install</a> · <a href="#how-to-use">How to use</a> · <a href="../docs/user-guide/README.en.md">User guide</a> · <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases">Releases</a></p>
</div>

## Features

<a href="../docs/assets/en/voices.svg#gh-light-mode-only"><img align="right" width="41%" src="../docs/assets/en/voices.svg" alt="Community voices" /></a>
<a href="../docs/assets/en/voices-dark.svg#gh-dark-mode-only"><img align="right" width="41%" src="../docs/assets/en/voices-dark.svg" alt="Community voices" /></a>

- **Voice discovery**  Search the Fish Audio community library by name and filter by language and voice tag. Browse pages of samples, from narration to character voices. Use an ID to select the right voice when names match, and save favorites on this device.
- **Automatic voice selection**  The plugin detects the language from the opening words and uses the matching preset for the entire reading. If there’s no match, it uses the default voice.
- **Streaming speech**  The plugin submits the entire text in one request and plays audio as it arrives. You can listen before the entire text is ready. Context conditioning uses earlier chunks from the current reading.
- **Synthesis controls**  Choose a model and adjust speed, volume and latency. Some models also support loudness normalization, expressiveness and diversity.
- **Interface languages**  Follows STranslate and supports 简体中文, 繁體中文, English, 日本語, 한국어, Русский and Türkçe.

<br clear="both" />

> [!IMPORTANT]
> New services use S3 Pro. At startup, the plugin also restores this default if the saved model is missing or invalid. Synthesis may incur charges. [Pricing and limits](https://docs.fish.audio/developer-guide/models-pricing/pricing-and-rate-limits)

## Installation

### Plugin marketplace (recommended)

In STranslate for Windows, open **Settings → Plugins → Marketplace**. Search for **Fish Audio TTS** and install it.

### Manual installation

Download `STranslate.Plugin.Tts.FishAudio.spkg` from [Releases](https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases) and import it under **Settings → Plugins → Install**.


<a name="quick-start"></a>

## How to use

<table>
  <thead>
    <tr><th width="33%">Search and filter</th><th width="33%">Preview a sample</th><th width="33%">Like and apply</th></tr>
  </thead>
  <tbody>
    <tr>
      <td valign="top">Type a name, choose any language, voice tag or sort order you want, then press Enter.</td>
      <td valign="top">Click a portrait to listen or the square to stop. Playing a new sample stops the previous one.</td>
      <td valign="top">Click the heart to save a voice. Click the check mark to apply it and update the top card.</td>
    </tr>
    <tr>
      <td><a href="../docs/assets/en/voices.png#gh-light-mode-only"><img src="../docs/assets/en/by-name.png" alt="Search and filter" width="100%" /></a><a href="../docs/assets/en/voices-dark.png#gh-dark-mode-only"><img src="../docs/assets/en/by-name-dark.png" alt="Search and filter" width="100%" /></a></td>
      <td><a href="../docs/assets/en/voices.png#gh-light-mode-only"><img src="../docs/assets/en/sample.png" alt="Preview a sample · Furina" width="100%" /></a><a href="../docs/assets/en/voices-dark.png#gh-dark-mode-only"><img src="../docs/assets/en/sample-dark.png" alt="Preview a sample · Furina" width="100%" /></a></td>
      <td><a href="../docs/assets/en/voices.png#gh-light-mode-only"><img src="../docs/assets/en/actions.png" alt="Like and apply" width="100%" /></a><a href="../docs/assets/en/voices-dark.png#gh-dark-mode-only"><img src="../docs/assets/en/actions-dark.png" alt="Like and apply" width="100%" /></a></td>
    </tr>
  </tbody>
</table>

<table>
  <thead>
    <tr><th width="100%">Language presets</th></tr>
  </thead>
  <tbody>
    <tr><td align="center">At the top right of “Voice”, select “Default voice”, then “Add language”. Choose a voice for each language.<br><br><a href="../docs/assets/en/language-presets.png#gh-light-mode-only"><img src="../docs/assets/en/language-presets.png" alt="Open voice menu with the default voice, Furina for English, a random voice for French and Add language." width="100%" /></a><a href="../docs/assets/en/language-presets-dark.png#gh-dark-mode-only"><img src="../docs/assets/en/language-presets-dark.png" alt="Open voice menu with the default voice, Furina for English, a random voice for French and Add language." width="100%" /></a></td></tr>
  </tbody>
</table>

<table>
  <thead>
    <tr><th width="44%">Look up an ID</th><th width="56%">Generation</th></tr>
  </thead>
  <tbody>
    <tr>
      <td valign="top">Paste a voice ID and press Enter. Check the name and author, then click the check mark.<br><br><a href="../docs/assets/en/by-id.png#gh-light-mode-only"><img src="../docs/assets/en/by-id.png" alt="Look up an ID · 神尾观铃" width="100%" /></a><a href="../docs/assets/en/by-id-dark.png#gh-dark-mode-only"><img src="../docs/assets/en/by-id-dark.png" alt="Look up an ID · 神尾观铃" width="100%" /></a></td>
      <td valign="top" rowspan="3">With <code>s2.1-pro</code> selected, adjust expressiveness, diversity and latency mode. Turn text normalization and context conditioning on or off as needed.<br><br><a href="../docs/assets/en/generation.png#gh-light-mode-only"><img src="../docs/assets/en/generation.png" alt="Generation" width="100%" /></a><a href="../docs/assets/en/generation-dark.png#gh-dark-mode-only"><img src="../docs/assets/en/generation-dark.png" alt="Generation" width="100%" /></a></td>
    </tr>
    <tr><th>Speed and volume</th></tr>
    <tr><td valign="top">Drag a slider or focus it and use the arrow keys. Set volume to 0 dB to keep the original level.<br><br><a href="../docs/assets/en/pace.png#gh-light-mode-only"><img src="../docs/assets/en/pace.png" alt="Speed and volume" width="100%" /></a><a href="../docs/assets/en/pace-dark.png#gh-dark-mode-only"><img src="../docs/assets/en/pace-dark.png" alt="Speed and volume" width="100%" /></a></td></tr>
  </tbody>
</table>

<details>
<summary>Voice IDs for the characters shown</summary>

The examples combine Fish Audio community listings in a custom order. Language tags come from each listing. Paste an ID below into the ID tab to find that voice. Check availability and terms on the listing before use.

| Public voice | Voice ID |
| --- | --- |
| [Itoshi Rin](https://fish.audio/m/70f4bab034954cc186cab3a69fe3fd2a/) | `70f4bab034954cc186cab3a69fe3fd2a` |
| [Jinx (Arcane)](https://fish.audio/m/57e78bcdc2c74b1a92ae73ebb9ef4e34/) | `57e78bcdc2c74b1a92ae73ebb9ef4e34` |
| [Furina](https://fish.audio/m/25d0790c4c7a4064b67cff578d05c872/) | `25d0790c4c7a4064b67cff578d05c872` |
| [初音ミク](https://fish.audio/m/c382e8ca42b147c0937332d6072e1510/) | `c382e8ca42b147c0937332d6072e1510` |
| [GOJO](https://fish.audio/m/1f77c768ee8b4606b5bd35fd041c63a6/) | `1f77c768ee8b4606b5bd35fd041c63a6` |
| [神尾观铃](https://fish.audio/m/20967b3d497045b78e992924f2f05488/) | `20967b3d497045b78e992924f2f05488` |

</details>

### Read aloud with the selected voice

New services show the full guide when you first open settings. After an update, you’ll see only new tips you haven’t finished. You can edit the highlighted settings directly and collapse the tips.

You can move between steps and finish without a key or voice. Close settings to resume later, or skip the guide after confirmation. Reading aloud requires a valid API key.

> [!TIP]
> We recommend a **Scoped** key with **Text to Speech**, [**Billing / Wallet Read**](https://docs.fish.audio/developer-guide/getting-started/api-keys-and-scopes) and **Voice Models → Read** enabled. A team owner or admin can enable balance access under **Customize → Billing & Compliance**. You can also create a **Classic** key with broader access.

1. Paste your [Fish Audio API Key](https://fish.audio/app/developers/api-keys/) under **Account**. Wait for automatic validation or select **Validate** to check immediately.<br>
   Speech requires **Text to Speech**. Balance and voice access are optional.
2. Under **Voice**, select the check mark to apply a voice. Previewing and liking it are optional.
3. Under **Language presets**, you can turn on **Auto-select voice** and choose **Default voice** → **Add language** to assign a voice to a language.
4. Choose a **Synthesis Model** and check [model access and costs](../docs/user-guide/README.en.md#playback-and-cost). Paid models require sufficient API credits.
5. **Audio Output** defaults to MP3 at 128 kbps. Choose PCM for uncompressed audio. Opus starts with automatic bitrate selection.
6. Under **Prosody**, adjust speed and volume if needed.
7. Review latency mode and other options under **Generation**, then select **Finish**.

Choose **Fish Audio TTS** in STranslate to read the original or the translation. Settings are saved automatically and apply to the next reading.

**Stopping playback may still incur charges.** A new reading cancels the previous one. The plugin does not retry or switch models automatically after a disconnection.

## User guide

[Full user guide](../docs/user-guide/README.en.md)

## Official Fish Audio resources

[Voice community](https://fish.audio/app/discovery) · [API Key](https://fish.audio/app/developers/api-keys/) · [API documentation](https://docs.fish.audio) · [Pricing and limits](https://docs.fish.audio/developer-guide/models-pricing/pricing-and-rate-limits)

<a name="development"></a>

## Build from source

<p>
  <a href="https://dotnet.microsoft.com/"><img alt=".NET 10.0" src="https://img.shields.io/badge/.NET-10.0-512bd4?logo=dotnet&amp;logoColor=white" /></a>
  <a href="https://github.com/dotnet/wpf"><img alt="WPF Plugin" src="https://img.shields.io/badge/WPF-Plugin-005fb8?logo=data:image/svg%2Bxml;base64,PHN2ZyBmaWxsPSIjZmZmIiB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHdpZHRoPSIxNiIgaGVpZ2h0PSIxNiIgdmlld0JveD0iMCAwIDE2IDE2Ij48cGF0aCBkPSJNMCAyLjc1QzAgMS43ODQuNzg0IDEgMS43NSAxaDEyLjVjLjk2NiAwIDEuNzUuNzg0IDEuNzUgMS43NXYxMC41QTEuNzUgMS43NSAwIDAgMSAxNC4yNSAxNUgxLjc1QTEuNzUgMS43NSAwIDAgMSAwIDEzLjI1Wk0xNC41IDZoLTEzdjcuMjVjMCAuMTM4LjExMi4yNS4yNS4yNWgxMi41YS4yNS4yNSAwIDAgMCAuMjUtLjI1Wm0tNi0zLjV2Mmg2VjIuNzVhLjI1LjI1IDAgMCAwLS4yNS0uMjVaTTUgMi41djJoMnYtMlptLTMuMjUgMGEuMjUuMjUgMCAwIDAtLjI1LjI1VjQuNWgydi0yWiIvPjwvc3ZnPg%3D%3D" /></a>
  <a href="https://mise.jdx.dev/"><img alt="mise" src="https://mise-versions.jdx.dev/badge.svg" /></a>
</p>

On Windows, clone the repository and follow the [build guide](CONTRIBUTING.md#prepare-and-build) to install mise. Run these commands from the repository root.

```text
mise run setup
mise run test
```

`mise run test` builds the Release package and runs the regression tests. After the checks pass, you’ll find `STranslate.Plugin.Tts.FishAudio.spkg` in the repository root.

## License

[MIT License](../LICENSE)
