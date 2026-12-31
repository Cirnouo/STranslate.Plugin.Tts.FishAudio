# Native streaming transport and session

Status: current implementation, including failure diagnostics. Owners: [NativeStreamingTtsSession](../../STranslate.Plugin.Tts.FishAudio/Streaming/NativeStreamingTtsSession.cs), [FishAudioSocket](../../STranslate.Plugin.Tts.FishAudio/Streaming/FishAudioSocket.cs), [protocol](../../STranslate.Plugin.Tts.FishAudio/Streaming/FishAudioStreamingProtocol.cs) and [activity accounting](../../STranslate.Plugin.Tts.FishAudio/Streaming/StreamingActivity.cs). This is the plugin's contract; provider capabilities and dated observations are separately documented in the [native WS reference](../references/tts-websocket.md).

## Ordinary HTTP session

[HttpStreamingTtsSession](../../STranslate.Plugin.Tts.FishAudio/Streaming/HttpStreamingTtsSession.cs) submits a [single JSON request](../../STranslate.Plugin.Tts.FishAudio/FishAudio/SynthesisHttp.cs) with the unchanged original text. A shared cookie-free client uses the system proxy, disables redirects and keeps authentication and the exact model local to the request. HTTP 200 and an appropriate audio media type are required. Unknown error codes remain unclassified. Headers and first playable PCM each have a separate 120-second budget. Once playback starts, 30 seconds of active body idle time can end the request. A complete HTTP body closes the bounded queue. Playback must still complete normally. See the [HTTP regressions](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Streaming/HttpStreamingSuite.cs).

## Wire contract

One single-use session opens `wss://api.fish.audio/v1/tts/live` with `Authorization: Bearer <captured key>` and the exact captured `model` header. All messages are binary MessagePack. The client sends an initial `start`, zero or more ordered `text`/`flush` events and a final `stop`. `start.request.text` is empty; its format is `pcm` or `mp3`, sample rate is 44100 and server `chunk_length` is 100. It includes temperature, top_p, normalize, latency, request-local conditioning and prosody speed/volume. `mp3_bitrate` appears only for MP3. A nonblank Voice ID becomes `reference_id`; blank omits it. `normalize_loudness` appears for S3 Pro and the two supported S2 models. Drama 3 omits it.

Before connecting, the session checks exact membership in the [fixed model list](settings-and-model-policy.md). The provider documents a paid default for unknown or missing model headers. The request is immutable and the model list is independent of time, so send and watchdog work uses that accepted model without rechecking availability. The client sends the captured model and makes a single synthesis attempt through native WebSocket.

Receive starts independently of sending and local playback. Receive calls may be fragmented; the receiver aggregates one complete application message before decoding it. It accepts nonempty/empty `audio`, successful `finish` with `reason=stop`, and remote error messages. Empty audio does not count as first audio or reset the audio-arrival deadline. A finish is successful only after the client's stop has been initiated. Invalid/nonbinary/oversized messages, duplicate keys, malformed MessagePack, unknown events, error finish, remote error and close before successful finish fail the session. Provider strings and arbitrary metadata never enter diagnostics.

## Bounded handoff and backpressure

| Boundary | Current limit / behavior |
|---|---|
| Receive fragment | 16 KiB scratch buffer. |
| Complete MessagePack message | Eight MiB aggregation buffer; overflow fails before decoding. This allocation is separate from the encoded queue. |
| Owned encoded audio handoff | At most 32 queued blocks of at most 16 KiB each: 512 KiB queue capacity. Blocks are copied before reusing message storage. |
| Active ownership outside queue | The current message, the producer's pending block and the consumer's current block/decoder state are separately owned; 512 KiB is not the total pipeline memory bound. |
| PCM output | A separate five-second ring and four-/three-second pressure watermarks; see [playback](streaming-playback.md). |

The queue waits for capacity and preserves every byte's order. A large message is sliced into blocks without expanding all audio into another message-sized object graph. Decoding likewise advances only as bounded PCM writes permit. A receiver blocked on the encoded queue cannot simultaneously read a later finish/error/close from the same connection. This is an explicit tradeoff; independent cancellation and device-progress detection release blocked work.

