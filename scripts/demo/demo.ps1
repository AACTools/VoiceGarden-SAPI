#Requires -Version 5.1
<#
.SYNOPSIS
    Self-running, paced VoiceGarden-SAPI demo for recording: the Windows (SAPI)
    counterpart of VoiceGarden-SPD's scripts/demo/demo.sh.

.DESCRIPTION
    Every command is typed visibly, then executed for real. Record the window
    it runs in while it runs: record.ps1 does that, or press Record in the
    Snipping Tool and start this script. Use a window at least 110 columns wide.

        ./scripts/demo/demo.ps1                  # scenes 1-5 in one go
        ./scripts/demo/demo.ps1 -Scene cloning   # scene 3 only

    Scenes
      1  status       install check + voice inventory
      2  local-voice  an offline voice, spoken through SAPI by plain PowerShell
      3  cloning      a few seconds of audio becomes a voice, which then speaks
      4  cloud        an Azure voice; the key stays in an environment variable
      5  word-timing  the SAPI word event for every word

    Installing a voice into SAPI writes to HKLM. Run this in an administrator
    PowerShell (record.ps1 -Elevate opens one) and scene 3 shows `--install`
    working in the recording; otherwise that flag is left out.

    Safety: cloud keys are never displayed. Scene 4 reads $env:DEMO_AZURE_KEY
    and $env:DEMO_AZURE_REGION, so the recording only ever shows the variable
    names, and it is skipped when the key is unset.

    A clone made by scene 3 is removed before the next run, so the scene can be
    re-recorded. Only a clone this script created is ever removed (it leaves a
    marker file in the clone's folder).

.PARAMETER ReferenceWav
    5-20 seconds of clean speech for the cloning scene. Defaults to
    $env:DEMO_REFERENCE_WAV. What the recording shows is the variable name.
#>
[CmdletBinding()]
param(
    [ValidateSet('all', '1', '2', '3', '4', '5', 'status', 'local-voice', 'cloning', 'cloud', 'word-timing')]
    [string]$Scene = 'all',
    [string]$VgExe,
    [string]$ReferenceWav = $env:DEMO_REFERENCE_WAV,
    [string]$CloneName = 'Mum',
    [string]$LocalVoice = 'piper-en_US-glados',
    [double]$TypeDelay = 0.02,
    [double]$Pause = 0.6,
    [switch]$BareCli,
    [string]$GoFile,
    [string]$EventLog
)

. (Join-Path $PSScriptRoot 'lib/DemoTools.ps1')

$sceneNumber = @{ status = 1; 'local-voice' = 2; cloning = 3; cloud = 4; 'word-timing' = 5 }
function want([int]$N) { $Scene -eq 'all' -or $Scene -eq "$N" -or $sceneNumber[$Scene] -eq $N }

# --------------------------------------------------------------------- set-up (off camera)
function Speak-Logged {
    # The execution behind `$vg.Speak(...)`: speaks, and records when.
    param([Parameter(Mandatory)]$Synth, [Parameter(Mandatory)][string]$Text)
    $t0 = Get-DemoTime
    $Synth.Speak($Text)
    Write-DemoEvent -Kind speech -Text $Text -Start $t0 -End (Get-DemoTime)
}
$script:SapiOnCamera = $false
function Ensure-Sapi {
    # The two lines any Windows app needs. Typed once per recording, at the
    # first scene that speaks. DOT-SOURCE the call, so $vg lands in the
    # script's scope where the later lines can see it.
    if ($script:SapiOnCamera) { return }
    $script:SapiOnCamera = $true
    . Invoke-Typed 'Add-Type -AssemblyName System.Speech' @typing
    . Invoke-Typed '$vg = New-Object System.Speech.Synthesis.SpeechSynthesizer' @typing
}
function Find-CloneTarget {
    # A cloning model on this machine that needs no transcript (PocketTTS).
    $targets = Get-VgOutput clones, targets
    foreach ($l in $targets) {
        if ($l -match '^\s*(kyutai-en-pocket-tts\S*|pocket\S*)\s' -and $l -notmatch 'transcript required') {
            return [pscustomobject]@{ Id = $Matches[1]; Family = 'PocketTTS'; EngineLabel = 'Sherpa zero-shot' }
        }
    }
    foreach ($l in $targets) {
        if ($l -match '^\s*(\S+)\s' -and $l -notmatch 'transcript required' -and $l -notmatch 'qwen3') {
            return [pscustomobject]@{ Id = $Matches[1]; Family = 'A zero-shot model'; EngineLabel = 'Sherpa zero-shot' }
        }
    }
    $null
}

$script:VgExe = Find-VgExe -VgExe $VgExe
$VgExe = $script:VgExe
$env:PATH = "$(Split-Path -Parent $VgExe);$env:PATH"     # so the recording reads `VoiceGarden.UI.exe ...`
# The CLI prints UTF-8; say so, or characters such as the dash in "PocketTTS - …" arrive as "?".
try { [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false) } catch { }
$isAdmin = Test-IsAdmin
$typing = @{ Delay = $TypeDelay; Hold = $Pause }

# VoiceGarden.UI.exe is a windowed-subsystem program: typed on its own at a
# PowerShell prompt it prints nothing and PowerShell does not wait for it. In a
# pipeline it behaves, so the recording shows the piped form. (-BareCli types
# the README's bare form, for a build that attaches to the console itself.)
$cli = if ($BareCli) { '' } else { ' | Out-Host' }
$cliList = if ($BareCli) { '' } else { ' | Select-Object -First 8' }
$cliTargets = if ($BareCli) { '' } else { ' | Select-Object -First 6' }

$leaf = Split-Path -Leaf (Get-Location).Path
if ($leaf -eq $env:USERNAME -or $leaf -eq $env:USERPROFILE) { $script:DemoPromptLabel = 'VoiceGarden' }   # keep personal names out of the recording

# --------------------------------------------------------------------- go
if (-not (Wait-GoFile -GoFile $GoFile)) { throw "Timed out waiting for $GoFile." }
# On camera this starts the take from a clean screen. With no console behind
# the host (a headless test run) Clear-Host errors, which is harmless there.
$ErrorActionPreference = 'SilentlyContinue'; Clear-Host; $ErrorActionPreference = 'Continue'
Start-DemoClock -EventLog $EventLog

# 1 - install check + voice inventory ------------------------------------------------
if (want 1) {
    Write-Section '1 - install check + voice inventory'
    . Invoke-Typed ('VoiceGarden.UI.exe status' + $cli) -As { Invoke-Vg status } @typing
    Write-Note 'the voices installed in SAPI' -Pause $Pause
    . Invoke-Typed ('VoiceGarden.UI.exe promoted' + $cliList) -As { Invoke-Vg promoted | Select-Object -First 8 } @typing
}

# 2 - a local voice, offline ---------------------------------------------------------
if (want 2) {
    Write-Section '2 - a local voice, offline'
    Write-Note 'the offline models on this machine, and which are already in SAPI' -Pause $Pause
    . Invoke-Typed ('VoiceGarden.UI.exe models list' + $cliList) -As { Invoke-Vg models, list | Select-Object -First 8 } @typing
    Write-Note 'any Windows app speaks them through SAPI. Here: PowerShell and the .NET that ships with Windows' -Pause $Pause
    . Ensure-Sapi
    $installedVoices = @(Get-InstalledVoiceNames)
    $voice = if ($installedVoices -contains $LocalVoice) { $LocalVoice } else { $installedVoices | Where-Object { $_ -notlike 'Microsoft *' } | Select-Object -First 1 }
    if (-not $voice) { throw "No VoiceGarden voice is installed in SAPI. Install one first (the Voices tab, or models promote-all)." }
    if ($voice -ne $LocalVoice) { Write-Note "using '$voice', the offline voice installed here (-LocalVoice chooses another)" -Pause $Pause }
    . Invoke-Typed ('$vg.SelectVoice(''' + $voice + ''')') -As { $vg.SelectVoice($voice) } @typing
    . Invoke-Typed '$vg.Speak(''Hello from Voice Garden. This voice runs offline, on this computer.'')' -As {
        Speak-Logged $vg 'Hello from Voice Garden. This voice runs offline, on this computer.'
    } @typing
}

# 3 - clone a voice from a few seconds of audio ---------------------------------------
if (want 3) {
    Write-Section '3 - clone a voice from a few seconds of audio'
    $cloneTarget = Find-CloneTarget
    if (-not $cloneTarget) {
        Write-Note 'no cloning model is installed: download PocketTTS first (Voices tab), then record this scene again' -Pause $Pause
    } elseif (-not $ReferenceWav -or -not (Test-Path -LiteralPath $ReferenceWav)) {
        Write-Note 'skipped: set DEMO_REFERENCE_WAV to a WAV of 5-20 seconds of clear speech' -Pause $Pause
    } elseif (-not (Clear-VgDemoClone -Name $CloneName)) {
        Write-Note "skipped: a voice called '$CloneName' already exists and was not made by this demo (-CloneName picks another name)" -Pause $Pause
    } else {
        Write-Note "$($cloneTarget.Family) clones from the reference recording alone - no transcript needed" -Pause $Pause
        . Invoke-Typed ('VoiceGarden.UI.exe clones targets' + $cliTargets) -As { Invoke-Vg clones, targets | Select-Object -First 6 } @typing
        . Invoke-Typed '$recording = "$env:DEMO_REFERENCE_WAV"' -As { $recording = $ReferenceWav } @typing
        $installFlag = if ($isAdmin) { ' --install' } else { '' }
        if (-not $isAdmin) { Write-Note 'installing into SAPI needs an administrator PowerShell, so this take saves the voice only (record.ps1 -Elevate shows the install too)' -Pause $Pause }
        $createAs = if ($isAdmin) { { Invoke-Vg clones, create, $CloneName, $cloneTarget.Id, $recording, --install } } else { { Invoke-Vg clones, create, $CloneName, $cloneTarget.Id, $recording } }
        . Invoke-Typed ('VoiceGarden.UI.exe clones create {0} {1} $recording{2}{3}' -f $CloneName, $cloneTarget.Id, $installFlag, $cli) -As $createAs @typing
        Mark-VgDemoClone -Name $CloneName
        . Invoke-Typed ('VoiceGarden.UI.exe clones list' + $cli) -As { Invoke-Vg clones, list } @typing

        $cloneVoice = '{0} (cloned, {1})' -f $CloneName, $cloneTarget.EngineLabel
        # After `clones create --install` the voice is in SAPI. Without it, it is
        # only if an earlier (elevated) take installed it. "not installed" must
        # not count, hence the look-behind.
        $listNow = @(Get-VgOutput clones, list)
        $isInstalled = @($listNow | Where-Object { $_ -match ('^\s{0,2}' + [regex]::Escape($CloneName) + '\s') -and $_ -match '(?<!not )installed' }).Count -gt 0
        if ($isInstalled) {
            . Ensure-Sapi
            . Invoke-Typed ('$vg.SelectVoice(''' + $cloneVoice + ''')') -As { $vg.SelectVoice($cloneVoice) } @typing
            . Invoke-Typed '$vg.Speak(''This is my cloned voice.'')' -As { Speak-Logged $vg 'This is my cloned voice.' } @typing
        } else {
            Write-Note 'the voice is saved. Install it with `clones install`, or record this scene from an administrator PowerShell, to hear it in SAPI apps' -Pause $Pause
        }
    }
}

# 4 - cloud voices: the key stays in the environment ----------------------------------
if (want 4) {
    Write-Section '4 - cloud voices: the key stays in the environment'
    if (-not $env:DEMO_AZURE_KEY) {
        Write-Note 'DEMO_AZURE_KEY is not set, so this scene is skipped (it never shows a key)' -Pause $Pause
    } elseif (-not $isAdmin) {
        Write-Note 'installing a cloud voice into SAPI needs an administrator PowerShell; record.ps1 -Elevate runs this scene with it' -Pause $Pause
    } else {
        Write-Note 'the key is read from the environment, so the recording only ever shows its name' -Pause $Pause
        . Invoke-Typed '$key = $env:DEMO_AZURE_KEY' -As { $key = $env:DEMO_AZURE_KEY } @typing
        . Invoke-Typed '$region = $env:DEMO_AZURE_REGION' -As { $region = $env:DEMO_AZURE_REGION } @typing
        . Invoke-Typed ('VoiceGarden.UI.exe validate --engine azure --key $key --region $region' + $cli) -As { Invoke-Vg validate, --engine, azure, --key, $key, --region, $region } @typing
        $before = @(Get-InstalledVoiceNames)
        . Invoke-Typed ('VoiceGarden.UI.exe promote --engine azure --voice en-GB-SoniaNeural --key $key --region $region' + $cli) -As { Invoke-Vg promote, --engine, azure, --voice, en-GB-SoniaNeural, --key, $key, --region, $region } @typing
        $azureVoice = @(Get-InstalledVoiceNames) | Where-Object { $before -notcontains $_ } | Select-Object -First 1
        if ($azureVoice) {
            . Ensure-Sapi
            . Invoke-Typed ('$vg.SelectVoice(''' + $azureVoice + ''')') -As { $vg.SelectVoice($azureVoice) } @typing
            . Invoke-Typed '$vg.Speak(''Hello from Azure.'')' -As { Speak-Logged $vg 'Hello from Azure.' } @typing
        }
    }
}

# 5 - word timing -------------------------------------------------------------------
if (want 5) {
    Write-Section '5 - word timing: the SAPI event for every word'
    Write-Note 'SAPI reports each word as it is spoken. The same event drives word highlighting in Grid 3 and other apps' -Pause $Pause
    . Ensure-Sapi
    if ($vg.Voice.Name -ne $LocalVoice -and (@(Get-InstalledVoiceNames) -contains $LocalVoice)) {
        . Invoke-Typed ('$vg.SelectVoice(''' + $LocalVoice + ''')') -As { $vg.SelectVoice($LocalVoice) } @typing
    }
    . Invoke-Typed 'Register-ObjectEvent $vg SpeakProgress -Action { Write-Host ("  {0,5:N2}s  {1}" -f $global:t.Elapsed.TotalSeconds, $EventArgs.Text) }' -As {
        # An event handler's pipeline output is not shown; Write-Host is.
        Register-ObjectEvent $vg SpeakProgress -SourceIdentifier VgDemoWords -Action { Write-Host ('  {0,5:N2}s  {1}' -f $global:t.Elapsed.TotalSeconds, $EventArgs.Text) } | Out-Null
    } @typing
    . Invoke-Typed '$global:t = [Diagnostics.Stopwatch]::StartNew()' -As { $global:t = [Diagnostics.Stopwatch]::StartNew() } @typing
    $t0 = Get-DemoTime
    . Invoke-Typed '$vg.SpeakAsync(''Voice Garden speaks every word on time.'')' -As {
        $vg.SpeakAsync('Voice Garden speaks every word on time.') | Out-Null
        while ($vg.State -ne [System.Speech.Synthesis.SynthesizerState]::Ready) { Start-Sleep -Milliseconds 30 }
        Start-Sleep -Milliseconds 500
    } @typing
    Write-DemoEvent -Kind speech -Text 'Voice Garden speaks every word on time.' -Start $t0 -End (Get-DemoTime)
    . Invoke-Typed 'Unregister-Event VgDemoWords' -As { Unregister-Event -SourceIdentifier VgDemoWords -ErrorAction SilentlyContinue; Get-Event -SourceIdentifier VgDemoWords -ErrorAction SilentlyContinue | Remove-Event -ErrorAction SilentlyContinue } @typing
}

if ($Scene -eq 'all') {
    Write-Section 'done'
    Write-Note 'works with every Windows SAPI app: Grid 3, Balabolka, Narrator, anything built on System.Speech' -Pause $Pause
}
Write-DemoEvent -Kind end -Text 'demo end'
