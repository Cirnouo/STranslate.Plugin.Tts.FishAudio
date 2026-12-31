# Current implementation specifications

These specifications describe the current implementation, with SDK 1.0.16, streaming HTTP TTS with incremental local audio, bounded local preview playback and provider-window-aware voice discovery. Dated evidence records production streaming, billing and audio observations separately. [Evidence index](../evidences/README.md)

- [Architecture and lifecycle](architecture-and-lifecycle.md)
- [Settings and TTS model policy](settings-and-model-policy.md)
- [Formal TTS and credit](tts-and-credit.md)
- [HTTP transport and session](streaming-session.md)
- [Text preflight and language detection](streaming-text.md)
- [Incremental decoding and output](streaming-playback.md)
- [Voice browsing, preview and cover cache](voice-browsing-and-preview.md)
- [Build and release](build-and-release.md)

Use the [glossary](../glossary.md), [policies](../policies/documentation.md) and [ADR register](../adr/README.md) for terminology, maintenance rules and rationale. API references describe provider capabilities separately from this implemented subset.

Formal TTS sends the full text once to `POST /v1/tts` and plays PCM, MP3 or Ogg Opus incrementally. It never retries or selects another model. New services use MP3 at 128 kbps. Existing services retain supported formats and bitrates. Previews download an existing bounded sample through host HTTP and play the seekable memory stream locally. Voice browsing separates reported totals from accessible pagination.

The [dated provider probes](../evidences/2026-10-20/README.md) establish observations about the provider protocol and response bytes. Their first-audio timings do not measure the production plugin's first PCM, output start or physical sound. Current offline regression coverage and any separately recorded host acceptance must be identified by their own evidence boundaries.
