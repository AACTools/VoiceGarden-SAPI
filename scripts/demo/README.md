# Demo videos: Windows (SAPI) platform

Short, repeatable recordings of VoiceGarden-SAPI for the
[voice-garden-website](https://github.com/AACTools/voice-garden-website). This
is the Windows counterpart of `scripts/demo` in VoiceGarden-SPD: a demo that
runs itself at a human pace, so recording one is "start the recorder, run the
script, stop the recorder".

| Script | What it is |
|---|---|
| `demo.ps1` | The command-line demo. Types each command, then runs it for real. |
| `demo-ui.ps1` | The app demo. Opens the app and drives it with the real mouse and keyboard. |
| `record.ps1` | The recorder. Runs a scene, starts and stops recording around it, and writes the website's files. |
| `New-ReferenceWav.ps1` | Makes a stand-in reference recording for the cloning scenes. |
| `lib/DemoTools.ps1`, `lib/Native.cs` | Shared helpers: pacing, the event log, input, UI Automation look-ups, mp4 reading. |

Needs PowerShell 7 or Windows PowerShell 5.1, and nothing installed: the
scripts use APIs that ship with Windows.

## What to record

| Scene | Records with | What it shows |
|---|---|---|
| `status` | `demo.ps1` | `status`, then the voices installed in SAPI |
| `local-voice` | `demo.ps1` | `models list`, then PowerShell speaks an offline voice through SAPI |
| `cloning` | `demo.ps1` | `clones create … --install`, then the clone speaks |
| `cloud` | `demo.ps1` | an Azure voice; the key stays in an environment variable |
| `word-timing` | `demo.ps1` | the SAPI word event for every word. Not ready, see below |
| `ui-voices` | `demo-ui.ps1` | the Voices tab: search, preview |
| `ui-cloning` | `demo-ui.ps1` | "Clone a voice": name, reference recording, save, preview |

SPD's sixth scene (a real app: Orca reading) has its Windows equivalent in
Grid 3, Balabolka or Narrator speaking with a VoiceGarden voice. That is a
desktop capture to make by hand: install a voice, point the app at it, record.

## Recording

With the Snipping Tool, which is already on Windows 11 and records system
audio:

```powershell
cd VoiceGarden-SAPI
$env:DEMO_REFERENCE_WAV = "$env:USERPROFILE\clips\reference.wav"   # 5-20 s of clear speech
./scripts/demo/record.ps1 -Scene ui-cloning -Elevate
```

It opens the Snipping Tool's recorder: drag a box around the window the script
names, click Start, and press Enter in the script's window once the countdown
ends. The scene runs. Press Stop, press Enter, and the files are written to
`%USERPROFILE%\Videos\VoiceGarden-demo`.

`-Elevate` asks for administrator permission once, up front. Installing a voice
into SAPI writes to HKLM, so it is what lets the cloning scenes show the
install. Without it they save the voice and skip that step, and say so in the
recording. `-Out` changes where files go.

Other recorders: `-Recorder manual` for any tool (the same two presses of
Enter, then the path of the file), and `-Recorder none` to rehearse or to
record by hand and finish afterwards with `-Finalize`:

```powershell
./scripts/demo/record.ps1 -Scene cloning -Recorder none    # runs the scene, keeps its log
./scripts/demo/record.ps1 -Finalize <take folder> -VideoFile <video.mp4>
```

Run a demo on its own to see it without recording:

```powershell
./scripts/demo/demo.ps1 -Scene local-voice
./scripts/demo/demo-ui.ps1 -Scene voices
```

### What comes out

The website's player uses four or five files per clip (`lib/demos.ts`;
`public/demos/README.md` on the website). `record.ps1` writes them:

| File | Made by |
|---|---|
| `<scene>.mp4` | the recorder |
| `posters/<scene>.jpg` | a capture of the window as the scene ends, which is the last frame |
| `captions/<scene>.vtt` | the demo's own log of when each line is spoken |
| `<scene>.transcript.md` | the demo's log of what was typed and printed, or the steps taken |

