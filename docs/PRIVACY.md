# Privacy Policy

**VoiceGarden-SAPI** is an open-source, non-profit project.

## Hugging Face (optional)

Some offline voice models — Phonon's further languages — are "gated": Hugging Face lets them be downloaded only by an account that has accepted the model's terms.

- **Off unless you use it.** Nothing is sent to Hugging Face until a Hugging Face token is entered for that engine on the Credentials tab.
- **What is sent:** the token, and only the token — to `huggingface.co` when Verify is pressed (it asks whose token it is), and, through the speech runtime, when a gated model is downloaded. The runtime reads the token from the app's environment for the length of that download; the app does not put it anywhere else.
- **What is stored:** the token, in this computer's settings (`HKCU\SOFTWARE\VoiceGardenSAPIAdapter\Enumerator`, under `<Engine>VoiceKey`), in plain text like the cloud engines' API keys. It is never written into a SAPI voice, a log, or analytics.
- **The download itself** is done by the speech runtime from `huggingface.co`, as for the model that needs no token.

## Analytics

VoiceGarden.UI can send anonymous usage analytics to help us understand which TTS engines and features are used. This is **opt-in** — disabled by default.

### What we collect

- App launch events
- Which TTS engine types are enabled/disabled (e.g., "azure", "google", "sherpaonnx")
- Number of models downloaded or voices promoted to SAPI
- Whether the adapter DLL was registered (32-bit or 64-bit)
- App version
- Anonymous random ID (generated locally, not linked to any account)

### What we do NOT collect

- ❌ Text spoken by the user
- ❌ API keys or credentials
- ❌ Voice names (only engine type + count)
- ❌ Personal information (name, email, IP is not stored)
- ❌ Audio content
- ❌ File system paths

### How to control it

- **Enable/disable**: Advanced section in VoiceGarden.UI → "Send anonymous usage analytics"
- **Stored setting**: `HKCU\SOFTWARE\VoiceGardenSAPIAdapter\AnalyticsEnabled` (DWORD)
- **Anonymous ID**: `HKCU\SOFTWARE\VoiceGardenSAPIAdapter\AnalyticsId` (random UUID, can be deleted to reset)

### Data processor

Analytics are processed by [PostHog](https://posthog.com) (EU-hosted, GDPR compliant).

### Open source

The analytics code is in `VoiceGarden.UI/Services/AnalyticsService.cs` — fully auditable. You can verify exactly what is sent.
