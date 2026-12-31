# Architecture decision records

These records explain decisions in the current plugin and the designs they replaced. Current/history classification is semantic: an old decision can remain current, while a recent superseded design belongs in history. Numbers are permanent; new records must not reuse an existing DD number.

The migration baseline was v1.1.2 behavior with SDK 1.0.15. Current Unreleased code adds host-HTTP memory-backed previews (DD-047), server-window-aware pagination (DD-048), immediate cancellable preview preparation state (DD-049) and incremental playback (DD-050–053, amended by DD-075). DD-046 remains the API Key compatibility decision. An unmerged experiment is not a current ADR.

Each migrated record retains its original rationale, identifies successors and states the current interpretation when applicable. Historical file/type names in the recorded rationale are provenance; the implementation-basis links and current specs locate today's owners. No record establishes a successful live TTS or physical audio measurement.

See the [glossary](../glossary.md), [current behavior specs](../specs/README.md) and [documentation policy](../policies/documentation.md).

## Replacement relationships

- DD-030 replaces the confirm/applied API Key lifecycle in DD-001/003/012/013/020/022; DD-039 restores non-blocking startup credit without restoring validation state.
- DD-038 replaces DD-007's Settings shim migration.
- DD-040 replaces DD-037's unconditional selected-preview detail refresh and stale-URL fallback.
- DD-045 replaced DD-036's cutoff date. DD-069 supersedes DD-045, ends the promotion-dependent model policy and amends DD-031/039/041/050/053. DD-070 adds S3 support. Its [startup migration and validation amendment](current/DD-070.md#startup-migration-and-validation-amendment) replaces the model-specific transitions and amends DD-038. Settings and startup ownership remain governed by their current ADRs.
- DD-046 replaces DD-002's shared/legacy-only API Key format assumption. DD-016 retains Voice ID validation with a separate regex.
- DD-043's one-time v1.1.0 Unreleased staging instruction is historical; its output isolation remains current. DD-072 updates the command conventions of DD-023, DD-042 and DD-043.
- DD-049 amends DD-047's pending state presentation and same-voice cancellation across preview entry points; its bounded download and actual playback rules remain current.
- DD-050 replaces the complete-buffer formal transport and continue-through-reinitialization portions of DD-009/039/041. Their settings, initialization, credit and ownership constraints remain current.
- DD-053 advances DD-038's schema version and amends DD-009/031/041 for format, proxy and model choices. It preserves their other constraints. No fully replaced record is moved to history merely because one portion is amended.
- DD-071 replaces the direct entry, wheel adjustment and unit layout in DD-031/058/059 and the corresponding numeric unit checks in DD-067. Slider precision, storage, Voice ID validation and the other native matrices remain active.
- DD-075 replaces DD-051 and amends DD-050/052/053/055 for single-request HTTP synthesis.
- DD-076 extends DD-052/053/075 with managed Ogg Opus decoding and schema 6.

## Complete register

