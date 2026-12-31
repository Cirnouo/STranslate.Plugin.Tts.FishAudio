# HTTP synthesis and streaming playback

## Wire contract

[HttpStreamingTtsSession](../../STranslate.Plugin.Tts.FishAudio/Streaming/HttpStreamingTtsSession.cs) submits one [JSON request](../../STranslate.Plugin.Tts.FishAudio/FishAudio/SynthesisHttp.cs) to `POST https://api.fish.audio/v1/tts`. It uses the captured API Key as Bearer authorization and the exact supported model as a per-request header. The [original selection](streaming-text.md) appears in one `text` field. A blank voice omits `reference_id`. The request includes latency, normalization, conditioning, speed, volume and supported loudness controls. S3 Pro leaves chunk length, temperature and top_p to the service. Other models request `chunk_length=100` and the saved sampling controls.

PCM and MP3 request 44,100 Hz. Only MP3 sends `mp3_bitrate` in kbps. Opus requests 48,000 Hz and sends only `opus_bitrate`, using −1000 for automatic or the selected kbps multiplied by 1,000. Its response must contain the supported Ogg Opus stream even when served as generic binary data. Playback requires HTTP 200 and a compatible media type. Raw PCM requires `audio/pcm`. The continuing MP3 decoder validates MPEG audio even if the response is labelled as binary. The plugin rejects unexpected encodings and never reads error pages as audio. The [inference error contract](https://docs.fish.audio/api-reference/errors) supplies `x-fish-error-code`. Only one recognized value paired with its expected status distinguishes insufficient credit, a key spend cap and a concurrency limit. Unknown 402 and 429 causes stay unknown.

## Bounded handoff and backpressure

ResponseHeadersRead allows playback before the entire response arrives. One receiver reads up to 16 KiB at a time. It copies each payload before reusing its scratch buffer and feeds a single-reader channel with at most 32 queued blocks (512 KiB). A pending write, the current decoder input and decoder residuals are separate from the queue budget. The [PCM ring](streaming-playback.md) adds five seconds of capacity. A blocked write waits for room without dropping or duplicating bytes. Cancellation and device progress remain independent of the next network read.

## Deadlines and completion

The response header budget is 120 seconds. After headers, first playable PCM has another 120 seconds, even if encoded bytes arrive. After software playback starts, 30 seconds of active body idle time can end the request. The [activity clock](../../STranslate.Plugin.Tts.FishAudio/Streaming/StreamingActivity.cs) excludes the union of actual queue and PCM waits. The watchdog checks every 100 ms. Only the device pump owns the ten-second outstanding-PCM progress limit. There is no total utterance timeout.

A clean nonempty HTTP EOF matching any declared length closes input. Only complete decoding, successful software playback and device drain through the last real sample permit success. A server can terminate normally on a complete frame without synthesizing the entire text. Ordinary HTTP offers no independent text-completion event to detect that omission. No retry or model substitution follows a failure.

The first failure retires sibling work. A receive failure after software playback begins may drain aligned PCM already accepted for at most 12 seconds, preserving the first failure even if cleanup fails. Caller cancellation, replacement, retirement or disposal always interrupts that drain. MP3, Opus and odd PCM tails stop immediately. A failed request never earns a success credit refresh.

## Routing and observations

A shared cookie-free HttpClient pools system-proxy connections, rotates connections after ten minutes and disables automatic redirects. Metadata, account and preview still use host HTTP. The plugin keeps no editable proxy configuration.

[Request diagnostics](../../STranslate.Plugin.Tts.FishAudio/Streaming/StreamingLog.cs) use short random IDs. Information logs cover request start, software playback and completion with duration and underruns. Debug adds safe settings, HTTP status and elapsed times for headers, first body bytes, first playable PCM, EOF and the last real sample. Trace samples byte counts, buffer occupancy and pressure waits and records cancellation reasons. Warnings identify interruptions. Error records contain safe categories and measurements. No body, user text, credential, signed URL or raw exception is logged. These observations cannot establish audible output.

See [HTTP regressions](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Streaming/HttpStreamingSuite.cs), [playback regressions](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Streaming/HttpPlaybackSuite.cs), [entry regressions](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Streaming/StreamingEntrySuite.cs) and [DD-075](../adr/current/DD-075.md).
