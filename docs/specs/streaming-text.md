# Text preflight and language detection

[Main](../../STranslate.Plugin.Tts.FishAudio/Main.cs) checks the entire original selection before replacing playback. The budget of 262,144 UTF-8 bytes includes punctuation, markup, line endings and whitespace. JSON escaping does not enter this calculation. Empty or oversized selections do not create a session. Accepted text passes unchanged into one [HTTP request](streaming-session.md). The plugin does not send separate text or flush events.

[StreamingTextReader](../../STranslate.Plugin.Tts.FishAudio/Streaming/StreamingTextReader.cs) reads at most 100 Unicode scalars for local [voice selection](tts-and-credit.md#choosing-a-voice). Surrogate pairs count as one scalar. Directions, angle tokens and phoneme spans consume the sample budget but are removed only from the classification copy. A sample without spoken letters yields unknown. Tags and punctuation in the request itself remain untouched.

[Language regressions](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Streaming/LanguageVoiceSuite.cs) guard the sample boundary independently of the full-input size check. [Entry regressions](../../tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Streaming/StreamingEntrySuite.cs) check exact limits and uninterrupted earlier playback. [DD-075](../adr/current/DD-075.md) supersedes client-side segmentation.
