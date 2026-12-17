# Release Notes

## What's New in v0.8.0

Phonon, a small offline voice that runs on the device — English straight away, and 13 more voices with a Hugging Face token — and rust-tts-wrapper 1.21.4.

### Phonon Offline Voice
- **Phonon 31m (English) is a new offline voice** — Voices tab → Download (65 MB) → Install, the same as any other voice. No account, no key, and no internet once it is downloaded
- The speech runtime downloads, checks and keeps the model itself, in `%USERPROFILE%\.rust-tts-wrapper\phonon`. VoiceGarden holds no file list or download address for it, so a model the runtime adds later appears without an app update
- **13 more voices need a Hugging Face token** (Phonon 40m, one per further language) — Credentials tab → Phonon TTS → token. Without one they are not listed. The speech runtime flags them experimental, their models are gated on Hugging Face, and they are CC-BY-NC, a licence that does not allow commercial use: each row carries "Non-commercial" and "Experimental" badges and says so. The account must also have accepted each model's terms on its page — a download it has not stops with the runtime's message. The token is kept in this computer's settings and goes to Hugging Face only, to check it and for a download; the speech runtime is handed it for the download alone. The runtime lists two more of the family, a second English one and Polish, but has not approved their files, so they are not offered
- From the command line, `voicegarden localengines list` shows the models and their install state, and which are gated; `download phonon` takes the voices that need no token and `download phonon <model>` a named one; `promote phonon` installs the only downloaded voice to SAPI, and asks which one when several are downloaded

### Voice Engines Tab
- **An engine counts as local when the speech runtime says it works without internet.** The app used to keep a list of its own, and Phonon was not on it: it would have turned up under Configure Credentials, asking for a "key" that is really a model folder
- **Phonon TTS offers an optional credential on the Credentials tab.** It is marked Optional, not Key needed: the English voice works without it. Verify checks the token with Hugging Face and says whose it is; whether each model's terms were accepted is checked when that model is downloaded
- A Phonon voice is shown under its language's name and is filed under that language in Windows
- **When a voice cannot be read from the speech runtime, the Engines and Voices tabs say so.** They used to leave it out without a word

### Speech Runtime
- **rust-tts-wrapper 1.18.2 → 1.21.4** — adds the Phonon engine; 1.21.4 also puts it in the 32-bit runtime. Its Windows engine binaries are portable since 1.21.1 (no `-march=native`), and its UpliftAI voice list is refreshed
- The adapter opens a Phonon voice by model name and lets the runtime find its files, so an installed voice records no paths. A token that carries other credentials is opened with those, whatever else it names

### Fixes
- **Uninstall removes the voice when the app runs without administrator permission** — started with `--no-elevate`. It reported "Removed" without removing anything, and the voice stayed in every SAPI app. From the command line, `voicegarden unpromote` now says it needs an administrator prompt instead of reporting a removal that did not happen
- **The administrator prompt for installing a cloud or Phonon voice, or removing any voice, can take as long as you need.** Installing gave up after 15 seconds without an answer. Declining the prompt to remove a voice is now reported as cancelled, not as a failure
- **Voice names with non-English characters are written correctly** when a voice is installed or removed without administrator permission, for every kind of voice. The file Windows imports was in an encoding that turned them into wrong characters