Captions come from the demo's clock, not from guessing at the audio: the demo
logs the moment each line starts and ends, and `record.ps1` lines that clock up
with the start of the recording. For the Snipping Tool that start is exact,
because the tool stamps each file with the time recording began (checked
against four existing recordings: that time plus the clip's length is the time
in the file name). It also prints the `duration`, `width` and `height` for
`lib/demos.ts`.

`transcript` on the website is filled from `.cast` files by
`scripts/demo-transcripts.py`. These recordings are not terminal recordings, so
paste `<scene>.transcript.md` into `lib/demo-transcripts.json` instead.

## Keeping the video tight

Prepare before recording. Downloads and model loads are the only slow parts.

- **Voices.** Have the voices the scenes use installed in SAPI first (the
  Voices tab, or `models promote-all`). `record.ps1` loads the local voice's
  model before the take, so the first caption is not pushed early by it.
- **Cloning.** Have PocketTTS downloaded. `clones targets` lists what can clone.
- **Reference recording.** 5-20 seconds of clear speech, no music. No clip to
  hand? `./scripts/demo/New-ReferenceWav.ps1` makes a stand-in with an
  installed voice.
- **Cloud.** `DEMO_AZURE_KEY` and `DEMO_AZURE_REGION` in the environment. The
  recording only ever shows the variable names, and the scene is skipped, not
  failed, when the key is unset.
- **Window.** A PowerShell window at least 110 columns wide, zoomed until the
  text is easy to read (`Ctrl` and `+`).

A clone the demo made is removed before the next run, so the scene that
creates it can be recorded again. The demo marks its own clones with a
`.voicegarden-demo` file and leaves every other voice alone.

Pacing knobs: `-TypeDelay` (seconds per character, default 0.02) and `-Pause`
(seconds after each step, default 0.6; the UI demo starts at 0.9).

Everything here is published. Watch each take for names, paths and keys before
it goes on the website. The prompt shows only a folder's name, and the demo
reads the reference recording from a variable, but check the picture too.

## Found the hard way

**`VoiceGarden.UI.exe status` used to print nothing at a PowerShell prompt.**
The program is a windowed-subsystem application; typed on its own, PowerShell
neither attached its output nor waited for it, so the recording showed
`VoiceGarden.UI.exe status | Out-Host`. Fixed in the program: `voicegarden.cmd`,
beside the executable, runs the command and waits for it, and the program
attaches to the console it was started from. The README's examples and the
recording now show the same thing, `voicegarden status`. The demo checks that
`voicegarden.cmd` is there and refuses a build that predates it.

**Word events used to arrive together at the end of an utterance.**
`word-timing` shows the SAPI word event, which is what highlights words in
Grid 3 and other apps. For a built-in Windows voice the events arrive as each
word is spoken. Measured here for a VoiceGarden Piper voice with wrapper
1.18.0, with the same code: all seven events arrived together at the end. The
adapter writes audio to SAPI on the same thread, and SAPI holds each write
until that audio has played; the wrapper reported a sentence's word boundaries
only after its audio. Fixed in rust-tts-wrapper 1.18.2, which hands a
sentence's words over in step with its audio. With 1.18.1 or earlier the
scene records events arriving together; it needs 1.18.2 or later to publish.

**The CLI prints UTF-8.** The demo tells PowerShell so. Without it the dash in
`PocketTTS — …` arrives as `?`.

**A locked desktop stops everything.** Mouse and keyboard input, and screen
capture, need the desktop unlocked. The UI demo and the recorder check and say
so.

## wcap: recording without touching the mouse

`-Recorder wcap` is unattended. [wcap](https://github.com/mmozeiko/wcap) takes
no command line: its settings are an `wcap.ini` beside the exe, and
Ctrl+Win+PrintScreen starts and stops a capture of the active window. The
script writes the ini for each take (no border, client area only, 30 fps, the
app's own audio for the UI scenes) and sends the hotkey. `-InstallRecorder`
downloads `wcap-x64.exe` into `scripts/demo/.tools`.

This path has not been recorded with yet. When you first try it:

- Its README warns that antivirus software can flag a false positive on the
  downloaded exe. That matters most on a managed machine.
- It captures whichever window is active when the hotkey lands. The script
  brings the app forward for the UI scenes; for the command-line scenes it
  relies on the new PowerShell window having taken focus.
- If it does not suit, the Snipping Tool route does the same job with two
  clicks.
