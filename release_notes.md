# Release Notes

## What's New in v0.9.1

Kurdish and Tswana voices can be installed, each said to be unverified; every MMS voice says how large a download it is; and the speech runtime is 1.21.7. It contains everything in v0.9.0 and v0.8.0 as well.

### Kurdish and Tswana Voices
- **The Kurdish voice is offered: Berfin Renas, 23 MB, works offline.** So are the Tswana voice and Northern Kurdish in each of its three scripts. Each comes with **Unverified** beside it. The speech runtime had published the pronunciation data these voices need without validating it, and would not install it; its 1.21.7, carried here, installs it and says in its log that the locale is unvalidated. So the voices are there to be tried, and what they read is their own language's script
- **A voice whose pronunciation data the runtime cannot provide says so.** The Bulgarian Coqui voice is one, and the message no longer tells the user to check their connection

### The MMS Voices
- **Each says how large it is: about 109 MB.** The speech runtime's catalogue gave no size for any of the 1,139 of them until its 1.21.7
- A voice for a second script or a dialect of a language is listed under its language by the catalogue's own code now, where before only its name held it

### Voices Named for Their Training Data
- **A voice may not go by a service's name.** The speech runtime's catalogue names eight voices `google`, for the text-to-speech they were trained on. In Afrikaans the recommended offline voice was titled "Google", on a row that also named Google's service as one that needs a key. Such a voice is titled by its family now: "Mimic3 (Google)", "Piper (Google)"

### Build
- The repository no longer carries the `AzureSpeechSDKShim` submodule, and the build no longer fetches it. Nothing had built it since the Narrator voices were dropped, and fetching it was what timed out on the build service twice on the day v0.9.0 was released. Azure's voices are made by the speech runtime and never used it

## What's New in v0.9.0

Long text is spoken a sentence at a time, so it starts sooner, can be stopped at once and no longer cuts off; word events are placed where the words are spoken; the volume setting works; and a quick start installs a first voice for you. The speech runtime is rust-tts-wrapper 1.21.6. It contains everything in v0.8.0 as well, so Phonon is in it.

