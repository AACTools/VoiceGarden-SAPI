# Privacy Policy

**VoiceGarden-SAPI** is an open-source, non-profit project.

## Hugging Face (optional)

Some offline voice models — Phonon's further languages — are "gated": Hugging Face lets them be downloaded only by an account that has accepted the model's terms.

- **No token leaves this computer until one is entered** for that engine on the Credentials tab. (The models themselves are downloaded from `huggingface.co` like any other model download — the English Phonon model needs no token.)
- **What is sent:** the token, and only the token — to `huggingface.co` when Verify is pressed (it asks whose token it is), and, through the speech runtime, when a gated model is downloaded. For that download the app puts the token in its own process environment, which is where the runtime reads it from; it takes it out again when the download ends. The app puts it nowhere else itself — though, as with any environment variable, a process it starts during that download would inherit it.
- **What is stored:** the token, in this computer's settings (`HKCU\SOFTWARE\VoiceGardenSAPIAdapter\Enumerator`, under `<Engine>VoiceKey`), in plain text like the cloud engines' API keys. It is never written into a SAPI voice, a log, or analytics.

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
