# Local regression feedback on 2026-12-21

The research build at [97a35d2](https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/commit/97a35d28b8db3a928ee7d718c662465e9a9faa09) used the existing executable runner. On one Windows VM, overlapping core and native work saved a median **204.135 seconds per full run** across three pairs. The first result arrived later in every pair. Quick feedback and parallel evaluation serve different stages of development. See the [local commands and limits](../../specs/build-and-release.md#local-quick-feedback).

## How to repeat the full comparison

Use one fresh clean checkout per pair at the revision above. Run the documented setup first. The measurements used .NET SDK 10.0.405, runtime 10.0.16 and Release builds. Use a fresh output name for each run. Execute the commands separately and in the order recorded below. Keep machine load comparable. No live provider or audio device is needed.

```text
mise run test -- --all --results .scratch/serial/run.json
mise run test -- --all --parallel --results .scratch/parallel/run.json
```

| Pair | First schedule | Serial seconds | Parallel seconds | Saved seconds | Serial peak MiB | Parallel peak MiB |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| 1 | Serial | 1,092.140 | 888.005 | 204.135 | 416.5 | 600.2 |
| 2 | Parallel | 1,105.144 | 896.648 | 208.496 | 395.2 | 566.4 |
| 3 | Serial | 1,101.605 | 899.893 | 201.712 | 410.8 | 599.0 |

The [six measurements](samples.csv) start at command launch and include the build, package checks, runner and cleanup. The serial median was 1,101.605 seconds and the parallel median was 896.648 seconds. The paired savings ranged from 18.3% to 18.9%. Compute the median saving from the three within-pair differences.

- Package confirmation appeared 28.167–32.847 seconds after launch. The runner announced its selected count after 50.336–55.286 seconds. These cumulative readings include console delivery. They do not isolate selection analysis.
- The first observed outcome took 52.691–54.956 seconds in serial runs and 54.825–58.977 seconds in parallel runs. Within each pair the increase was 1.945–4.249 seconds.
- Working set samples sum the test executables in that checkout on outcome lines at least five seconds apart. The figures include any nested test executables visible then, exclude other build tools and may miss short peaks. Sampled peaks rose by 171.2–188.2 MiB.
- Native work stays serial. Its four partitions accounted for 815.545–821.997 seconds of summed case time per parallel run. The 856 card cases alone took 372.632–375.620 seconds. Core ran concurrently. Adding the two lanes would count their overlap twice.
- Within native partitions, 505 `cards.layout/` cases took 212.115–213.494 seconds and 60 `popup.search-adjustment/` cases took 138.473–141.068 seconds. Filtering by partition before summing excludes two core cases with the latter prefix. Together the two groups accounted for 42.7%–43.5% of native case time. This identifies where to investigate. It does not establish that any of those cases can be skipped.

## Coverage and failure checks

Every full run passed the same 1,820 IDs in the same catalog order, with 517 core, 132 settings, 166 input, 149 popup and 856 card cases. Compare each ID, partition, outcome, exception type and failure stage. Check each request against its child manifest and parent rows, including source fingerprint, run and request identifiers, ordered membership and terminal outcomes. Each final projection matched the durable generation named in its report (3,653). Each command verified its own package and issued no push receipt.

For the failure control, insert one temporary first case in each partition throwing an ordinary `InvalidOperationException`. Use the compiled runner with each schedule on that same modified checkout. Both runs reported the same five failures and 1,820 unfinished cases with exit code 1. The first error appeared after 9.127 seconds serially and 8.442 seconds in parallel. The commands ended at 17.239 and 15.984 seconds respectively. This single control excludes rebuild time.

The [parallel contracts](../../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Runner/RegressionParallelSuite.cs) separately cover overlapping supervisors, native ordering, missing and foreign evidence, duplicate ownership, cancellation, source drift and report publication errors. The cancellation checks use controlled child processes. A forced machine shutdown or an external console interruption was not measured.

## Product and test changes together

Use a completed serial report from pair 1 as the timing input. In an isolated checkout, change the invalid MP3 header message in `IncrementalMp3Decoder` while keeping the exception type. Add `runner.contracts/alternate-frame` next to `runner.contracts/mp3-invalid-header` in the catalog. The new callback passes bytes 7, 2, 3, 4 to the same framing check and expects a non-assertion `InvalidDataException`. No external selection rule was added.

Run the local quick command with the timing input and no case or group arguments, then the full serial command. Keep the product and test edits identical. On this one matching source fingerprint the new case appeared 121.949 seconds earlier. The quick command omitted 1,345 cases.

| Healthy command | Passed | First outcome | New case | Runner | Complete command |
| --- | ---: | ---: | ---: | ---: | ---: |
| Quick | 476 | 53.579 s | 53.579 s | 32.610 s | 84.200 s |
| Full serial | 1,821 | 54.075 s | 175.528 s | 1,061.620 s | 1,113.889 s |

For the fault control, retain the registration and change the decoder's invalid header exception to `InvalidOperationException`. Quick feedback selected 475 previously fast core cases and the new ID. The new test failed at 57.745 seconds and the existing invalid header test failed at 85.536 seconds. The remaining 474 passed. The command exited 1 at 99.804 seconds. All three commands included build and package checks. The older test qualified by its historical speed. This sample gives no guarantee that a slow existing reader will be selected.

## Limits of the result

The two independent serial push checks for the task branch and its research integration each passed 1,820 cases and verified a package. Runner time was 1,041.493 and 1,045.708 seconds respectively. Both checked the cumulative changes against the same main baseline. Each produced a separate receipt bound to its own ref and update. Neither is a timing sample for a single isolated edit.

From 5c4a96f to 97a35d2, the runner and build tool diff added 500 lines and removed 55, including catalog registrations. Test suites added 535 lines and removed 11. New callback registration uses the existing catalog. Maintaining this approach still involves timing history, scheduling and process evidence. The checkout owner supplies and refreshes the timing input.

The measurements support optional local parallel evaluation when memory allows. They do not establish equivalence for production push receipts or a CI speedup. Push checks remain serial. A fast subset can miss a slow, previously known regression. Keep the normal verification and recovery commands. Reassess the cost of the slowest native cases before introducing more selection rules.
