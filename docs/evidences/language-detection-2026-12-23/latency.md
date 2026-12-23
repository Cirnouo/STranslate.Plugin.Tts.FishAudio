# Offline voice selection latency, 2026-12-23

The tested plugin source tree was `35964438ce4150d7c9355860f79a1de2ce2b7132` (`git rev-parse HEAD:STranslate.Plugin.Tts.FishAudio`). The Release build completed with zero warnings and errors and verified its package against the current build. The extracted plugin assembly and build output both had SHA-256 `81A608D87EB00A6B0E778E2C88EB7633F96C7AAC37CA55A840E90EE5F3B26B0D`. The package SHA-256 was `3D6DD0FBDFBC055996F90E06576F762739D1EEB71FF0202B00BECB988F9994D1`. Package archive timestamps can change the package hash on rebuild.

Measurements used Windows build 26200, four logical processors, .NET SDK 10.0.405 and the .NET 10 Windows Desktop runtime. Release harness processes loaded the plugin and private dependencies extracted from the verified package. No Fish Audio service, real credential, audio device or synthesis was used. A synthetic API key passed local preflight, and all HTTP operations were intercepted by a fake service. The fake streaming session captured the selected ID and a monotonic timestamp on entry, then waited for cancellation. The harness checked the expected ID for every call and canceled and awaited cleanup outside the measured interval.

The fixed input was the `en.body` sentence from [samples.txt](samples.txt). The start timestamp was taken immediately before calling `Main.PlayAudioAsync`. The end was the first instruction in the fake session's `PlayAsync`. This includes plugin preflight, request construction, selection, any warm-up wait and scheduling through that boundary. It excludes transport, synthesis and playback. Each row uses three independent processes, with 100 subsequent calls per process. Percentiles use nearest rank within each process. Raw per-process summaries appear in [latency-results.txt](latency-results.txt).

| Mode | First calls (ms), three processes | Subsequent p50 range (ms) | Subsequent p95 range (ms) |
| --- | --- | --- | --- |
| Automatic selection off, English assigned | 10.9007 / 9.6233 / 12.5778 | 0.0178–0.0272 | 0.0492–0.0798 |
| Automatic selection on, no assignments | 8.4210 / 8.1353 / 7.7792 | 0.0119–0.0162 | 0.0419–0.0734 |
| Automatic selection on, English assigned, immediately after Init | 132.5922 / 65.1518 / 75.5479 | 0.0865–0.1480 | 0.1735–0.2525 |
| Automatic selection on, English assigned, after awaiting warm-up | 11.9313 / 11.1357 / 5.0635 | 0.0778–0.1047 | 0.1324–0.2378 |

The off and unassigned modes left the shared warm-up unstarted and the model unloaded throughout. The other modes selected the English assignment. The immediate mode called playback after Init without awaiting startup completion. It omitted the model-state probe until after the calls. Its initial loadedAfterInit=False field is a placeholder. Other modes awaited startup completion. In the prewarmed mode, the residual wait for the already-started warm-up was 69.1469, 66.7428 and 84.6400 ms. Init time and observed warm-up state are included in the raw summaries. The difference between the medians of the three first calls was 64.6472 ms for immediate selection versus off, and 0.2350 ms for prewarmed selection versus off. These between-process differences also include variation in first-use initialization and startup timing.

Direct detection in three fresh processes took 120.3259, 122.7772 and 106.3918 ms on the first call. Subsequent p50 ranged from 0.0332 to 0.0560 ms and p95 from 0.0451 to 0.0871 ms. Standalone warm-up took 140.3817, 136.6611 and 131.8440 ms. The direct detection boundary includes source creation, bounded sampling and classification. Standalone warm-up includes the scheduling and reflection used to invoke the shared warm-up task.

A second experiment awaited warm-up before starting the recognition stopwatch, then timed the first direct call and 100 subsequent calls in each of three fresh processes per mode. It checked the detected language or selected ID after each call. [prewarmed-results.txt](prewarmed-results.txt) records the results.

| Mode | First calls (ms) | Subsequent p50 range (ms) | Subsequent p95 range (ms) | Warm-up duration range (ms) |
| --- | --- | --- | --- | --- |
| Detect | 0.3706 / 0.3683 / 0.2850 | 0.0365–0.0750 | 0.1127–0.1483 | 95.0914–121.4473 |
| SelectVoice | 0.3498 / 0.4705 / 0.2550 | 0.0439–0.0570 | 0.0645–0.0879 | 75.1307–155.2348 |

The first direct call after warm-up still includes first-use compilation and any other runtime work on the calling thread. These first calls did not reach 0.03 ms. The prewarmed direct experiment overlapped the full regression suite, with sampled CPU load of 60–90 percent. The earlier experiment sampled 8–20 percent. CPU samples are point observations and cannot establish load during each call. Hardware, runtime compilation and scheduling affect these timings.

## Reproduction

Build the plugin with the indicated source tree with `mise run build:release` on Windows and extract the verified `.spkg` into a temporary directory. Create a separate `net10.0-windows` Release executable with WPF enabled, referencing the extracted plugin assembly and STranslate.Plugin 1.0.16. Give the executable assembly the friend name `STranslate.Plugin.Tts.FishAudio.Tests`. Copy the package's private runtime dependencies beside the executable. Use the repository's offline context, HTTP and UI doubles and override network availability for initialization and preflight. Inject a fake `IStreamingTtsSession` through the internal Main constructor. Configure distinct default and English IDs and use the fixed sample above. Use `Stopwatch.GetTimestamp` at the boundaries described above. Cancel and await the fake session before each next iteration.

Run each configuration in three fresh processes, recording the first call and nearest-rank p50/p95 for the next 100. In separate processes measure a cold `TextLanguage.Detect` call. Measure both `TextLanguage.Detect` and `TextLanguage.SelectVoice` directly after awaiting `TextLanguage.WarmUpAsync`. Record warm-up separately and sample CPU load. The temporary harness used the same package and fixed input for all modes.
