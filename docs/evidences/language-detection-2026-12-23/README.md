# Offline language identification, 2026-12-23

The [sample file](samples.txt) was fixed before the first run. It contains synthetic utterances in a stable order, one `id|text` per line. Its SHA-256 is `17FCCCF8D45340A2B1AAFEC015B51EB28E5A3B310C08684CA175DF38C3DDAD65`. The first 22 entries contain a short sentence and a paragraph for each preset language, with both Chinese scripts represented separately. The Japanese short sentence uses only kana and punctuation. The remaining 12 entries are independent controls. No Fish Audio request, API Key or audio device was involved.

The [voice selection timing study](latency.md) separately measures background warm-up, first and subsequent recognition, and the interval from the speech entry point to a fake session.

## Detector comparison

Tests ran in .NET 10.0.16 Release processes built with SDK 10.0.405 on Windows 11 Pro x64 25H2, build 26200.9457. Each detector processed the first 100 Unicode scalars of each input three times in file order. The comparison used the highest-ranked language across the full supported vocabulary, mapping Chinese script variants to `zh` and converting three-letter labels for comparison. Entries without letters bypassed inference. Timings used a monotonic stopwatch around sampling and classification. The first call included any lazy model loading. The p50 and p95 columns cover the remaining 92 calls with letters across all three passes.

| Detector | Clear samples correct per pass | Repeated mismatch | First (ms) | p50 (ms) | p95 (ms) |
| --- | ---: | --- | ---: | ---: | ---: |
| [Windows ELS](https://learn.microsoft.com/en-us/windows/win32/intl/microsoft-language-detection), offline service | 21/22 | `ar.short` → `ps` | 14.73 | 4.276 | 8.991 |
| [LanguageIdentification 1.2.0](https://www.nuget.org/packages/LanguageIdentification/1.2.0) | 21/22 | `ru.short` → `uk` | 217.32 | 0.033 | 0.115 |
| [LanguageDetection.Ai 1.1.0](https://www.nuget.org/packages/LanguageDetection.Ai/1.1.0) | 21/22 | `ja.body` → `zh` | 647.67 | 2.686 | 12.087 |
| [FastText.Net 0.2.1](https://www.nuget.org/packages/FastText.Net/0.2.1), [compressed lid.176.ftz](https://fasttext.cc/docs/en/language-identification.html) | 22/22 | None | 262.89 | 0.023 | 0.094 |

ELS used the language detection GUID, `OFFLINE_SERVICES`, normalized UTF-16 input, the first returned language and per-call property bag and service cleanup. Removing punctuation from both ELS and LanguageIdentification inputs left the same errors. The managed alternatives used `LanguageIdentificationClassifier.Classify`, `LanguageDetector.AddAllLanguages` with `Detect`, and `FastTextModel.Load` with top-one `Predict`. Only the final candidate is bundled. This small comparison supports that choice for these examples. Other hardware, system versions, short phrases and mixed-language texts can produce different results or timings.

## Short phrases and controls

The following controls were excluded from the 22-sample score. For `欢迎回来` and `OK` fastText returned English with a score near 0.125. The lowest first-choice score among the 22 clear samples was about 0.861. Applying a minimum of 0.5 rejects those weak guesses. A score above this cutoff still allows mistakes.

| Input | ELS | LanguageIdentification | LanguageDetection.Ai | Packaged fastText at 0.5 |
| --- | --- | --- | --- | --- |
| Italian paragraph | it | it | it | it |
| Digits, punctuation or emoji alone | und | und | und | und |
| 今日 | zh | zh | zh | ja |
| 東京 | zh | zh | ja | ja |
| OK | und | en | pt | und |
| Ciao | und | en | pt | it |
| 欢迎回来 | zh | zh | zh | und |
| 歡迎回來 | zh | zh | ja | zh |
| Bonjour | und | en | fr | fr |
| 早上好 | zh | zh | zh | zh |

`und` uses the default Voice. Italian also uses the default because it has no available profile. The two Chinese scripts share one preset whenever classified as Chinese. Very short inputs may fall back or select another language, as the shared Chinese and Japanese words illustrate.

## Packaged check

The baseline at `3bd29d84fa0658e17c27fefb44040856aab4a525` and the local integration build were each packaged and verified with `mise run build:release`. The compressed packages measured 698,567 and 1,687,266 bytes respectively. The 988,699-byte increase includes concurrent plugin and resource edits. The tested local package SHA-256 was `2A11868ACDBC4C2E433CE4B2D85171BF450680EDCF7FDA7C2E79C7BB882A719C`. This was an intermediate integration build. Later packages can differ.

The model is an unchanged 938,013-byte assembly resource. Its [attribution and SHA-256](https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/blob/f6b4b5a052f801c7753fb136cbc5efe97413f048/STranslate.Plugin.Tts.FishAudio/Assets/Licenses/fastText.LICENSE.txt) ship with the managed runtimes. A fresh process loaded the extracted plugin assembly, invoked [TextLanguage.Detect](../../../STranslate.Plugin.Tts.FishAudio/Streaming/TextLanguage.cs) for each sample and compared eight additional parallel passes with the first pass. All 272 parallel predictions agreed. The [raw observations](packaged-results.txt) list each sample ID, label and elapsed milliseconds for the three serial passes. The first call took 228.43 ms. For 92 subsequent calls with letters, p50 was 0.0271 ms and p95 was 0.0925 ms. These figures include reflection and text source creation. They exclude worker scheduling, host startup, synthesis and audio.

Run `mise run build:release -- --test --group streaming.text --group streaming.entry` to exercise the [fixed-corpus and playback regressions](../../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Streaming/LanguageVoiceSuite.cs). The packaged comparison above is a separate observation. The regressions verify the model digest, all clear examples, out-of-list and non-letter controls, weak predictions, the scalar bound, request contents, cancellation and profile changes with fake synthesis and playback.
