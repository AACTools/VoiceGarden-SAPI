#Requires -Version 5.1
<#
.SYNOPSIS
    Makes a stand-in reference recording for the cloning demo.

.DESCRIPTION
    Speaks one sentence with a VoiceGarden voice that is already installed in
    SAPI and saves it as a WAV. The demo only needs "a few seconds of clear
    speech", so this is enough to rehearse and to record with. For the published
    recording, a short clip of a real voice sounds better:

        $env:DEMO_REFERENCE_WAV = "$env:USERPROFILE\clips\voice.wav"

    Whatever is used goes on the public website twice over: as the file path in
    the terminal and as the cloned voice in the audio. Keep it to a voice you
    are happy to publish, and keep the path free of your name (the demo shows
    only the variable name, but `clones list` prints the folder).

.EXAMPLE
    ./scripts/demo/New-ReferenceWav.ps1
    ./scripts/demo/New-ReferenceWav.ps1 -Voice 'En-V0 kokoro en v0 19' -Path C:\clips\reference.wav
#>
[CmdletBinding()]
param(
    [string]$Path = (Join-Path ([Environment]::GetFolderPath('MyVideos')) 'VoiceGarden-demo\reference.wav'),
    [string]$Voice = '',
    [string]$Text = 'This is a short reference recording, made for the Voice Garden cloning demo.'
)

Add-Type -AssemblyName System.Speech
$synth = New-Object System.Speech.Synthesis.SpeechSynthesizer
try {
    $names = @($synth.GetInstalledVoices() | ForEach-Object { $_.VoiceInfo.Name })
    $pick = if ($Voice) { $Voice } else { $names | Where-Object { $_ -match '(?i)kokoro|amy|glados' -and $_ -notmatch '(?i)cloned' } | Select-Object -First 1 }
    if (-not $pick) { throw "No VoiceGarden voice is installed in SAPI to make the recording with. Pass -Voice, or install a voice first." }
    $synth.SelectVoice($pick)
    $folder = Split-Path -Parent $Path
    if ($folder) { New-Item -ItemType Directory -Force -Path $folder | Out-Null }
    $synth.SetOutputToWaveFile($Path)
    $synth.Speak($Text)
} finally { $synth.Dispose() }

$bytes = (Get-Item -LiteralPath $Path).Length
"Made $Path with the voice '$pick' ($([Math]::Round($bytes / 1KB)) KB)."
"Use it for the demo:  `$env:DEMO_REFERENCE_WAV = '$Path'"