`StreamingActivity` tracks the union of actual encoded-queue and PCM-buffer waiting intervals. Overlap counts once. Mere decoding, startup, buffer occupancy or an idle input source does not itself count as pressure.

## Deadlines and completion

| Deadline | Scope |
|---|---|
| 15 seconds | Connection establishment; caller/lifetime cancellation retains cancellation semantics. |
| 120 seconds | From connected to first playable PCM, not merely encoded audio. |
| 30 active seconds | After playback starts, since the last nonempty audio arrival; excludes the union of actual queue/PCM backpressure waits. Playback start resets this baseline. |
| 10 seconds | Output position fails to advance while real PCM remains outstanding; owned by the audio pump. |

The watchdog uses an injected clock and a 100 ms polling interval. These are local liveness budgets, not provider latency guarantees or a total session deadline. Active WebSocket keepalive timeout is disabled (`Timeout.InfiniteTimeSpan`) so a pressure-blocked receive cannot cause a false PING/PONG timeout. It does not replace the explicit deadlines above.

Provider `finish`, encoded queue completion, decoder completion and device drain are separate milestones. Normal receive completion closes the queue; audio keeps decoding and draining. A successful session requires provider finish, first playable PCM, successful local playback start, all sender/receiver/audio/watchdog tasks observed, and device position past the final real-sample tail. Finish alone does not report playback success.

The first worker failure is retained and retires the transport. Usually all siblings are cancelled immediately. A receiver protocol failure, WebSocket exception or I/O failure after output start can instead leave the PCM player running if all accepted messages together end on a sample boundary. The session cancels the sender and watchdog, aborts the socket and closes the encoded queue without further input. The player has up to 12 seconds to [drain](streaming-playback.md#output-position-underflow-and-drain). The first failure remains the result even if the device stops, cleanup fails or this limit expires. An interrupted session never publishes a successful Drained stage. Caller cancellation, supersession, disposal and initialization retirement always stop playback immediately and take precedence over an error from the retired session. A session is single-use; disposal is idempotent. Cleanup must not turn an earlier transport/decoder/device failure into success. [Main](../../STranslate.Plugin.Tts.FishAudio/Main.cs) waits for retirement before giving a successor output ownership.

## Routing and observations

REST metadata, credit and sample downloads use host `IHttpService`. The native socket always uses .NET `ClientWebSocket` with the system proxy (`HttpClient.DefaultProxy`); the plugin provides no proxy controls or custom credentials. Host-specific HTTP overrides are not automatically a native WebSocket proxy contract. Former proxy settings are ignored and removed on ordinary canonical saves. See [settings](settings-and-model-policy.md) and [DD-055](../adr/current/DD-055.md).

Observations record monotonic request-relative elapsed time for Request, Connected, PrefixSent, FirstAudio, FirstPcm, PlaybackStarted, Finish and Drained. Observer failures cannot alter playback. Log fields describe software boundaries only. The [dated probe](../evidences/2026-10-20/README.md) gates its tail on network audio; production gates on successful output start, so those measurements are not interchangeable.

On the first worker failure, the [failure snapshot](../../STranslate.Plugin.Tts.FishAudio/Streaming/StreamingFailure.cs) records a fixed local category, elapsed wall time from request and output start, completed text and flush counts, the last eight segment lengths in Unicode scalars, stop progress, audio event count (including empty events), payload bytes and available software ring duration. Ring duration excludes encoded blocks and device queues. Missing measurements stay unset. A successful finish requires an initiated stop even if the send continuation has yet to return. Unexpected reasons, remote errors, malformed messages, premature closure and size/type violations are classified locally. Neither remote fields nor exception strings enter the snapshot. Observer delivery follows cleanup and cannot replace the original failure. See the [failure suite](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Streaming/StreamingFailureSuite.cs).

Verification: [failure drain suite](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Streaming/FailedPlaybackSuite.cs), [session suite](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Streaming/StreamingSessionSuite.cs), [entry suite](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Streaming/StreamingEntrySuite.cs). Rationale: [DD-050](../adr/current/DD-050.md), [DD-053](../adr/current/DD-053.md).
