# VoiceGarden-SAPI

> Forked from [NaturalVoiceSAPIAdapter](https://github.com/gexgd0419/NaturalVoiceSAPIAdapter). Developed at [openassistive/VoiceGarden-SAPI](https://github.com/openassistive/VoiceGarden-SAPI).

A [SAPI 5 text-to-speech engine][1] that connects **26 TTS engines** to any Windows application that supports SAPI voices — including Grid 3, Mind Express, Balabolka, Clicker, and any software using `System.Speech`.

Powered by [rust-tts-wrapper](https://github.com/AACTools/rust-tts-wrapper) for all synthesis, voice listing, and word boundary events.

## What voices are supported?

| Category | Engines | Cloud? |
|----------|---------|--------|
| **Offline neural** | SherpaOnnx (Kokoro, Piper, MMS, VITS, Matcha, Kitten) | No — fully local |
| **Offline on-device** | Phonon (Phonon 31m, English, 65 MB) | No — model downloaded by the speech runtime on demand |
| **Offline LLM-based** | Qwen3-TTS local (10 languages + zero-shot reference audio), OmniVoice local (600+ languages, voice cloning) | No — GGUF models downloaded on demand* |
| **Microsoft** | Azure Cognitive Services, Edge browser voices (credential-free) | Yes |
| **Cloud TTS** | OpenAI, Google Cloud, AWS Polly, ElevenLabs, Cartesia, Deepgram | Yes |
| **More cloud** | Watson, PlayHT, Wit.ai, Gemini, Qwen (Alibaba Cloud), Hume AI, xAI Grok, Fish Audio, Mistral, Murf, Unreal Speech, Resemble, Uplift AI, Models Lab | Yes |

All engines support **word boundary events** for word highlighting in AAC software (Azure/Google report real timings, the rest audio-scaled estimates), and an event fires as its word is spoken. SSML bookmarks from cloud engines fire as real `SPEI_TTSBOOKMARK` events. One limit: where a voice reports a sentence's words only once its audio is complete — as Phonon voices did up to the speech runtime's 1.21.4 ([#198](https://github.com/AACTools/rust-tts-wrapper/issues/198), fixed in its 1.21.6) — the adapter keeps each sentence back until it is made, so the events still follow the speech; it learns that of a voice from its first sentence, whose events therefore arrive together at the end.

## Quick Start

### Install
1. Download `setup.exe` from the [Releases][6] section.
2. Run `setup.exe` — one administrator prompt, at its start — it installs the MSI and **auto-registers** the SAPI adapter.
3. After installation, **VoiceGarden.UI.exe** launches automatically, without asking again, and opens its **quick start**.
4. In the quick start, choose your language and a voice, then click **Install this voice**. Voices marked *Offline* need no account, no key and — once downloaded — no internet; voices marked *Online* are Microsoft's Edge voices, free and without a key. VoiceGarden downloads the voice if it has to, installs it to SAPI, and makes sure the adapter is registered. The last page says which voice to pick in your speech app. **Hear it** plays a voice before you install it: from a short clip where the [TTS Voice Catalog dataset](https://github.com/willwade/TTS-Dataset) has one, or — for an offline voice with no clip — after fetching its model, the same download that installing it makes. The page says how many of the language's offline voices it lists, and can show more of them.
5. For more voices, and for services that need a key (Azure, OpenAI, Google…), use the main app: **Engines** → **Credentials** → **Voices**. To run the quick start again, **Advanced** → **Set up a voice**. Where it is known, the quick start's language list says which of those services have a voice for a language.
6. Restart your SAPI application (e.g., Grid 3) — the new voices appear in the voice list.

### Command line
`VoiceGarden.UI.exe` is also a command-line tool. Run it through `voicegarden`, a small
launcher installed beside it, from PowerShell, Windows Terminal or cmd:

```powershell
cd "$env:ProgramFiles(x86)\VoiceGardenSAPI"
.\voicegarden status                    # show registration status
.\voicegarden voices                    # list all SAPI voices
.\voicegarden models list               # list downloaded SherpaOnnx models
.\voicegarden models download <id>      # download a model
.\voicegarden models promote-all        # promote all models to SAPI (needs admin)
.\voicegarden promote --engine google --voice en-US-Wavenet-D --key API_KEY
.\voicegarden validate --engine azure --voice en-US-JennyNeural --key KEY --region uksouth
.\voicegarden localengines list                          # offline engines + model install state
.\voicegarden localengines download phonon               # the voices that need no token
.\voicegarden localengines download phonon phonon-31m-en # one named model
.\voicegarden localengines promote phonon                # promote its only downloaded voice to SAPI (needs admin; name one if several are downloaded)
.\voicegarden localengines promote-all                   # promote voices to SAPI (needs admin)
.\voicegarden clones targets                              # models on this machine that can clone
.\voicegarden clones create Mum kyutai-en-pocket-tts-int8 mum.wav --install   # clone + install (needs admin)
.\voicegarden clones list                                 # saved cloned voices
.\voicegarden quickstart                                  # what the quick start offers: its languages
.\voicegarden quickstart de                               # the voices it would offer for German
```

`voicegarden` runs the same command in VoiceGarden.UI.exe, waits for it to finish, and
returns its exit code. Calling VoiceGarden.UI.exe directly works too, with one difference:
it is a windowed program, so PowerShell returns to the prompt straight away and the output
arrives a moment later. Piping it (`.\VoiceGarden.UI.exe status | Out-Host`) makes PowerShell
wait. In scripts, pipe the output or use `voicegarden`, so the exit code is the command's.

### Phonon (offline)

`localengines` manages the offline engines the speech runtime catalogues itself (rust-tts-wrapper 1.21+):
- **phonon** — Phonon 31m (English), Apache-2.0, 65 MB. The runtime downloads, verifies and keeps the model in `%USERPROFILE%\.rust-tts-wrapper\phonon`; VoiceGarden lists no files or URLs of its own for it, so a model the runtime adds later appears without an app update
- **13 more voices (Phonon 40m, one per further language)** are gated on Hugging Face, flagged experimental by the runtime, and are CC-BY-NC 4.0 (non-commercial). They are listed once a Hugging Face token is entered for Phonon on the Credentials tab — an optional credential, the first voice needs none — or `HF_TOKEN` / `HUGGING_FACE_HUB_TOKEN` is set in the environment. The runtime reads the token from the process environment, so VoiceGarden lends it the stored one for the download only. The Hugging Face account must also have accepted each model's terms on its page; if it has not, the download stops with the runtime's message. The runtime lists two more of the family (a second English one, and Polish) but has not approved their files, so they are not offered ([#199](https://github.com/AACTools/rust-tts-wrapper/issues/199)). On the command line a gated model is downloaded only when it is named (`localengines download phonon phonon-40m-de`); `download phonon` alone takes the ones that need no token

Installing a voice writes a `Local-phonon-<model>` SAPI token carrying `EngineType`, `ModelId`, the model's sample rate and — once the model is installed — the voice id. Never a path, never a token. The adapter opens it with the runtime's `tts_create_for_model`, so the runtime resolves the model's files. A token that does carry other credentials (a `Key`, a model path) is opened with those, whatever else it names.

Known limits of Phonon voices: word events follow the speech, except those of the first sentence a voice speaks, which arrive together at the end. The runtime reports a Phonon sentence's words only once its audio is complete ([#198](https://github.com/AACTools/rust-tts-wrapper/issues/198)), so the adapter keeps each sentence back until it is made, and from a voice's second utterance on keeps the first one back as well. That costs no measurable time to the first sound on Phonon 31m: 3.8 s with the first sentence let out early, 3.0 to 4.9 s with it held, on a busy test machine. Rate and pitch are ignored — the engine declares no support for them, so an app's speed slider changes nothing — and the voices get no en-US/Arabic alias tokens. The Voices tab's tooltip says so per voice.

### Local GGUF engines (Qwen3-TTS, OmniVoice)

`localengines` also manages the GGUF-based offline engines (rust-tts-wrapper 1.6.5+, **experimental**: only in builds made with `-p:EnableExperimentalLocalEngines=true`):
- **qwen3-local** — Qwen3-TTS 0.6B (10 languages, default timbre; clones from a reference WAV + transcript). Models from [willwade/qwen3-tts-0.6b-gguf](https://huggingface.co/willwade/qwen3-tts-0.6b-gguf). CPU-heavy; speed varies a lot by machine (q8 is roughly half the weight of f16)
- **omnivoice-local** — 600+ languages. Models from [Serveurperso/OmniVoice-GGUF](https://huggingface.co/Serveurperso/OmniVoice-GGUF). Cloning is not available through the wrapper's C ABI yet ([rust-tts-wrapper#166](https://github.com/AACTools/rust-tts-wrapper/issues/166))

Models live in `%LOCALAPPDATA%\VoiceGardenSAPIAdapter\engines\<engine>`; promotion writes `Local-<engine>-<voice>` SAPI tokens (one per language for qwen3, single voice for OmniVoice).

### Voice cloning

Make a voice from a short recording — **Voices → "Clone a voice…"**, or the `clones` commands above. Everything stays on the computer.

| Model | How it clones | Transcript |
|---|---|---|
| **PocketTTS** (`kyutai-en-pocket-tts*`) | zero-shot from the reference clip (fast — near realtime on a typical CPU) | not needed |
| **ZipVoice** (`zipvoice-*`) | zero-shot from the reference clip | required |
| **Qwen3-TTS local** (experimental) | in-context cloning — accent and prosody, not just timbre | required |

The transcript can be filled in automatically (Windows speech recognition) and edited. The reference is copied and normalised to 24 kHz mono under `%LOCALAPPDATA%\VoiceGardenSAPIAdapter\clones\<name>`; installing writes a `Clone-<name>` SAPI token. Cloned voices use the same adapter path as every other voice (word highlighting included).

## System Requirements

- **OS:** Windows 7 SP1 or later (64-bit recommended; 32-bit supported with limitations)
- **Runtime:** .NET 8.0 desktop runtime (for VoiceGarden.UI)
- **For cloud voices:** Internet access + valid API key for the respective service

## Architecture

```
┌──────────────────────────────────────────────────────────┐
│  SAPI Application (Grid 3, Mind Express, Balabolka)     │
│                    │ SAPI 5 COM                          │
│  ┌─────────────────▼──────────────────────────────────┐  │
│  │  VoiceGardenSAPIAdapter.dll (C++ COM DLL)          │  │
│  │  • BuildSSML (SAPI fragments → SSML)               │  │
│  │  • Word boundary offset mapping                     │  │
│  │  • SSML marks → SPEI_TTSBOOKMARK (cloud engines)    │  │
│  │  • Audio streaming + silence compensation           │  │
│  │         │ loads via LoadLibrary                     │  │
│  │  ┌────────▼─────────────────────────────────┐   │  │
│  │  │  rust_tts_wrapper.dll (Rust)              │   │  │
│  │  │  • 22 engines (SherpaOnnx, Azure, Edge,   │   │  │
│  │  │    OpenAI, Google, ElevenLabs, Polly, ...)│   │  │
│  │  │  • Word boundaries (Azure/Google: real,   │   │  │
│  │  │    others: estimated)                     │   │  │
│  │  │  • Viseme events (Azure/Edge)             │   │  │
│  │  │  • Connection pooling (Azure/Edge WS)     │   │  │
│  │  │  • Sec-MS-GEC token (Edge voices)         │   │  │
│  │  │  • SherpaOnnx model auto-detection        │   │  │
│  │  │  • ABI canary: refuses pre-0.5 DLLs       │   │  │
│  │  └───────────────────────────────────────────┘   │  │
│  └────────────────────────────────────────────────────┘  │
│                                                           │
│  ┌─────────────────────────────────────────────────────┐ │
│  │  VoiceGarden.UI.exe (Avalonia .NET 8 app)           │ │
│  │  • Download/promote SherpaOnnx models               │ │
│  │  • Configure cloud engine credentials               │ │
│  │  • Register/unregister 32-bit + 64-bit DLLs         │ │
│  │  • Preview voices (via RustTtsWrapper.Bindings)      │ │
│  │  • Anonymous usage analytics (opt-in, PostHog EU)   │ │
│  └─────────────────────────────────────────────────────┘ │
└──────────────────────────────────────────────────────────┘
```

### Key Components

| Component | Description |
|-----------|-------------|
| `VoiceGardenSAPIAdapter/` | C++ SAPI COM DLL - SSML building, offset mapping, audio streaming. Loads `rust_tts_wrapper.dll` for all synthesis |
| `VoiceGardenSAPIAdapter/SynthesisPipeline.h` | How an utterance is spoken: the text cut into sentences, and each sentence's audio and word events queued in step for SAPI (see below) |
| `VoiceGardenSAPIAdapter/RustTts/` | C++ wrapper for the Rust DLL (dynamic loading, ABI canary, callback marshalling) |
| `VoiceGarden.UI/` | Avalonia UI app — quick start, configuration, model management, voice preview, analytics |
| `VoiceGarden.UI/Services/PiperSidecarGenerator.cs` | Generates piper `*.onnx.json` sidecars for sherpa-layout voices (piper config format; dormant-ready for engines that consume them) |
| `VoiceGarden.UI/Services/LanguageKey.cs`, `QuickStartCatalog.cs` | The quick start's rules, as plain functions: one key for a language however a catalogue spells it; which languages there are; the shortlist of voices for one of them |
| `VoiceGarden.UI/Services/KeyedLanguages.cs`, `KeyedLanguagesTable.g.cs`, `PreviewClipsTable.g.cs`, `scripts/build-catalog-snapshot.ps1` | What the quick start takes from the [TTS Voice Catalog dataset](https://github.com/willwade/TTS-Dataset): which languages the services that need a key cover, beside what the speech runtime lists without one; and a short clip of each voice the dataset has one for. The tables are committed snapshots, written by the script, so builds do not need the dataset |
| `VoiceGarden.UI/ViewModels/QuickStartViewModel.cs`, `VoiceGarden.UI/QuickStartWindow.axaml` | The quick start itself: choose a language, choose a voice, have it installed. The work behind it is in `Services/QuickStartActions.cs` |
| `VoiceGarden.UI/Services/VoiceCloneService.cs` | Voice cloning: clone store, reference normalisation (24 kHz mono), `Clone-<name>` SAPI token mapping |
| `VoiceGarden.UI.Tests/` | xunit tests: sidecar generator, local engines, voice cloning, the quick start's rules and flow |
| `assets/` + `scripts/generate-icons.py` | Brand icon source (shared with VoiceGarden-AVSynth) and the script that derives app.ico, logos and the installer icon |
| `SherpaOnnx/` | Model discovery (voice enumerator scans for installed models) |
| `Setup/` + `SetupLauncher/` | WiX MSI package + setup.exe bootstrapper |

### How the adapter speaks an utterance

SAPI keeps half a second of audio in front of the speaker, and holds an engine's write until the speaker has caught up. An engine that wrote to SAPI from the thread it synthesises on could never work ahead, so a voice that makes a whole sentence (or a whole cloud response) before any of it exists kept the listener waiting for the entire utterance.

`SynthesisPipeline.h` deals with that. The adapter around it does four things:

- **Speaks a sentence at a time, on a thread of its own.** Plain text is cut at sentence ends, and very short sentences go together. The first sentence goes to SAPI as soon as there is a cushion to play; each later one is kept until it is complete, so that its word events can be placed in step, and is made while the previous one plays, up to 15 seconds ahead of the speaker. Markup (the SSML and Speech Markdown a host sends after the `\uE000\uE001` prefix) goes to the runtime whole. A voice that hands its word events over only once a sentence is complete (Phonon) shows it in its first sentence; from then on the adapter keeps that voice's first sentence back too — one sentence of waiting against word events that follow the speech.
- **Places each word event against the audio, not against an estimate.** The runtime estimates a word's time at 150 words a minute. The event is placed where the audio had got to when the runtime handed the word over, so a voice that speaks faster or slower than that stays in step. A word whose time the runtime measured (a provider's own timing) goes at that time. Either way, if the text at the reported position is not the reported word, the event is moved onto the word.
- **Stops when SAPI asks.** When the host purges or skips, the adapter calls the runtime's `stop` and returns. The runtime's local engines check it between chunks and between sentences.
- **Passes SAPI's volume to the runtime.** Before, the volume set in Windows or in an app had no effect on any VoiceGarden voice.

## SherpaOnnx Offline Voices

Fully offline neural TTS — no internet, no API keys, no cloud dependency.

### Supported model types
- **Kokoro** — high-quality English models with multiple voices (`voices.bin`)
- **Piper** — fast, lightweight VITS models (many languages)
- **MMS** - Meta's Massively Multilingual Speech (1,100+ languages). The speech runtime has not checked these models, and VoiceGarden says so beside each one (**Unverified**): they work, and should be tried to see whether they sound right. In the Voices tab they come after the checked voices; in the quick start they are a last choice for a language. Such a voice reads only its own language's script.
- **VITS** — standard VITS models
- **Matcha** — matcha-TTS models with vocoder

### Downloading models
Models are stored in `%LOCALAPPDATA%\VoiceGardenSAPIAdapter\models\`. Download via:
- **UI:** SherpaOnnx tab → select models → Download Selected (built-in extraction, no 7-Zip needed)
- **CLI:** `VoiceGarden.UI.exe models download kokoro-en-v0_19`

### Grid 3 compatibility
Grid 3 (`System.Speech`) only selects voices from HKLM registry tokens. Use **Install to SAPI** to promote voices to HKLM. Word boundary events work with Grid3 (tested, no crash).

See `docs/troubleshooting-grid3-voice-activation.md` for detailed Grid 3 troubleshooting.

## Cloud Engine Configuration

### Azure Cognitive Services
1. Get a key from [Azure Portal](https://portal.azure.com/) → Speech service → Keys and Endpoint
2. In VoiceGarden.UI → Engine Config → Azure: enter key and region (e.g., `uksouth`)
3. Fetch voices → select → Install Selected

### Edge browser voices
Free, credential-free voices from Microsoft Edge's Read Aloud feature. Enable in Advanced settings → "Enable Edge browser voices". The Rust engine computes the Sec-MS-GEC token automatically.

Each Edge voice is installed under its own language: `de-DE-KatjaNeural` is a German (Germany) voice, which an app asks for by `xml:lang="de-DE"`. Earlier releases installed every Edge voice as English (US), and so did `voicegarden promote` for every voice; the app corrects those the next time it starts ([#20](https://github.com/openassistive/VoiceGarden-SAPI/issues/20)).

### Other engines (OpenAI, Google, ElevenLabs, etc.)
Each cloud engine needs its API key set in the Engine Config tab. Search voices by language name (e.g., "arabic", "gujarati") or voice ID.

## Testing

### Unit + integration (.NET)
```powershell
dotnet test VoiceGarden.UI.Tests\VoiceGarden.UI.Tests.csproj   # sidecar generator units
.\scripts\test-rust-dll-pin.ps1                                 # CI ships the csproj-pinned rust DLL
.\scripts\test-rust-abi.ps1                                     # export/ABI canary check incl. negative control
```

### Synthesis pipeline (no engine, no SAPI)
```powershell
.\scripts\test-synthesis-pipeline.ps1   # text cut into sentences; audio and word events in order
```

### Boundary crash test (Grid3 pattern)
```powershell
.\scripts\test-boundary-crash.ps1    # PromptBuilder with rate changes — reproduces Grid3 crash
```

### Word boundary events
```powershell
.\scripts\test-word-boundaries.ps1   # checks word text + position for each voice
```

### Cleanup (remove all custom voices)
```powershell
.\scripts\cleanup-voices.ps1            # removes Sherpa/Cloud/Edge tokens from HKLM + HKCU
.\scripts\cleanup-voices.ps1 -DryRun    # preview without deleting
```

### Manual test via SAPI COM
```powershell
Add-Type -AssemblyName "System.Speech"
$s = New-Object System.Speech.Synthesis.SpeechSynthesizer
$s.SelectVoice("kokoro-en-v0_19")       # or any voice name
$s.Speak("Hello, this is a test.")
```

## Building

### Prerequisites
- Visual Studio 2022 with C++ (MSVC v143)
- .NET 8.0 SDK
- [WiX Toolset v4](https://wixtoolset.org/) (for MSI)

### Local build
```powershell
.\download-sherpa-deps.ps1 -Platforms x64     # one-time: download SherpaOnnx native DLLs
.\scripts\build-release-local.ps1 -Configuration Release -Platforms x64 -BuildSetup -SkipSherpaDeps -SkipSubmodules
```

Output: `installer-output\VoiceGardenSAPIAdapter.msi`

### Icons

The app, bootstrapper, MSI and docs share one icon (the VoiceGarden homepage artwork, as used by VoiceGarden-AVSynth). Source SVG and PNG masters live in `assets/`; after changing them regenerate every derived file:

```powershell
python scripts\generate-icons.py     # app.ico, setup.ico, logo PNGs (needs Pillow)
```

### CI
GitHub Actions workflow at `.github/workflows/msbuild.yml` builds all components on every push:
- C++ adapter DLL (x64 + x86), after the synthesis pipeline tests
- VoiceGarden.UI (Avalonia app with RustTtsWrapper.Bindings)
- SherpaOnnxConfig + EngineConfig CLI tools
- .NET adapter
- MSI setup package (auto-registers DLL on install)

## Privacy

VoiceGarden.UI includes optional, anonymous usage analytics (PostHog, EU-hosted). Disabled by default. See `docs/PRIVACY.md` for full details.

## Libraries Used

**Primary:**
- [rust-tts-wrapper](https://github.com/AACTools/rust-tts-wrapper) — Rust TTS engine for all synthesis (21 engines, streaming, word boundaries)
- [RustTtsWrapper.Bindings](https://www.nuget.org/packages/RustTtsWrapper.Bindings) — .NET P/Invoke bindings for the Rust DLL
- [Avalonia UI](https://avaloniaui.net/) — .NET desktop UI framework
- [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) — MVVM framework
- [SharpCompress](https://github.com/adamhathcock/sharpcompress) — built-in model archive extraction

**C++ adapter dependencies:**
- [SherpaOnnx](https://github.com/k2-fsa/sherpa-onnx) — offline neural TTS native runtime
- Microsoft Azure Speech SDK — embedded TTS (DLL shim)
- OpenSSL, websocketpp, nlohmann/json, spdlog — legacy C++ networking (used by Azure SDK)

[1]: https://learn.microsoft.com/en-us/previous-versions/windows/desktop/ms717037(v=vs.85)
[6]: ../../releases
