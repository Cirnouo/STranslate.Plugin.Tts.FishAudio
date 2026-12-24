# Offline voice selection on short texts, 2026-12-24

The Windows x64 candidate uses [CLD2 through Panlingo 0.8.1](https://www.nuget.org/packages/Panlingo.LanguageIdentification.CLD2/0.8.1). The baseline is [v1.5.0](https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases/tag/v1.5.0) with the compact fastText model. Both ran offline. The experiment used synthetic profile IDs, with a separate default and one ID per supported language. It required no credentials, synthesis or audio device.

## Selections

[All 123 cases](selections.tsv) were written separately from the initial screening examples and frozen before comparing the candidates on this set. Each row contains the intended language, both selected profile IDs and the input. A default counts as a miss. This small, deliberately Chinese- and Japanese-heavy sample measures profile selection. It cannot estimate overall accuracy for arbitrary text. Some titles have plausible readings in more than one language.

| Intended profile | v1.5.0 | CLD2 |
| --- | ---: | ---: |
| Chinese, simplified and traditional | 27/36 | 31/36 |
| Japanese, including 12 titles in kanji | 34/36 | 36/36 |
| Other 15 languages | 43/51 | 44/51 |
| Total | 104/123 | 111/123 |

The CLD2 package selected the default 11 times and English for one French phrase. Five Chinese examples that previously selected Chinese now use the default, including “稍等一下” and “大家好”. The new detector correctly classified “修改完成后请保存” and “開啟通知”, previously read as Japanese. The separate [wire regression](../../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Streaming/LanguageVoiceSuite.cs) checks an unpunctuated Chinese selection that v1.5.0 labeled Norwegian. No phrase, script count or punctuation substitution participates in the decision.

## Timing and scope

Five pairs of fresh .NET 10 processes alternated package order on the same Windows x64 VM. The harness loaded each extracted Release assembly through [STranslate 2.0.12's PluginAssemblyLoader](https://github.com/STranslate/STranslate/blob/v2.0.12/src/STranslate/Core/PluginAssemblyLoader.cs). It verified that the loaded native module came from the extracted candidate. With automatic selection enabled and no profiles, calling `WarmUpIfConfigured` left the warm-up task uncreated.

The harness then assigned the 17 profiles and invoked [TextLanguage.SelectVoice](../../../STranslate.Plugin.Tts.FishAudio/Streaming/TextLanguage.cs) through a compiled delegate. The first call used “请稍后再试” with no advance warm-up. The [process records](measurements.txt) label that input `wire-test` and report three punctuation variants of a separate selection as IDs only. The harness recorded a reference pass, ran five untimed passes and timed the next 20 passes with a monotonic stopwatch. All 2,460 timed results per process matched that process's reference. Eight concurrent passes also agreed. Percentiles use nearest rank within a process. The table reports the median of the five readings for each package.

| Voice selection | v1.5.0 | CLD2 |
| --- | ---: | ---: |
| First unprepared call | 106.9065 ms | 33.6805 ms |
| Warm p50 | 0.0151 ms | 0.0058 ms |
| Warm p95 | 0.0410 ms | 0.0227 ms |

The interval covers the bounded text sample, detection and profile lookup. It excludes preparation of the host, settings snapshot, background scheduling, the hotkey, network and playback. These measurements carry no latency guarantee. A separate first call while regressions were running took 101.1788 ms with CLD2.

| Artifact | SHA-256 |
| --- | --- |
| v1.5.0 plugin DLL | `C1F217E58235FA36A94C7EFBB62812B979A2D53F435D3A7C0BE23A04052DBE10` |
| Local candidate plugin DLL | `7DE9C6B678EFBB77C34FE63418B21E858DB69918C71AC60ECAE1E3E0D20EBB31` |
| CLD2 x64 DLL | `EB5FB09627423B88107840D12C5D98CA511FB9E0FB5E22C3D2206C174972EF33` |

The SDK produced a 5,647,793-byte test package. Storing its entries without compression as in the [release format](../../../tools/FishAudioRelease/CanonicalPackage.cs) gave 8,156,909 bytes, compared with 3,120,126 bytes for v1.5.0. The measurement concerns this candidate only.