### Quick Start
- **The first run installs a voice for you.** The app opens on three pages: which language, which voice, install. The old first-run window only described what to do; it is gone
- **Languages are listed in their own words, with what there is for each**: how many voices work offline, whether free online ones exist, and — where it is known without a key — which services that need one cover the language. A box narrows the list as you type; a tick leaves only languages with offline voices
- **A language gets a shortlist, not the catalogue**: the best small offline voice and a second different one, one more worth knowing (the speech runtime's own small model, or a better-sounding larger one), and up to three free online voices. Your own variety of a language comes first, then the language's own region. Some 1,800 offline models and over 300 online ones are behind three to six choices. The rest stay in the main app
- **One button downloads the voice if it has to, installs it to SAPI, and registers the adapter** if it is not registered — a voice does nothing until it is. The last page says which voice to pick in the speech app, and to reopen the app if it was open
- **The usage-data choice is a box on that last page, unticked by default**, with what it shares beside it; the separate consent page is gone
- **Advanced tab → Set up a voice** runs it again at any time
- **The voice page says how many of the language's offline voices it lists** ("3 of the 36 offline voices for German are listed here"), and a button to show more, the suggested ones first. A model with several voices in it is not listed: it is chosen in the main app. The list scrolls where it is long: before, it could grow past the bottom of the window, and the voices at the end could not be reached
- On the command line, `voicegarden quickstart` lists the languages as the quick start sees them, and `voicegarden quickstart <language>` the voices it would offer. It installs nothing
- The quick start offers offline voices and Microsoft's Edge voices (online, free, no key). Services that need a key stay in the main app, and the language list says so
- **The language list says which services that need a key cover a language.** The speech runtime lists a service's voices only with a key, all but six services, so the list could not say whether Azure or ElevenLabs had a voice for a language. It now carries a table made from the [TTS Voice Catalog dataset](https://github.com/willwade/TTS-Dataset)'s catalogs, which were collected with keys: Azure, with 82 languages; Amazon Polly; ElevenLabs; IBM Watson; Murf; Uplift AI. It is a snapshot, taken when the app is built, and Gujarati's row now says "Also Azure, with a key". Nothing is said for Google, Gemini, Cartesia, DeepGram, Resemble, Fish Audio or Wit.ai, of which the dataset has no catalog. Where more than three services have a language, three are named and the rest counted
- New text is English in this release; the other languages fall back to it
- **"Hear it" plays any voice, before it is installed.** An offline voice is heard from a short clip of it where the [TTS Voice Catalog dataset](https://github.com/willwade/TTS-Dataset) has one: 154 of the offline models, and every Phonon voice. Where it has not, and the model is not on the computer yet, the model is fetched first, with its progress and a Cancel: the same download that installing the voice makes, so nothing is fetched twice
- **The catalogue does not say whether an offline voice is a woman or a man**, so the quick start does not say either: it offers two voices, and lets you listen once one is installed. Online voices do say, and the list shows it

### Long Text, a Sentence at a Time
- **The adapter now makes a sentence at a time, on a thread of its own**, and hands each one to SAPI while it makes the next. Before, it made the whole utterance before SAPI heard any of it. SAPI keeps half a second of audio in front of the speaker, so an engine that wrote to SAPI as it went could never work ahead
- **Speech starts after one sentence, however long the text.** An engine that makes a whole sentence, or a whole cloud response, before any of it exists used to keep the listener waiting for everything
- **Kokoro no longer stutters on long text.** A 2,500 character utterance played for 141.5 s of speech spread over 215.7 s, with 48 gaps that came to 70 s of silence. It now takes 145.0 s with no gap. (Measured into a stream that takes audio at the pace of a speaker.)
- **Edge voices no longer stop after a minute of a long utterance.** The speech runtime allows a WebSocket synthesis 60 seconds, and the engine used to be held to the speaker's pace: a 2,500 character utterance, 155 s of speech, came out as 74.5 s and then stopped with `Azure WebSocket synthesis timed out after 60 seconds`. A sentence a request leaves no request near the limit; the same utterance now comes out whole
- Very short sentences go together ("Yes. No. Maybe." is one piece) and a sentence longer than 400 characters is cut after a word. SSML and Speech Markdown sent after the `\uE000\uE001` prefix go to the runtime whole, as before

### Stopping
- **Stop and Skip now take effect at once.** A 2,500 character utterance purged 8 seconds in, then a short sentence: before, the new sentence could start 105 s later on Piper, 200 s on Kokoro, 136 s on Kyutai Pocket-TTS and 55 s on Edge, because the adapter was held until the whole utterance was made. Now 0.1 s, 2.3 s, 1.2 s and 0.1 s
- The adapter now calls the runtime's `stop` when SAPI asks for an utterance to be dropped. The runtime's local engines check it between chunks and between sentences; a cloud request already sent runs to its end

### Word Events Where the Words Are
- **A word's event is placed where the audio had got to when the runtime handed the word over**, not at the time the runtime had estimated for it. The runtime estimates at 150 words a minute, and a voice that speaks faster ran past the end of its own audio. On Piper amy-low (about 250 words a minute) the last third of a long sentence's words all arrived at the end and the rest were up to seconds late; a 22.05 kHz voice was a further 8.8% out, because a fixed 24 kHz was assumed. Now each sentence's first word fires as its speech begins (0 to 0.14 s before it, the model's own leading silence), and every word lands within 0.4 s of its place on the speaker
- **Every word event carries its word.** The text at the event's position, for its length, is the word, on Piper, Kokoro, Kyutai Pocket-TTS and Edge. Before, Edge's were a character or more to the left after the first comma, and further off the longer the utterance; an event whose text does not match is now moved onto its word
- **Word events follow the speech on Phonon voices too.** Up to the speech runtime's 1.21.4, a Phonon sentence's words were reported only once its audio was complete (AACTools/rust-tts-wrapper#198), so every sentence's events came together at its end. Two things put that right. The runtime's 1.21.6, which this release carries, reports them in step with the audio. And where a voice does report late, the adapter keeps a sentence back until it is made, which places its events across its own audio: it learns that of a voice from its first sentence, whose events then arrive together at its end, and every sentence after that is in step. On the runtime's 1.21.4 that was measured on Phonon 31m: the 24 words of a first sentence were heard at 24 distinct moments, in each of eight utterances, and holding the first sentence cost nothing measurable
- As before, voices without timings of their own give positions within a sentence that are estimates, spread over the sentence's real length

### Volume
- **The volume set in Windows or in an app now applies to VoiceGarden voices.** Before, it was read only on a path no voice uses. Checked through SAPI: at volume 0 a VoiceGarden voice produced full-volume audio; it now produces silence (Edge leaves a rounding residue 60 dB below full scale)
- The speed and pitch settings are still not passed on to offline voices

### Installer
- **setup.exe asks for administrator once.** It asked twice: once for Windows Installer, and again at the end for the configuration app. setup.exe ran unelevated and elevated only the installer; it then started the app unelevated, and the app asks for administrator at its launch. setup.exe now asks once, at its start, and the installer and the app both inherit it. Declining is reported as before, and the prompt now names setup.exe

### Voices the Runtime Has Not Checked
- **About 1,100 more offline voices are offered, each said to be unverified.** The speech runtime marks a model it has not checked itself, and since 23 November VoiceGarden hid every one of them. They are Meta's MMS models, for 1,074 languages; for 1,073 of those, the only offline voice there is. They are shown now with **Unverified** beside them. It means the model works, but nobody has listened to make sure it sounds right: whoever installs one should try it and see
  - In the **Voices tab** they come after the checked voices, and are found by language or by search as any other is
  - In the **quick start** a language with no checked voice is listed again, and its unverified voices are offered last, never as the one recommended. Such a voice is heard with words typed for it, or from a clip of it where the dataset has one, because it reads its own language's script alone: anything else comes out as a second of noise
  - A language Windows has no name for is shown as the catalogue names it, in English. Its voice is installed as English (US), which is what SAPI calls a language it does not know, so it is chosen by its name
- **A download that fails halfway no longer leaves what looks like an installed voice.** Models fetched file by file, MMS among them, were written under their own names as they arrived. A `model.onnx` whose download died stayed behind without its `tokens.txt`: the Voices tab offered it for install, and the runtime then refused it. Files now take their names only once all of them are there
- **Where a language has no Piper or Kokoro voice, the quick start offers whatever checked voice it has.** For Gujarati that is the runtime's distilled model; before, the voice was counted and none was offered

### Fixes
- **Inline SSML sent after the `\uE000\uE001` prefix is no longer read out by offline voices.** For a model with no SSML support of its own, the speech runtime passed the markup's attributes to it as text, so a Piper voice said "version one point zero, xmlns…" before the sentence: several seconds, and 13 to 28 s on Kyutai Pocket-TTS. The runtime's 1.21.6, carried here, strips them (AACTools/rust-tts-wrapper#201). v0.7.1 and v0.8.0 have it so
- **Edge voices are installed under their own language** ([#20](https://github.com/openassistive/VoiceGarden-SAPI/issues/20)). A German Edge voice was registered as an English (US) one, so an app looking for a German voice did not find it, and `xml:lang="de-DE"` in SSML switched to another voice. The speech runtime describes a cloud voice's language in words, with the tag in brackets — "German (Germany) [de-DE]" — and that could not be read as a language. Voices installed from the command line had the same fault, there because no language was passed at all. Both give the voice's own language now, and `voicegarden promote` takes `--language`. Voices that an earlier release installed the wrong way are corrected the next time the app starts
- **Edge voices no longer fail with "403 Forbidden" on every synthesis** ([#20](https://github.com/openassistive/VoiceGarden-SAPI/issues/20)). Microsoft changed what its Edge service accepts. v0.6.0 dates from August and carries a speech runtime from before that was answered, in the runtime's 1.16.3 on 23 November; this release carries 1.21.6. Seen working here on Windows 11: the Windows 10 machine that reported it has not been tried
- When an online voice cannot speak, the call still ends without an error and with no sound. The reason is in the log (`%LOCALAPPDATA%\VoiceGardenSAPIAdapter\log.txt`)

### Not in This Release
- **Kurdish, Bulgarian and Tswana offline voices.** The speech runtime's 1.21.6 publishes the pronunciation data that the Kurdish Piper voice, the Bulgarian Coqui one and the Tswana Mimic3 one need, and has not checked it yet, and gives it to no installer until it has, so VoiceGarden offers none of them. They come when it has
- **A voice slower than real time still pauses between sentences.** On the test machine Kokoro makes about a second of speech in a second, and only just keeps up
- **If the screen is locked while a voice is speaking, that sentence stops and SAPI never reports it as finished.** Windows closes SAPI's audio output when the session locks. The adapter lets go at once — nothing is left running in it, and the next utterance an app asks for plays — but SAPI goes on waiting for audio that cannot finish, so an app that waits for the sentence to end, or queues the next one behind it, waits until it stops or replaces the utterance itself; and that next utterance plays without its word highlighting. Seen on an Insider build (26300), with an audible and a silent voice; not tried on a release build
- Up to 15 seconds of a voice's audio is kept ready for the speaker, so up to that much of its work is thrown away when speech is stopped

---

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
- **The volume set in Windows or in an app does not change any VoiceGarden voice.** The adapter reads SAPI's volume only on a path it never takes, so a Phonon voice speaks at full volume whatever the setting. Checked through SAPI: at volume 0 the Windows voices hand over silence and a VoiceGarden voice hands over full-volume audio. This is so on v0.7.1 for every voice and is not new in this release. It is fixed in v0.9.0, above
- **A gated voice has been downloaded from start to finish once, and has not been heard through SAPI.** With a token whose account Hugging Face had accepted for the model, the German voice (Phonon 40m, 75 MB) downloaded through the app's Download button and verified. Installing it into SAPI needs an administrator's approval, which was not given during that check, so a gated voice has not yet been heard through the adapter; the English voice that needs no token has. Without a valid token the download stops with the runtime's own message
- **Word highlighting does not follow the speech for Phonon voices yet.** The speech runtime reports a Phonon sentence's words only once the whole sentence's audio is made, so an app that highlights each word as it is spoken gets all the word events together at the end. Piper voices are not affected: their words still arrive one at a time. The fix belongs in the speech runtime (AACTools/rust-tts-wrapper#198). v0.9.0, above, keeps a sentence back until it is made, which meets this from a voice's second utterance on
- **Phonon voices get no alias voices.** Sherpa and cloud voices can be given an extra English (US) or Arabic alias from the Advanced settings, so apps set to those languages can find them. Phonon voices cannot yet, and the Arabic Phonon voice is the case that setting exists for
- **Two of the gated Phonon models are not offered.** The runtime lists a second English one and Polish, but has not approved their files, so they cannot be downloaded even with a token (AACTools/rust-tts-wrapper#199)
- **Other administrator prompts still time out** — installing a Sherpa-ONNX model or a cloned voice, and registering the adapter, give up after 30 to 60 seconds without an answer
- **A Phonon checkpoint folder of your own** — the app offers the runtime's catalogue models only; it has no screen for pointing a voice at a folder downloaded by hand
- Qwen3-TTS local and OmniVoice local stay off in this installer, as in v0.7.0
- floravox is not supported
- The new text for Phonon is English-only in this release, on the Engines, Credentials and Voices tabs; it falls back to English in other languages

---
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
- **Stable download URL** — `https://github.com/openassistive/VoiceGarden-SAPI/releases/latest/download/VoiceGarden-release-layout.zip`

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