### Not in This Release
- **Speed and pitch set in a SAPI app do not change a Phonon voice.** The speech runtime does not support them for this engine, and nothing in between makes up for it. Measured on the same sentence: 4.40 s at 0.6×, at 1× and at 1.8× (a Piper voice: 6.63 s, 4.38 s, 2.79 s). The voice's tooltip in the Voices tab says so
- **The volume set in Windows or in an app does not change any VoiceGarden voice.** The adapter reads SAPI's volume only on a path it never takes, so a Phonon voice speaks at full volume whatever the setting. Checked through SAPI: at volume 0 the Windows voices hand over silence and a VoiceGarden voice hands over full-volume audio. This is so on `main` for every voice and is not new in this release. It is fixed in the pipelined-synthesis branch
- **A gated voice has been downloaded from start to finish once, and has not been heard through SAPI.** With a token whose account Hugging Face had accepted for the model, the German voice (Phonon 40m, 75 MB) downloaded through the app's Download button and verified. Installing it into SAPI needs an administrator's approval, which was not given during that check, so a gated voice has not yet been heard through the adapter; the English voice that needs no token has. Without a valid token the download stops with the runtime's own message
- **Word highlighting does not follow the speech for Phonon voices yet.** The speech runtime reports a Phonon sentence's words only once the whole sentence's audio is made, so an app that highlights each word as it is spoken gets all the word events together at the end. Piper voices are not affected: their words still arrive one at a time. The fix belongs in the speech runtime (AACTools/rust-tts-wrapper#198)
- **Phonon voices get no alias voices.** Sherpa and cloud voices can be given an extra English (US) or Arabic alias from the Advanced settings, so apps set to those languages can find them. Phonon voices cannot yet, and the Arabic Phonon voice is the case that setting exists for
- **Two of the gated Phonon models are not offered.** The runtime lists a second English one and Polish, but has not approved their files, so they cannot be downloaded even with a token (AACTools/rust-tts-wrapper#199)
- **Other administrator prompts still time out** — installing a Sherpa-ONNX model or a cloned voice, and registering the adapter, give up after 30 to 60 seconds without an answer
- **A Phonon checkpoint folder of your own** — the app offers the runtime's catalogue models only; it has no screen for pointing a voice at a folder downloaded by hand
- Qwen3-TTS local and OmniVoice local stay off in this installer, as in v0.7.0
- floravox is not supported
- The new text for Phonon is English-only in this release, on the Engines, Credentials and Voices tabs; it falls back to English in other languages

---

## What's New in v0.7.1

Three fixes: offline voices play at their right speed, word events arrive word by word, and the command line shows its output. rust-tts-wrapper 1.18.2.

### Voices Play at the Right Speed
- **Offline voices are no longer played too fast** — each installed voice now records its model's sample rate, and the adapter asks SAPI for audio at that rate. Before, every offline voice was treated as 24 kHz: a 22.05 kHz Piper voice played about 9% too fast (and higher in pitch), a 16 kHz one 50% too fast
- **Voices installed before this are updated the next time the Voices tab opens.** It uses the administrator permission the app already asks for at launch; the status line says how many voices were updated
- The Piper rates come from the speech runtime's model catalogue, corrected in rust-tts-wrapper 1.18.1: 22.05 kHz for medium and high voices, 16 kHz for x_low and low

### Word Events, Word by Word
- **In SAPI apps, each word's event now arrives as the word is spoken**, so apps that highlight each word as it is spoken can follow the speech. Before, every word event of a sentence arrived together at the end
- A sentence's words are handed over in step with its audio (rust-tts-wrapper 1.18.2). Their estimated times are fitted to the audio that was generated, so they no longer drift against a voice that speaks faster or slower than average
- These voices give no exact word timings: positions are estimates, in the right order and spread across the audio, but not sample-accurate like a cloud voice's

### Command Line
- **`voicegarden`, installed beside the app, runs a command, waits for it and returns its exit code** — from PowerShell, Windows Terminal or cmd: `.\voicegarden status`, `.\voicegarden voices`, `.\voicegarden models list`
- `VoiceGarden.UI.exe status` typed at a PowerShell prompt used to print nothing; it now attaches to the console it was started from and shows its output. It is a windowed program, so PowerShell still returns to the prompt before the command has finished: use `voicegarden` when the exit code matters

### Speech Runtime
- **rust-tts-wrapper 1.18.0 → 1.18.2** — corrected Piper sample rates in its model catalogue (1.18.1), and word events in step with the audio (1.18.2)
- Estimated word events for cloud engines that deliver MP3 (OpenAI, ElevenLabs, Deepgram and others) came at about half their start time; corrected. Engines that deliver raw PCM (Azure, Cartesia, Qwen) were not affected

---

## What's New in v0.7.0

Voice cloning from a short recording, two more cloud engines, a per-voice Uninstall button, one administrator prompt at launch, a new VoiceGarden icon, and rust-tts-wrapper 1.18.0.

### Voice Cloning
- **Clone a voice from a short recording** — Voices tab → "Clone a voice…", or the new `clones` commands. The reference recording stays on the computer
- **PocketTTS** (`kyutai-en-pocket-tts`, English) needs no transcript and runs close to realtime: 3.3 seconds of speech in 4.4 seconds on our test machine. **ZipVoice** needs the exact transcript
- The transcript can be filled in by Windows speech recognition and edited by hand; the reference clip is copied and normalised to 24 kHz mono
- Installing a clone writes a `Clone-<name>` SAPI voice. Clones preview, install and uninstall like any other voice

### Cloud Engines
- **Google Gemini and Qwen (Alibaba Cloud Model Studio)** join the engine list, with Qwen shown as "Qwen Cloud" — 21 credentialed cloud engines in total, against 19 in v0.6.0

### Voices Tab
- **Uninstall per voice** — the Install button becomes Uninstall once a voice is installed, instead of greying out
- After voices are removed, the installed badges are recomputed from the registry, and a declined UAC prompt is reported as cancelled rather than as a generic failure

### Administrator Prompt
- **The app asks for administrator permission once, when it launches** — installing and removing SAPI voices writes to HKLM. Previously each action prompted separately, and a prompt missed behind the window made the removal fail. Start with `--no-elevate` to skip this; CLI mode never elevates

### Installer & Branding
- **New VoiceGarden icon** — on the app, setup.exe, the MSI, Add/Remove Programs and shortcuts (shared with VoiceGarden-AVSynth)
- The 32-bit adapter is registered during setup on 64-bit Windows, and unregistered on removal

### Speech Runtime
- **rust-tts-wrapper 0.3.20 → 1.18.0** — the build ships the exact wrapper DLL the app was compiled against (previously whichever version sorted first in the NuGet cache), and the app refuses a wrapper DLL older than the current callback ABI
- The Sherpa-ONNX model list is supplied by the installed speech runtime, and models that runtime cannot run are not offered for download

### Experimental, Not Enabled in This Installer
- **Qwen3-TTS local and OmniVoice local** (GGUF), including Qwen3 voice cloning, sit behind a build switch: the Windows GGUF runtimes can raise an illegal-instruction exception while starting on some machines
- Two crashes in SAPI host apps that only occurred with those engines are fixed: one as speech finished, one a few seconds after

### Not in This Release
- **OmniVoice voice cloning** is not possible through the wrapper's C ABI yet
- floravox is not supported
- The voice-cloning screen is English-only in this release; its text falls back to English in other languages

---

## What's New in v0.6.0

The complete UX overhaul: a new 3-tab guided flow, real-language SAPI tokens with alias support, the sherpa-onnx registry v2026-08-18, and a much smaller, faster installer.

### New 3-Tab Accessible UI
- **Voice Engines tab** — one selectable catalogue of every available engine (SherpaOnnx offline, Edge free cloud, 19 credentialed cloud engines) with online/offline, key-needed and language filters, search, and chunky 64px check rows
- **Credentials tab** — forms only for selected engines that need keys, each with a Verify button; the tab disables itself with a "not needed" hint when you pick only offline/Edge engines
- **Voices tab** — all voices from your selected engines aggregated in one list with engine/language/gender/quality filters, search, per-voice Preview / Download / Install, and bulk install to SAPI; includes a "Show installed voices only" filter
- **Advanced tab** — adapter registration, SAPI alias settings, offline model folder, analytics, log level and about
- **Accessibility throughout** — 44px+ touch targets, visible focus indicators, full keyboard navigation, screen-reader labels and live regions, wrapping filter rows (no more clipped/overlapping layouts)
- Onboarding walkthrough rewritten to match the new flow; onboarding v2 re-shows once for existing users

### Real-Language SAPI Tokens & Aliases
- Promoted voices now register with their **real language** instead of a hard-coded en-US (SapiLanguage maps catalog codes, ISO 639-3, piper region tags and English names to SAPI LANGIDs)
- **"Add an en-US alias for non-English voices"** (Advanced, default on) — a `…-enUS` token so English-only AAC apps see every voice
- **"Also alias right-to-left voices under Arabic"** (default on) — a `…-ar` (ar-SA) token for RTL languages: Urdu, Arabic, Hebrew, Persian, Pashto…
- Aliases rebuild on every install; uninstall removes the whole token family

### RustTtsWrapper 0.3.20 & Sherpa Registry v2026-08-18
- SherpaOnnx catalog 1399 → **1760 models** (zipvoice + pocket zero-shot cloning, fp32/int8/fp16 piper variants, language-tagged IDs)
- Zipvoice downloads auto-fetch the non-bundled vocos vocoder
- Quantization badges (int8/fp16/…) in the voice lists; tooltips carry licence, size and quality details
- **242-entry legacy-ID migration map** (C# + adapter) — installed models auto-rename through both the 2026-08-10 and 2026-08-18 registry canonicalisations

### Reliability Fixes
- **Installer was a silent no-op** — every local build shipped ProductVersion 0.5.0.0, so upgrades never replaced files. MSI is now versioned and the upgrade removes the old product before installing the new one
- **setup.exe now closes a running app** — prompts (or auto-closes in silent mode) instead of failing on locked files; a windowless zombie instance no longer makes the app unlaunchable
- **Download race fixed** — model downloads stage as `.part` and extract under an archive lock; rescans can no longer collide with downloads into "file in use" errors
- **Post-install freeze fixed** — promote/preview no longer run locked scans on the UI thread (a deadlock after installing a voice)
- Voices with duplicate display names show their model ID; errors appear in a top banner with a human-readable message and technical detail line

### Slimmer Install & Dead Code Removal
- **Azure Speech SDK chain dropped** — local Narrator/natural voices were removed for TOS reasons, so the SDK DLLs, SpeechSDKShim/Patcher and the entire dead C++ path (EnumLocalVoices, delay-load hook, ~280 lines + AzacException) are gone; the adapter now compiles with zero Azure SDK dependency
- **SherpaOnnxConfig.exe no longer ships** — VoiceGarden.UI replaced it; installer shrinks ~137 MB → ~73 MB
- CLI credential handling de-duplicated onto the shared TtsCredentialBuilder (CLI subcommands unchanged)

### Localization
- All new UI strings translated into all **36 languages**; every resource file carries the same 181 keys and `{0}`/`{1}` placeholders verified intact

---

## What's New in v0.5.8

### RustTtsWrapper 0.3.16
- **Online model voice support** — OpenAI, Google, and other cloud engines now support voice listing (`GetVoices`), previewing, and promotion to SAPI
- All 22 engines confirmed working with dynamic credential discovery

### Dynamic Engine Discovery
- **No more hardcoded engine lists** — `EngineDefinition.DiscoverAll()` calls `TtsClient.ListEngines()` to discover all available engines with their credential requirements at runtime
- Adding a new engine in rust-tts-wrapper automatically makes it appear in VoiceGarden UI
- Credentials built dynamically from each engine's `credential_keys` — no engine-specific switch statements

### Credential Management Rework
- **Single source of truth** — API keys entered only in Configure Credentials (removed from Configure Voices)
- **Verify button** — each provider has a Verify button that tests credentials and shows ✓/✗ with voice count
- **Configure Voices reads from registry** — no duplicate key entry; dropdown shows only enabled providers

### Screen Reader Accessibility
- **Live regions** — status updates, download progress, and verification results announced automatically via `LiveSetting=Polite`
- **View change announcements** — switching between Configure Voices, Configure Credentials, etc. is announced
- **Onboarding page announcements** — "Page 2 of 3: Getting Started" announced on navigation
- **Password field descriptions** — HelpText on all API key fields ("Enter your Azure API key")
- **Control naming** — all buttons, checkboxes, textboxes have descriptive accessible names
- **ListBox items** — model/voice items describe name, language, and status

### Manage Models Crash Fix
- **Async catalog loading** — 1300+ model catalog now loads off the UI thread with `Parallel.ForEach`, preventing UI freeze and crash

### Single Instance Guard
- **Mutex prevents duplicate instances** — launching a second VoiceGarden.UI brings the existing window to the foreground

### Avalonia 12.1.0
- Upgraded from 11.2.7 to 12.1.0 — compiled bindings, performance, accessibility improvements
- Removed deprecated `Avalonia.Diagnostics` package

### CI Fixes
- **Stable download URL** — `https://github.com/AACTools/VoiceGarden-SAPI/releases/latest/download/VoiceGarden-release-layout.zip`

---

## What's New in v0.5.2

### Grid3 & System.Speech Compatibility
- **Cloud voices only via registry promotion** — Azure/Edge voices are no longer enumerated dynamically. Only voices promoted via "Install Selected" (HKLM registry tokens) appear in SAPI
- **Voice promotion fixed** — `PromoteElevated` now uses `reg.exe import` with UAC elevation
- **Voice enumerator deadlock fixed** — double mutex lock caused crash on first enumeration
- **No more voice flood** — only promoted voices appear in SAPI

### SSML & Speech Markdown via Web Speech API
- **PUA sentinel** — embed SSML or Speech Markdown via Unicode Private Use Area characters
- **SSML normalization** — adapter injects required `<speak>` attributes when missing
- **Speech Markdown syntax** — use `(text)[rate:"slow"]` format

### Chrome & Edge Support
- **Speech_OneCore registration** — voices appear in Chrome and Edge when promoted

### RustTtsWrapper 0.3.14
- SSML pass-through, Speech Markdown converter, voice selection, GetVoices crash all fixed

### MMS Model Data Fix
- 1143 MMS models now searchable with proper language names

### Localization (36 Languages)
- Full UI translation, automatic OS language detection, RTL support

### Onboarding & Installer
- 3-page wizard, version-gated, installer error fixes

---

## What's New in v0.4.0

### Major Architecture Changes
- **RustTtsWrapper Integration** — complete transition to Rust-based TTS wrapper
- Removed legacy DotNetTtsWrapper and EngineConfig components

### Breaking Changes
- **Removed Components** — DotNetTtsWrapper and EngineConfig no longer supported
- **Minimum Requirements** — Windows 10+
