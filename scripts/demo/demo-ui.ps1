#Requires -Version 5.1
<#
.SYNOPSIS
    Self-running, paced walk-through of the VoiceGarden app for recording: the
    UI counterpart of demo.ps1 (and of VoiceGarden-SPD's demo.sh).

.DESCRIPTION
    Opens the app, then uses the real mouse and keyboard, with pauses, as a
    person would. Record the app's window while it runs: record.ps1 does that,
    or press Record in the Snipping Tool and then start this script.

    Do not touch the mouse or keyboard until it has finished. The clicks go to
    wherever the controls are on screen.

        ./scripts/demo/demo-ui.ps1 -Scene cloning
        ./scripts/demo/demo-ui.ps1 -Scene voices

    Scenes
      voices   the Voices tab: search for a voice, preview it
      cloning  "Clone a voice": name it, give the reference recording, save it,
               preview it

    Installing a voice into SAPI writes to HKLM. Run this from an administrator
    PowerShell (record.ps1 -Elevate opens one) and the cloning scene clicks
    "Save and install to SAPI". Otherwise it clicks "Save" and leaves the
    installed state alone, so no administrator prompt interrupts the take.

    The app shows no sign when a preview has finished playing, so the script
    waits -SpeechHold seconds after clicking Preview. Check that against the
    recording before publishing the captions.

    A clone made by the cloning scene is removed before the next run. Only a
    clone these demo scripts created is ever removed (they leave a marker file
    in the clone's folder).
#>
[CmdletBinding()]
param(
    [ValidateSet('voices', 'cloning')]
    [string]$Scene = 'cloning',
    [string]$VgExe,
    [string]$ReferenceWav = $env:DEMO_REFERENCE_WAV,
    [string]$CloneName = 'Mum',
    [string]$SearchText = 'glados',
    [switch]$Transcribe,
    [double]$Pause = 0.9,
    [int]$TypeDelayMs = 45,
    [double]$SpeechHold = 5,
    [switch]$Attach,
    [switch]$KeepOpen,
    [string]$GoFile,
    [string]$EventLog
)

. (Join-Path $PSScriptRoot 'lib/DemoTools.ps1')

if (-not (Wait-Unlock)) {
    throw 'The workstation is locked. This demo drives the app with real mouse and keyboard input, and a recording needs the desktop. Unlock it and run again.'
}
Import-DemoNative
Import-DemoAutomation

$script:VgExe = Find-VgExe -VgExe $VgExe
$isAdmin = Test-IsAdmin
$cloneVoiceSpoken = 'Hello. This is my cloned voice.'

function Step([string]$Text) { Write-DemoEvent -Kind step -Text $Text }
function Hold-Speech([string]$Text) {
    # A preview gives no signal when it ends, so hold for a measured moment.
    $t = Get-DemoTime
    Write-DemoEvent -Kind speech -Text $Text -Start $t -End ($t + $SpeechHold)
    Wait-Pace $SpeechHold
}

# --------------------------------------------------------------------- the app window (off camera)
$launched = $false
if ($Attach) {
    $app = Get-Process -Name 'VoiceGarden.UI' -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $app) { throw 'No running VoiceGarden window to attach to.' }
} else {
    # --no-elevate unless this PowerShell is already elevated: the app would
    # otherwise ask for administrator permission and the prompt would be on tape.
    $appArgs = if ($isAdmin) { @() } else { @('--no-elevate') }
    $app = Start-Process -FilePath $script:VgExe -ArgumentList $appArgs -PassThru
    $launched = $true
}
$script:win = Wait-AppWindow -ProcessId $app.Id -NameLike 'VoiceGarden*' -ClassLike 'MainWindow' -TimeoutSeconds 60

if ($Scene -eq 'cloning' -and -not $ReferenceWav) {
    throw 'The cloning scene needs a reference recording: pass -ReferenceWav or set DEMO_REFERENCE_WAV (5-20 seconds of clear speech).'
}
if ($Scene -eq 'cloning' -and -not (Clear-VgDemoClone -Name $CloneName)) {
    throw "A voice called '$CloneName' already exists and was not made by this demo. Pass -CloneName to use another name."
}

if (-not (Wait-GoFile -GoFile $GoFile)) { throw "Timed out waiting for $GoFile." }
Start-DemoClock -EventLog $EventLog
[VoiceGarden.Demo.Native]::SetForeground([IntPtr]$script:win.Current.NativeWindowHandle)
Wait-Pace 1.2

function Open-VoicesTab {
    Step 'Open the Voices tab'
    Click-Control $script:win -NameLike 'Voices tab*' -ControlType TabItem -Label 'Voices tab' -Pause $Pause
}

$dialog = $null
try {
    if ($Scene -eq 'voices') {
        # ------------------------------------------------------------- voices
        Open-VoicesTab
        if (-not (Test-Control $script:win -NameLike 'Preview voice*' -ControlType Button)) {
            Click-Control $script:win -Name 'Load voices' -ControlType Button -Label 'Load voices' -Pause 2
            $null = Find-Control $script:win -NameLike 'Preview voice*' -ControlType Button -TimeoutSeconds 60 -Required
        }
        Step "Search for '$SearchText'"
        Type-IntoControl $script:win -NameLike 'Search voices*' -ControlType Edit -Text $SearchText -PerCharMs $TypeDelayMs -Pause ($Pause * 1.5)

        Step 'Preview the voice'
        # The app speaks "Hello, this is a <model name> voice." The name is the
        # row's label without any trailing "(id)".
        $row = Find-Control $script:win -NameLike 'Select *' -ControlType CheckBox -TimeoutSeconds 5
        $spoken = 'Hello, this is a voice preview.'
        if ($row) { $spoken = 'Hello, this is a {0} voice.' -f ($row.Current.Name -replace '^Select\s+', '' -replace '\s\([^)]*\)$', '') }
        Click-Control $script:win -NameLike 'Preview voice*' -ControlType Button -Label 'Preview voice' -Pause 0.2
        Hold-Speech $spoken

        Step 'Clear the search'
        Click-Control $script:win -NameLike 'Search voices*' -ControlType Edit -Pause 0.2
        Press-Keys 0x11, 0x41
        Press-Keys 0x08
    } else {
        # ------------------------------------------------------------- cloning
        Open-VoicesTab
        Step 'Open "Clone a voice"'
        Click-Control $script:win -NameLike 'Clone a voice*' -ControlType Button -Label 'Clone a voice' -Pause ($Pause * 2)
        $dialog = Wait-AppWindow -ProcessId $app.Id -NameLike 'Clone a voice' -ClassLike 'Window' -TimeoutSeconds 20
        [VoiceGarden.Demo.Native]::SetForeground([IntPtr]$dialog.Current.NativeWindowHandle)
        Wait-Pace $Pause

        Step "Name the voice '$CloneName'"
        Type-IntoControl $dialog -Name 'Voice name' -ControlType Edit -Text $CloneName -PerCharMs $TypeDelayMs -Pause $Pause
        Step 'Give the reference recording'
        Type-IntoControl $dialog -Name 'Reference recording' -ControlType Edit -Text $ReferenceWav -PerCharMs ([int]($TypeDelayMs / 2)) -Pause $Pause
        if ($Transcribe) {
            Step 'Fill the transcript in automatically'
            Click-Control $dialog -Name 'Transcribe automatically' -ControlType Button -Pause 1
            $null = Find-Control $dialog -NameLike 'Transcribed*' -TimeoutSeconds 40
            Wait-Pace $Pause
        }
        $saveButton = if ($isAdmin) { 'Save and install to SAPI' } else { 'Save' }
        Step $(if ($isAdmin) { 'Save it, and install it into SAPI' } else { 'Save the voice' })
        Click-Control $dialog -Name $saveButton -ControlType Button -Pause ($Pause * 2)
        Mark-VgDemoClone -Name $CloneName

        Step 'Preview the cloned voice'
        Click-Control $dialog -NameLike 'Preview voice*' -ControlType Button -Label 'Preview voice' -TimeoutSeconds 15 -Pause 0.2
        Hold-Speech $cloneVoiceSpoken
    }
    Write-DemoEvent -Kind end -Text 'demo end'
} catch {
    Write-DemoEvent -Kind error -Text $_.Exception.Message
    Write-Warning "The demo stopped: $($_.Exception.Message). The app has been left open so you can see where it got to."
    throw
}

if (-not $KeepOpen) {
    if ($dialog) { Press-Keys 0x12, 0x73; Wait-Pace 0.8 }   # Alt+F4 closes the Clone a voice window
    if ($launched) { $null = $app.CloseMainWindow() }
}
