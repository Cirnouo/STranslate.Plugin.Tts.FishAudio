# README screenshot renderer

Use the [project overview policy](../../docs/policies/documentation.md#maintaining-the-project-overviews) to decide which images need to change. This tool renders the compiled plugin controls with a simulated STranslate host. It runs separately from the plugin package and regression runner.

## Run on Windows

Follow [Prepare and build](../../.github/CONTRIBUTING.md#prepare-and-build). Use the pinned .NET SDK, the Windows Desktop Runtime and Windows font coverage for all seven languages, including Microsoft YaHei UI. Run from the repository root.

```text
mise run setup
mise run tools:readme -- --stage
```

Setup restores dependencies. After setup the renderer works offline. It loads the plugin's language dictionaries and uses a hidden WPF host with light and dark resources. It requires no STranslate installation, settings, API key, browser, audio device or provider access.

The staging command writes to `.scratch/readme/<tag>/`. Compare the affected scenes with the tracked images and copy only reviewed replacements into `docs/assets/<tag>/`. To refresh every screenshot directly, run `mise run tools:readme`.

## Examples and output

[The catalog](Fixtures/voices.json) stores public display data for the community entries linked in the overviews. The 2027-01-01 UTC snapshot includes the tags and task counts returned by the public Fish Audio model detail endpoint. Keep tags tied to each Voice ID. The plugin displays a marker for an unambiguous male or female tag and leaves neutral voices unmarked. [Local portraits](Fixtures/cover_images/) use each Voice ID as the filename. The selection, search order, likes and playback indicator are staged for illustration. The demo keeps **Auto-select voice** on and provides two language presets so the voice menu is visible. The open preset menu shows the default, a fixed assignment for Furina's listed language and a random assignment for French. The renderer captures the popup from its own window and positions it relative to the settings view. It paints the theme’s flyout background behind the menu because the Windows compositor’s Mica layer is absent from a WPF bitmap.

Each of `zh-CN`, `zh-TW`, `en`, `ja`, `ko`, `ru` and `tr` receives these twenty PNG files. Every scene has a light and a dark version.

| Scene | Basenames |
|---|---|
| Split-theme banners, wide and narrow | `discover`, `discover-narrow` |
| Full voice panel | `voices` |
| Voice controls | `by-name`, `sample`, `actions`, `language-presets`, `by-id` |
| Speech settings | `pace`, `generation` |

Light versions use `<name>.png`. Dark versions use `<name>-dark.png`. Both banner backgrounds frame the same split-theme voice panel.

The tool checks the local portraits, menu content and placement, then encodes and decodes all 140 images and checks their dimensions before replacing any file. Each output is replaced individually. The shared icon, static SVG galleries and files outside this list are untouched.

## Review and recovery

A rendering failure leaves existing screenshots in place. Check the reported locale and scene, the copied language and portrait files and the current control layout. After a write failure some files may already have been replaced. Resolve the file lock or path problem, rerun staging and compare the complete set. Avoid redirected output folders.

Review the actual pixels in the [overview matrix](../../docs/policies/documentation.md#maintaining-the-project-overviews). The renderer uses Microsoft YaHei UI as its base text face and measures both the settings view and the language popup at 125% visual DPI. The PNG export still uses 192 DPI. Windows font versions, native popup placement and rasterization can produce small differences between machines. The preview progress ring is simulated and the hidden WPF surface does not establish installed-host appearance or audible playback.
