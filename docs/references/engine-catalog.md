# Engine catalog: GET /compat/v1/models

`GET https://api.fish.audio/compat/v1/models` is an official, read-only, anonymous catalog of inference engines. The documented query `output_modalities=speech` selects TTS engines; `text` selects the other output direction. It is separate from the native `/model` voice library. Sources: [OpenAI compatibility guide](https://docs.fish.audio/developer-guide/compat/migrate-from-openai), [OpenRouter model catalog](https://docs.fish.audio/developer-guide/compat/migrate-from-openrouter).

The `/compat/api/v1` and `/compat/openai/v1` prefixes are compatibility aliases. They are not additional independent reference/evidence surfaces here. Reading the catalog does not switch plugin synthesis away from the native HTTP/WS APIs.

## Dated observation

The anonymous full and speech-filtered requests returned HTTP 200 on 2026-10-20. The full response contained five entries; the speech filter contained four. Actual bodies and headers are linked through the [evidence index](../evidences/2026-10-20/manifest.json), cases `catalog-all` and `catalog-speech`.

| Catalog ID | Native model header for known TTS mapping | Output |
| --- | --- | --- |
| `fish-audio/s2.1-pro` | `s2.1-pro` | speech |
| `fish-audio/s2.1-pro-free` | `s2.1-pro-free` | speech |
| `fish-audio/s2-pro` | `s2-pro` | speech |
| `fish-audio/s1` | `s1` | speech |
| `fish-audio/transcribe-1` | Not a TTS model | text |

`drama-3` was absent from this dated catalog, although the native [HTTP](https://docs.fish.audio/api-reference/endpoint/openapi-v1/text-to-speech) and [WS](https://docs.fish.audio/api-reference/endpoint/websocket/tts-live) enums explicitly include it. Therefore the catalog is useful discovery metadata and is not an exhaustive native capability registry. A future unknown namespaced ID needs an explicit reviewed native mapping; do not blindly strip a prefix and send it as a synthesis header.

The observed `canonical_slug` matched `id`. The response's paid TTS entries carried `pricing.prompt: "0.000015"` and `pricing.completion: "0"`; the free entry carried zero strings. The catalog does **not** state the unit of those numbers. The separate [native pricing page](https://docs.fish.audio/developer-guide/models-pricing/pricing-and-rate-limits) lists S2-family pricing per million UTF-8 input bytes. Do not present the catalog values as token prices, or apply that unit to Drama 3 without its own source.

The catalog exposes no ability rank, comprehensive benchmark, or sort score. `created` timestamps are metadata, not a verified release chronology. `context_length`, `default_parameters`, `per_request_limits`, and `supported_voices` are documented as null; optional fields can be absent. The observed `supported_parameters` subset does not describe every native request field. An item appearing first does not make it the strongest or cheapest engine.

## Model selection implications

The plugin's [fixed model list](../specs/settings-and-model-policy.md) is curated independently of this dated catalog. The provider now lists `s3-pro` and `s3-pro-free` in its ordinary WebSocket contract. The free route is subject to fair-use limits and excludes Low Latency. [Fixed AsyncAPI revision](https://github.com/fishaudio/docs/blob/0500aa8086a25f07ceb3d9f7f6dd0a8654adb289/api-reference/asyncapi.yml) · [S3 model card](https://github.com/fishaudio/docs/blob/0500aa8086a25f07ceb3d9f7f6dd0a8654adb289/developer-guide/models-pricing/models/s3-pro.mdx)

The standalone probe uses the historic free ID and retains its existing refusal to synthesize at or after `2026-12-01T00:00:00Z`. That guard belongs to the independent [probe](../../tools/FishAudioProbe/README.md) and its evidence policy. An omitted or unknown native model header can take the paid `s2.1-pro` fallback.

The separate [official student program](https://fish.audio/students/) describes `.edu` verification and free credits. Its current public page does not state a fixed $5 amount. The README's $5 wording is retained at the user's explicit request and is not independently verified as a current fixed grant by this reference. No login, eligibility application, or credit-claim action was performed for research or probing.