| ID | Decision | Classification |
|---|---|---|
| DD-001 | [Silent credit refresh on startup](history/DD-001.md) | History |
| DD-002 | [API Key format validation before API call](history/DD-002.md) | History |
| DD-003 | [API Key persistence — confirm-button-only](history/DD-003.md) | History |
| DD-004 | [Voice search and voice-by-ID use dummy API Key when user key is invalid](history/DD-004.md) | Superseded by DD-062 |
| DD-005 | [Auto-save on property change](current/DD-005.md) | Current |
| DD-006 | [Manual validation briefly confirms success](current/DD-006.md) | Current |
| DD-007 | [Config migration for renamed fields](history/DD-007.md) | History |
| DD-008 | [Preview state keyed by voice ID, not by UI card](current/DD-008.md) | Current |
| DD-009 | [`condition_on_previous_chunks` and `mp3_bitrate` as user-configurable settings](current/DD-009.md) | Current |
| DD-010 | [Random voice when VoiceId is empty](current/DD-010.md) | Current |
| DD-011 | [TextBox focus behavior — click blank space to unfocus](current/DD-011.md) | Current |
| DD-012 | [API Key commit on validation success](history/DD-012.md) | History |
| DD-013 | [API Key validation via explicit confirm button, simplified state](history/DD-013.md) | History |
| DD-014 | [Pagination centering with Grid layout](current/DD-014.md) | Current |
| DD-015 | [Preview stop icon instead of pause](current/DD-015.md) | Current |
| DD-016 | [Voice ID format validation before API call](current/DD-016.md) | Current |
| DD-017 | [Page input — LostFocus commit and numeric-only restriction](current/DD-017.md) | Current |
| DD-018 | [Persistent UI text must use DynamicResource, not GetTranslation](current/DD-018.md) | Current |
| DD-019 | [Enter key commits focused settings inputs](current/DD-019.md) | Current |
| DD-020 | [API Key validation status is an inline state, not raw text](history/DD-020.md) | History |
| DD-021 | [Voice tab initial height is stabilized](current/DD-021.md) | Current |
| DD-022 | [Draft API Key edits do not clear applied account state](history/DD-022.md) | History |
| DD-023 | [Build script includes an optional regression test step](current/DD-023.md) | Current |
| DD-024 | [Cover image cache uses the plugin cache directory](current/DD-024.md) | Current |
| DD-025 | [Cache cleanup is an explicit text action](current/DD-025.md) | Current |
| DD-026 | [Cover image cache size is measured from disk](current/DD-026.md) | Current |
| DD-027 | [Cache cleanup has a busy state with timeout recovery](current/DD-027.md) | Current |
| DD-028 | [GitHub Actions publishes tagged releases from the matching changelog section](history/DD-028.md) | Superseded by DD-063 |
| DD-029 | [README documentation follows the user setup workflow](current/DD-029.md) | Current |
| DD-030 | [API Key saves immediately with request-time preflight](current/DD-030.md) | Current |
| DD-031 | [Temporary s2.1-pro-free model policy and startup normalization](current/DD-031.md) | Current |
| DD-032 | [Context conditioning copy clarifies request-local scope](current/DD-032.md) | Current |
| DD-033 | [Slider tooltips and context copy match visible settings intent](current/DD-033.md) | Current |
| DD-034 | [SettingsViewModel delegates preview playback and cover cache display](current/DD-034.md) | Current |
| DD-035 | [Voice lookup and media cache hardening](current/DD-035.md) | Current |
| DD-036 | [Free model availability follows the extended UTC cutoff](history/DD-036.md) | History |
| DD-037 | [Selected voice preview refreshes expiring sample URLs](history/DD-037.md) | History |
| DD-038 | [Versioned settings are interpreted and guarded by the plugin](current/DD-038.md) | Current |
| DD-039 | [Startup credit refresh is a non-blocking initialization cycle](current/DD-039.md) | Current |
| DD-040 | [Preview refresh is driven by signed URL expiry](current/DD-040.md) | Current |
| DD-041 | [Fish Audio plugin uses a compatibility-preserving hybrid architecture](current/DD-041.md) | Current |
| DD-042 | [Build cleanup timing is selected by command mode](current/DD-042.md) | Current |
| DD-043 | [Release is the build script's only configuration switch](current/DD-043.md) | Current |
| DD-044 | [README build guidance stays task-oriented](current/DD-044.md) | Current |
| DD-045 | [Free model availability is extended through November 2026](history/DD-045.md) | History |
| DD-046 | [API Key preflight accepts legacy and prefixed keys](current/DD-046.md) | Current |
| DD-047 | [Download public voice previews through host HTTP before local playback](current/DD-047.md) | Current |
| DD-048 | [Keep voice totals separate from accessible pagination](current/DD-048.md) | Current |
| DD-049 | [Publish cancellable preview preparation before playback](current/DD-049.md) | Current |
| DD-050 | [Formal TTS owns one native streaming session through device drain](current/DD-050.md) | Current |
| DD-051 | [Prepare a lazy readable prefix and gate the tail on output start](history/DD-051.md) | Historical |
| DD-052 | [Decode incrementally into a bounded PCM ring with an independent pump](current/DD-052.md) | Current |
| DD-053 | [Preserve MP3 compatibility and make native streaming routing explicit](current/DD-053.md) | Current |
| DD-054 | [Persist favorite IDs separately and share browsing caches](current/DD-054.md) | Current |
| DD-055 | [Use the system proxy without plugin network settings](current/DD-055.md) | Current |
| DD-056 | [Share selection state across every voice card](current/DD-056.md) | Current |
| DD-057 | [Keep nucleus sampling above zero as a client compatibility rule](current/DD-057.md) | Current |
| DD-058 | [Separate slider interaction steps from precise numeric editing](current/DD-058.md) | Current |
| DD-059 | [Validate complete input drafts before accepting edits](current/DD-059.md) | Current |
| DD-060 | [Center voice action glyph outlines rather than font line boxes](current/DD-060.md) | Current |
| DD-061 | [Keep four device buffers without increasing each refill block](current/DD-061.md) | Current |
| DD-062 | [Prefer configured credentials for voice metadata requests](current/DD-062.md) | Current |
| DD-063 | [Guard publication at the tag, host-version and draft-asset boundaries](current/DD-063.md) | Current |
| DD-064 | [Map main governance to actual Fish Audio validation contexts](current/DD-064.md) | Current |
| DD-065 | [Select explicit regression contracts and retain complete CI coverage](current/DD-065.md) | Current |
| DD-066 | [Supervise regression partitions outside the native STA](current/DD-066.md) | Current |
| DD-067 | [Separate native geometry dimensions from behavior ownership](current/DD-067.md) | Current |
| DD-068 | [Gate complete CI coverage by the latest partition attempts](current/DD-068.md) | Current |
| DD-069 | [Retire the free model and require an explicit replacement](current/DD-069.md) | Current |
| DD-070 | [Require an accepted synthesis model](current/DD-070.md) | Current |
| DD-071 | [Show read-only values beside the speech sliders](current/DD-071.md) | Current |
| DD-072 | [Use mise tasks and a managed build host](current/DD-072.md) | Current |
| DD-075 | [Submit the complete selection once and stream the HTTP response](current/DD-075.md) | Current |
| DD-076 | [Keep MP3 and Opus preferences independent](current/DD-076.md) | Current |
