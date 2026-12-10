# lib/DemoTools.ps1 — shared helpers for the VoiceGarden demo scripts.
#
# Dot-source it from a script in scripts/demo:
#
#     . (Join-Path $PSScriptRoot 'lib/DemoTools.ps1')
#
# In order:
#   1. the demo clock and its event log   (what captions and transcripts are made from)
#   2. on-camera console output            (the paced typing of the CLI demo), then
#      the VoiceGarden CLI                 (finding it, running it, demo-made clones)
#   3. real mouse and keyboard input       (how the UI demo drives the app)
#   4. UI Automation look-ups              (finding a control by its screen-reader name)
#   5. files: mp4 facts, posters, captions, transcripts
#
# Nothing here talks to the network, and nothing is installed: the module uses
# APIs that ship with Windows and PowerShell 7 (or Windows PowerShell 5.1).

# =============================================================================
# 1. Demo clock and event log
# =============================================================================
#
# Every visible step is appended to an in-memory list and, when an event log
# path was given, to a JSON-lines file. Times are seconds on the demo clock:
# 0 is the moment the demo started (Start-DemoClock).
#
#   {"t":0,"kind":"start","wall":"2026-12-09T19:10:00.1234567Z"}   demo clock origin
#   {"t":1.2,"kind":"section","text":"2 - a local voice, offline"}
#   {"t":3.4,"kind":"command","text":"voicegarden status"}
#   {"t":4.0,"kind":"output","text":"64-bit adapter: Registered"}
#   {"t":5.0,"kind":"speech","start":5.0,"end":8.2,"text":"Hello from Voice Garden."}
#   {"t":9.0,"kind":"click","text":"Voices"}                       (UI demo)
#   {"t":30,"kind":"end"}

$script:DemoT0 = [DateTime]::UtcNow
$script:DemoEvents = [System.Collections.Generic.List[object]]::new()
$script:DemoEventLogPath = $null
$script:DemoLibDir = $PSScriptRoot   # this folder, for the functions below (their own $PSScriptRoot is the caller's)

function Start-DemoClock {
    param([string]$EventLog)
    $script:DemoT0 = [DateTime]::UtcNow
    $script:DemoEvents = [System.Collections.Generic.List[object]]::new()
    $script:DemoEventLogPath = $EventLog
    if ($EventLog) {
        $dir = Split-Path -Parent $EventLog
        if ($dir) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
        Set-Content -LiteralPath $EventLog -Value '' -Encoding utf8
    }
    Write-DemoEvent -Kind start -Text 'demo start' -Data @{ wall = $script:DemoT0.ToString('o') }
}

function Get-DemoTime { ([DateTime]::UtcNow - $script:DemoT0).TotalSeconds }

function Write-DemoEvent {
    param(
        [Parameter(Mandatory)][string]$Kind,
        [string]$Text = '',
        [double]$Start, [double]$End,
        [hashtable]$Data
    )
    $ev = [ordered]@{ t = [Math]::Round((Get-DemoTime), 3); kind = $Kind }
    if ($PSBoundParameters.ContainsKey('Text') -and $Text -ne '') { $ev.text = $Text }
    if ($PSBoundParameters.ContainsKey('Start')) { $ev.start = [Math]::Round($Start, 3); $ev.end = [Math]::Round($End, 3) }
    if ($Data) { foreach ($k in $Data.Keys) { $ev[$k] = $Data[$k] } }
    $script:DemoEvents.Add($ev)
    if ($script:DemoEventLogPath) {
        try { (ConvertTo-Json -InputObject $ev -Compress -Depth 4) | Add-Content -LiteralPath $script:DemoEventLogPath -Encoding utf8 } catch { }
    }
}

function Read-DemoEvents {
    # Reads an event log back (as record.ps1 does after the demo has run).
    param([Parameter(Mandatory)][string]$Path)
    foreach ($line in Get-Content -LiteralPath $Path -Encoding utf8) {
        $line = $line.Trim()
        if ($line.StartsWith('{')) { $line | ConvertFrom-Json }
    }
}

# =============================================================================
# 2. On-camera console output
# =============================================================================

# Colour only when the host renders it. A console window does; a redirected
# run does not need it. Set DEMO_NO_COLOUR=1 to force plain output.
$script:Colour = $true
try { $script:Colour = [bool]$Host.UI.SupportsVirtualTerminal } catch { }
if ($env:DEMO_NO_COLOUR) { $script:Colour = $false }
function Get-Ansi([string]$Code) { if ($script:Colour) { [string][char]27 + $Code } else { '' } }

# The prompt shown in the recording: 'PS <folder>> '. Only a folder's own name,
# never a full path - the website publishes these recordings (see
# public/demos/README.md). A script can set $script:DemoPromptLabel to fix it.
$script:DemoPromptLabel = $null
function Get-DemoPrompt {
    $leaf = if ($script:DemoPromptLabel) { $script:DemoPromptLabel } else { Split-Path -Leaf (Get-Location).Path }
    'PS ' + $leaf + '> '
}

function Write-Section {
    # The counterpart of demo.sh's hr: a rule with a title.
    param([Parameter(Mandatory)][string]$Title)
    $rule = [string]([char]0x2500) * [Math]::Max(3, 64 - $Title.Length)
    Write-Host ''
    Write-Host ((Get-Ansi '[1;36m') + [char]0x2500 + [char]0x2500 + ' ' + $Title + ' ' + $rule + (Get-Ansi '[0m'))
    Write-DemoEvent -Kind section -Text $Title
}

function Write-Note {
    # The counterpart of demo.sh's say: a comment line, then a pause.
    param([Parameter(Mandatory)][string]$Text, [double]$Pause = 0.6)
    Write-Host ''
    Write-Host ((Get-Ansi '[1;33m') + '# ' + $Text + (Get-Ansi '[0m'))
    Write-DemoEvent -Kind note -Text $Text
    Wait-Pace $Pause
}

function Wait-Pace { param([double]$Seconds = 0.6) if ($Seconds -gt 0) { Start-Sleep -Milliseconds ([int]($Seconds * 1000)) } }

function Write-Typed {
    # Prints a line one character at a time, as if typed.
    param([Parameter(Mandatory)][AllowEmptyString()][string]$Text, [double]$TypeDelay = 0.02)
    Write-Host ((Get-Ansi '[1;32m') + (Get-DemoPrompt) + (Get-Ansi '[0m')) -NoNewline
    $ms = [int]($TypeDelay * 1000)
    foreach ($ch in $Text.ToCharArray()) {
        Write-Host -NoNewline $ch
        if ($ms -gt 0) { Start-Sleep -Milliseconds $ms }
    }
    Write-Host ''
}

function Invoke-Typed {
    <#
    Types a command on camera, then runs it for real.

        $typing = @{ Delay = $TypeDelay; Hold = $Pause }
        . Invoke-Typed '$vg.Speak(''Hello.'')' @typing
        . Invoke-Typed '' -As { Speak-Logged $vg 'Hello.' } @typing

    DOT-SOURCE THE CALL. The dot makes the function run in the caller's scope,
    so a command such as `$vg = New-Object …` leaves `$vg` where the next line
    can see it, exactly as if the visible text had been typed. Without the dot
    the function refuses, rather than silently losing the variable.

    -Line is what the recording shows and, by default, what runs
    (Invoke-Expression). -As replaces the execution: it is dot-sourced, and is
    for steps that do a little more than their visible text, such as logging
    caption times around a Speak() call.

    The parameter names are deliberately unusual: a dot-sourced call binds its
    parameters in the caller's scope, so -Text or -Pause here would overwrite
    a demo script's own $Text or $Pause.
    #>
    param(
        [AllowEmptyString()][string]$Line = '',
        [scriptblock]$As,
        [double]$Delay = 0.02,
        [double]$Hold = 0.6
    )
    if ($MyInvocation.InvocationName -ne '.') { throw "Dot-source this call so it runs in the demo's scope: . Invoke-Typed ..." }
    if ($Line) { Write-Typed -Text $Line -TypeDelay $Delay }
    Wait-Pace $Hold
    if ($Line) { Write-DemoEvent -Kind command -Text $Line }
    if ($As) { . $As } elseif ($Line) { Invoke-Expression $Line }
    Wait-Pace $Hold
}

function Invoke-Vg {
    # Runs the command line the recording shows (`voicegarden ...`) through
    # VoiceGarden.UI.exe itself, showing its output live and recording it for
    # the transcript. The exit code is left in $script:LastVgExit (nothing is
    # returned, so nothing stray lands on camera).
    #
    #   Invoke-Vg status
    #   Invoke-Vg clones, create, Mum, kyutai-en-pocket-tts-int8, $recording
    #
    # (Position = 0 is needed alongside ValueFromRemainingArguments: without it
    # the first argument goes to the next positional parameter.)
    param(
        [Parameter(Position = 0, ValueFromRemainingArguments)][string[]]$VgArgs,
        [Parameter()][string]$VgExe = $script:VgExe
    )
    $out = [System.Collections.Generic.List[string]]::new()
    & $VgExe @VgArgs 2>&1 | ForEach-Object { $out.Add([string]$_); $_ }
    $script:LastVgExit = $LASTEXITCODE
    if ($out.Count) { Write-DemoEvent -Kind output -Text ($out -join "`n") -Data @{ exit = $script:LastVgExit } }
}

function Wait-GoFile {
    # Used by record.ps1: do nothing until the recorder has started and
    # created this file, so the first frame of the demo is on tape.
    param([string]$GoFile, [double]$TimeoutSeconds = 1800)
    if (-not $GoFile) { return $true }
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while (-not (Test-Path -LiteralPath $GoFile)) {
        if ((Get-Date) -gt $deadline) { return $false }
        Start-Sleep -Milliseconds 40
    }
    Remove-Item -LiteralPath $GoFile -Force -ErrorAction SilentlyContinue
    return $true
}

# ---- the VoiceGarden CLI -----------------------------------------------------
# The recording shows `voicegarden ...`: the command-line front door beside
# VoiceGarden.UI.exe, which waits for the program and passes its exit code
# back. Here the same command line is run through VoiceGarden.UI.exe itself,
# in a pipeline, so that its output can be captured: on its own the program
# prints nothing at a PowerShell prompt and PowerShell does not wait for it.

function Find-VgExe {
    # The installed app, else the repo's own build output. Whatever is found
    # must have the command-line front door (voicegarden.cmd) beside it: the
    # recording shows `voicegarden ...`, which needs it.
    param([string]$VgExe)
    if ($VgExe) {
        if (-not (Test-Path -LiteralPath $VgExe)) { throw "VoiceGarden.UI.exe not found at '$VgExe'." }
        $VgExe = (Resolve-Path -LiteralPath $VgExe).Path
    } else {
        # <repo>\payload\VoiceGarden.UI.exe, for a checkout that has been built: the
        # lib sits three folders down, in <repo>\scripts\demo\lib.
        $repo = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $script:DemoLibDir))
        $candidates = @(
            (Join-Path ${env:ProgramFiles(x86)} 'VoiceGardenSAPI\VoiceGarden.UI.exe')
            (Join-Path $env:ProgramFiles 'VoiceGardenSAPI\VoiceGarden.UI.exe')
            (Join-Path $repo 'payload\VoiceGarden.UI.exe')
        )
        $VgExe = $null
        foreach ($c in $candidates) {
            if (Test-Path -LiteralPath $c) { $VgExe = $c; break }
        }
        if (-not $VgExe) {
            throw "VoiceGarden.UI.exe not found (looked in Program Files and at $($candidates[2])). Install VoiceGarden or pass -VgExe."
        }
    }
    $frontDoor = Join-Path (Split-Path -Parent $VgExe) 'voicegarden.cmd'
    if (-not (Test-Path -LiteralPath $frontDoor)) {
        throw "No voicegarden.cmd beside '$VgExe', so this build predates the command line the demo shows. Install a current build, or pass -VgExe."
    }
    return $VgExe
}

function Get-VgOutput {
    # Runs the CLI and returns its lines (exit code in $script:LastVgExit).
    param([Parameter(Position = 0, ValueFromRemainingArguments)][string[]]$VgArgs, [string]$VgExe = $script:VgExe)
    $lines = @(& $VgExe @VgArgs 2>&1 | ForEach-Object { [string]$_ })
    $script:LastVgExit = $LASTEXITCODE
    $lines
}

function Get-VgCloneFolder {
    # Where the app keeps a clone's reference recording.
    param([Parameter(Mandatory)][string]$Name)
    $slug = (($Name.Trim().ToLowerInvariant() -replace '[ _]', '-') -replace '[^a-z0-9-]', '').Trim('-')
    Join-Path $env:LOCALAPPDATA ('VoiceGardenSAPIAdapter\clones\' + $slug)
}
function Test-VgCloneListed {
    # True when `clones list` shows a clone called -Name.
    param([Parameter(Mandatory)][string[]]$Lines, [Parameter(Mandatory)][string]$Name)
    @($Lines | Where-Object { $_ -match ('^\s{0,2}' + [regex]::Escape($Name) + '\s') }).Count -gt 0
}
function Clear-VgDemoClone {
    # Removes a clone the demo scripts made on an earlier run, so the scene that
    # creates it can be shown again. A clone of the same name that the demo did
    # not make is left alone, and the scene is skipped rather than overwriting
    # it. Returns $true when it is fine to go ahead.
    param([Parameter(Mandatory)][string]$Name, [string]$VgExe = $script:VgExe)
    if (-not (Test-VgCloneListed -Lines (Get-VgOutput clones, list -VgExe $VgExe) -Name $Name)) { return $true }
    if (Test-Path -LiteralPath (Join-Path (Get-VgCloneFolder $Name) '.voicegarden-demo')) {
        $null = Get-VgOutput clones, remove, $Name -VgExe $VgExe
        return $true
    }
    return $false
}
function Mark-VgDemoClone {
    param([Parameter(Mandatory)][string]$Name)
    $dir = Get-VgCloneFolder $Name
    if (Test-Path -LiteralPath $dir) { Set-Content -LiteralPath (Join-Path $dir '.voicegarden-demo') -Value 'made by scripts/demo (VoiceGarden-SAPI)' -Encoding utf8 }
}
function Get-InstalledVoiceNames {
    # Voice names as SAPI clients see them.
    try {
        Add-Type -AssemblyName System.Speech
        $s = New-Object System.Speech.Synthesis.SpeechSynthesizer
        try { @($s.GetInstalledVoices() | ForEach-Object { $_.VoiceInfo.Name }) } finally { $s.Dispose() }
    } catch { @() }
}
function Test-IsAdmin {
    $principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Wait-Unlock {
    # Input injection and screen capture both need the interactive desktop.
    # Returns $false (after -Message is printed) when the workstation is locked.
    param([string]$Message)
    $ok = $true
    try {
        Import-DemoNative
        $ok = [VoiceGarden.Demo.Native]::IsDesktopUnlocked()
    } catch { $ok = $true }   # cannot tell: do not block on a probe failing
    if (-not $ok -and $Message) { Write-Warning $Message }
    $ok
}

# =============================================================================
# 3. Real mouse and keyboard input
# =============================================================================
#
# The UI demo drives the app the way a person would: the pointer travels to a
# control, clicks it, and text is typed. Some of the app's controls do not
# expose an Invoke/Toggle pattern to UI Automation, so real input is the one
# method that works for all of them, and it is what a recording should show.

function Import-DemoNative {
    if ('VoiceGarden.Demo.Native' -as [type]) { return }
    try { Add-Type -Path (Join-Path $script:DemoLibDir 'Native.cs') -ErrorAction Stop }
    catch { throw "Could not compile $(Join-Path $script:DemoLibDir 'Native.cs'): $($_.Exception.Message)" }
    [VoiceGarden.Demo.Native]::UsePhysicalPixels()   # coordinates are physical pixels on every monitor
}

function Get-Pointer {
    Import-DemoNative
    $p = [VoiceGarden.Demo.Native]::Pointer()
    [pscustomobject]@{ X = $p.X; Y = $p.Y }
}

function Move-PointerTo {
    param([Parameter(Mandatory)][int]$X, [Parameter(Mandatory)][int]$Y, [int]$TravelMs = 350)
    Import-DemoNative
    [VoiceGarden.Demo.Native]::MovePointer($X, $Y, $TravelMs)
}

function Click-At {
    param([Parameter(Mandatory)][int]$X, [Parameter(Mandatory)][int]$Y, [int]$TravelMs = 350)
    Import-DemoNative
    [VoiceGarden.Demo.Native]::Click($X, $Y, $TravelMs)
}

function Type-Text {
    param([Parameter(Mandatory)][AllowEmptyString()][string]$Text, [int]$PerCharMs = 30)
    Import-DemoNative
    [VoiceGarden.Demo.Native]::TypeText($Text, $PerCharMs)
}

function Press-Keys {
    # Virtual-key codes: Ctrl 0x11, Shift 0x10, Enter 0x0D, Esc 0x1B, Tab 0x09, Down 0x28, Up 0x26.
    param([Parameter(Mandatory)][int[]]$VirtualKeys)
    Import-DemoNative
    [VoiceGarden.Demo.Native]::PressKeys([ushort[]]$VirtualKeys)
}

function Get-ProcessWindows {
    param([Parameter(Mandatory)][int]$ProcessId)
    Import-DemoNative
    [VoiceGarden.Demo.Native]::WindowsOfProcess([uint32]$ProcessId)
}

# =============================================================================
# 4. UI Automation look-ups
# =============================================================================

function Import-DemoAutomation {
    if (-not ('System.Windows.Automation.AutomationElement' -as [type])) {
        try { Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes -ErrorAction Stop }
        catch { throw "UI Automation is not available in this PowerShell: $($_.Exception.Message)" }
    }
}

function Wait-AppWindow {
    <#
    Waits for a top-level window of a process and returns it as an
    AutomationElement: the app's main window, or a dialog it has just opened.
    #>
    param(
        [Parameter(Mandatory)][int]$ProcessId,
        [string]$NameLike, [string]$ClassLike,
        [double]$TimeoutSeconds = 30
    )
    Import-DemoAutomation
    $A = [System.Windows.Automation.AutomationElement]
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    do {
        $cond = [System.Windows.Automation.PropertyCondition]::new($A::ProcessIdProperty, $ProcessId)
        $wins = $A::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
        foreach ($w in $wins) {
            if ($NameLike -and $w.Current.Name -notlike $NameLike) { continue }
            if ($ClassLike -and $w.Current.ClassName -notlike $ClassLike) { continue }
            return $w
        }
        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)
    $seen = (@($wins) | ForEach-Object { "'$($_.Current.Name)' [$($_.Current.ClassName)]" }) -join ', '
    throw "No window of process $ProcessId matching name '$NameLike' class '$ClassLike' appeared within $TimeoutSeconds s. Visible: $seen"
}

function Find-Control {
    <#
    Finds a control under -Root by its screen-reader name.

        $tab = Find-Control $win -Name 'Voices' -ControlType TabItem

    -NameLike matches part of the name (a voice row's Preview button is
    "Preview <voice>"). -Required makes a miss an error that lists what was
    visible, which is what you need when a label has changed.
    #>
    param(
        [Parameter(Mandatory)]$Root,
        [string]$Name, [string]$NameLike, [string]$ControlType, [string]$AutomationId,
        [double]$TimeoutSeconds = 10,
        [switch]$Required, [switch]$ListItem
    )
    Import-DemoAutomation
    $A = [System.Windows.Automation.AutomationElement]
    $wanted = if ($ControlType) { [System.Windows.Automation.ControlType]::$ControlType } else { $null }
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $found = $null
    do {
        $all = $Root.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
        foreach ($el in $all) {
            $c = $el.Current
            if ($Name -and $c.Name -ne $Name) { continue }
            if ($NameLike -and $c.Name -notlike $NameLike) { continue }
            if ($wanted -and $c.ControlType -ne $wanted) { continue }
            if ($AutomationId -and $c.AutomationId -ne $AutomationId) { continue }
            $found = $el; break
        }
        if (-not $found) { Start-Sleep -Milliseconds 200 }
    } while (-not $found -and (Get-Date) -lt $deadline)
    if (-not $found -and $Required) {
        $names = @($all) | Where-Object { $_.Current.Name } | ForEach-Object { $_.Current.Name } | Select-Object -Unique -First 40
        throw "No control named '$Name$NameLike' ($ControlType) under '$($Root.Current.Name)' within $TimeoutSeconds s. Visible names: $($names -join ' | ')"
    }
    $found
}

function Get-ControlCenter {
    # Centre of a control, in physical screen pixels.
    param([Parameter(Mandatory)]$Element)
    Import-DemoAutomation
    $r = $Element.Current.BoundingRectangle
    if ($r.IsEmpty) { throw "Control '$($Element.Current.Name)' has no on-screen position (scrolled out or collapsed)." }
    [pscustomobject]@{ X = [int]($r.X + $r.Width / 2); Y = [int]($r.Y + $r.Height / 2) }
}

function Click-Control {
    <#
    Finds a control under -Root (see Find-Control), moves the pointer to it,
    clicks, and pauses. -Label is what the transcript calls it.

        Click-Control $win -NameLike 'Voices tab*' -ControlType TabItem -Label 'Voices tab'
        Click-Control $win -NameLike 'Preview voice*' -ControlType Button
    #>
    param(
        [Parameter(Mandatory)]$Root,
        [string]$Name, [string]$NameLike, [string]$ControlType,
        [string]$Label, [int]$TravelMs = 400, [double]$Pause = 0.8, [double]$TimeoutSeconds = 10
    )
    $el = Find-Control -Root $Root -Name $Name -NameLike $NameLike -ControlType $ControlType -TimeoutSeconds $TimeoutSeconds -Required
    $p = Get-ControlCenter $el
    Click-At $p.X $p.Y -TravelMs $TravelMs
    if (-not $Label) { $Label = $el.Current.Name }
    Write-DemoEvent -Kind click -Text $Label
    Wait-Pace $Pause
}

function Type-IntoControl {
    <#
    Clicks a text box found under -Root and types into it, replacing what was
    there.

        Type-IntoControl $win -NameLike 'Search voices*' -ControlType Edit -Text 'amy' -PerCharMs 60
    #>
    param(
        [Parameter(Mandatory)]$Root,
        [string]$Name, [string]$NameLike, [string]$ControlType,
        [Parameter(Mandatory)][AllowEmptyString()][string]$Text,
        [int]$PerCharMs = 40, [switch]$Append, [double]$Pause = 0.6, [double]$TimeoutSeconds = 10
    )
    $el = Find-Control -Root $Root -Name $Name -NameLike $NameLike -ControlType $ControlType -TimeoutSeconds $TimeoutSeconds -Required
    $p = Get-ControlCenter $el
    Click-At $p.X $p.Y -TravelMs 350
    Wait-Pace 0.25
    if (-not $Append) { Press-Keys 0x11, 0x41; Press-Keys 0x08 }   # Ctrl+A, then Backspace: replace what was there
    Type-Text -Text $Text -PerCharMs $PerCharMs
    Write-DemoEvent -Kind type -Text $Text
    Wait-Pace $Pause
}

function Test-Control {
    # True when a control with that name is present right now (no waiting).
    param([Parameter(Mandatory)]$Root, [string]$Name, [string]$NameLike, [string]$ControlType)
    $el = Find-Control -Root $Root -Name $Name -NameLike $NameLike -ControlType $ControlType -TimeoutSeconds 0.2
    [bool]$el
}

function Get-ControlText {
    # The text a control shows or edits, for checking what the app did.
    param([Parameter(Mandatory)][object]$Element)
    $v = $null
    try { $v = $Element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } catch { }
    if ($null -eq $v) { $v = $Element.Current.Name }
    [string]$v
}

function Save-WindowCapture {
    <#
    Saves what a window is showing as a JPEG, for the clip's poster. -ClientArea
    crops to the content, which is what a recorder that captures the client
    area puts in the video.
    #>
    param(
        [Parameter(Mandatory)][IntPtr]$Handle,
        [Parameter(Mandatory)][string]$Path,
        [int]$Quality = 88,
        [switch]$ClientArea
    )
    Import-DemoNative
    Add-Type -AssemblyName System.Drawing -ErrorAction Stop
    $wr = [VoiceGarden.Demo.Native]::WindowRectangle($Handle)
    $w = $wr.Right - $wr.Left; $h = $wr.Bottom - $wr.Top
    if ($w -le 0 -or $h -le 0) { throw "Window $Handle has no size to capture." }
    $bmp = [System.Drawing.Bitmap]::new($w, $h)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $hdc = $g.GetHdc()
    try { $ok = [VoiceGarden.Demo.Native]::PrintWindow($Handle, $hdc) } finally { $g.ReleaseHdc($hdc) }
    $g.Dispose()
    if (-not $ok) { $bmp.Dispose(); throw "Windows would not capture window $Handle (PrintWindow failed)." }
    $target = $bmp
    if ($ClientArea) {
        $c = [VoiceGarden.Demo.Native]::ClientRectangle($Handle)
        $cx = $c.Left - $wr.Left; $cy = $c.Top - $wr.Top; $cw = $c.Right - $c.Left; $ch = $c.Bottom - $c.Top
        if ($cw -gt 0 -and $ch -gt 0 -and ($cx -ne 0 -or $cy -ne 0 -or $cw -ne $w -or $ch -ne $h)) {
            $target = $bmp.Clone([System.Drawing.Rectangle]::new($cx, $cy, $cw, $ch), $bmp.PixelFormat)
        }
    }
    $dir = Split-Path -Parent $Path
    if ($dir) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    $codec = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object MimeType -eq 'image/jpeg'
    $eps = [System.Drawing.Imaging.EncoderParameters]::new(1)
    $eps.Param[0] = [System.Drawing.Imaging.EncoderParameter]::new([System.Drawing.Imaging.Encoder]::Quality, [long]$Quality)
    try { $target.Save($Path, $codec, $eps) } finally { if ($target -ne $bmp) { $target.Dispose() }; $bmp.Dispose() }
    Get-Item -LiteralPath $Path
}

# =============================================================================
# 5. Files: mp4 facts, posters, captions, transcripts
# =============================================================================


function Read-Mp4Info {
    <#
    Reads what the website's demo list needs from an mp4, without ffprobe:
    picture size, duration, whether there is an audio track, and whether the
    index ('moov') is at the start (progressive download) or the end.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path)
    $full = (Resolve-Path -LiteralPath $Path).Path
    $fs = [System.IO.FileStream]::new($full, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
    $br = [System.IO.BinaryReader]::new($fs)
    try {
        function U32([byte[]]$b, [int]$o) { [BitConverter]::ToUInt32([byte[]]@($b[$o + 3], $b[$o + 2], $b[$o + 1], $b[$o]), 0) }
        function U64([byte[]]$b, [int]$o) {
            $r = [byte[]]::new(8); for ($i = 0; $i -lt 8; $i++) { $r[$i] = $b[$o + 7 - $i] }
            [BitConverter]::ToUInt64($r, 0)
        }
        function Ascii([byte[]]$b, [int]$o, [int]$n) { [System.Text.Encoding]::ASCII.GetString($b, $o, $n) }
        function Mp4Date([UInt64]$seconds) {
            if ($seconds -eq 0) { return $null }
            ([DateTimeOffset]::new(1904, 1, 1, 0, 0, 0, [TimeSpan]::Zero)).AddSeconds([double]$seconds).LocalDateTime
        }

        $state = @{ Traks = [System.Collections.Generic.List[object]]::new(); Created = $null; Modified = $null; Timescale = $null; DurationUnits = $null }

        function Parse-Boxes([byte[]]$b, [int]$s, [int]$e) {
            $p = $s
            while ($p + 8 -le $e) {
                $sz = U32 $b $p; $ty = Ascii $b ($p + 4) 4; $h = 8
                if ($sz -eq 1) { $sz = U64 $b ($p + 8); $h = 16 } elseif ($sz -eq 0) { $sz = $e - $p }
                if ($sz -lt $h -or ($p + $sz) -gt $e) { break }
                $b0 = $p + $h; $b1 = [int]($p + $sz)
                $ver = $b[$b0]
                switch ($ty) {
                    'mvhd' {
                        $o = $b0 + 4
                        if ($ver -eq 1) { $state.Created = Mp4Date (U64 $b $o); $state.Modified = Mp4Date (U64 $b ($o + 8)); $state.Timescale = U32 $b ($o + 16); $state.DurationUnits = U64 $b ($o + 20) }
                        else { $state.Created = Mp4Date (U32 $b $o); $state.Modified = Mp4Date (U32 $b ($o + 4)); $state.Timescale = U32 $b ($o + 8); $state.DurationUnits = U32 $b ($o + 12) }
                    }
                    'trak' {
                        $t = @{ Handler = ''; Codec = ''; Timescale = $null; DurationUnits = $null; Width = $null; Height = $null }
                        $state.Traks.Add($t)
                        $script:Mp4Track = $t
                        Parse-Boxes $b $b0 $b1
                    }
                    'mdhd' {
                        $o = $b0 + 4
                        if ($script:Mp4Track) {
                            if ($ver -eq 1) { $script:Mp4Track.Timescale = U32 $b ($o + 16); $script:Mp4Track.DurationUnits = U64 $b ($o + 20) }
                            else { $script:Mp4Track.Timescale = U32 $b ($o + 8); $script:Mp4Track.DurationUnits = U32 $b ($o + 12) }
                        }
                    }
                    'hdlr' { if ($script:Mp4Track) { $script:Mp4Track.Handler = Ascii $b ($b0 + 8) 4 } }
                    'stsd' { if ($script:Mp4Track -and (U32 $b ($b0 + 4)) -gt 0) { $script:Mp4Track.Codec = Ascii $b ($b0 + 12) 4 } }
                    'tkhd' { if ($script:Mp4Track) { $script:Mp4Track.Width = [Math]::Round((U32 $b ($b1 - 8)) / 65536, 3); $script:Mp4Track.Height = [Math]::Round((U32 $b ($b1 - 4)) / 65536, 3) } }
                    'mdia' { Parse-Boxes $b $b0 $b1 }
                    'minf' { Parse-Boxes $b $b0 $b1 }
                    'stbl' { Parse-Boxes $b $b0 $b1 }
                }
                $p += [int]$sz
            }
        }

        $len = [int64]$fs.Length
        $pos = [int64]0; $sawMdat = $false; $sawMoov = $false; $complete = $true
        while ($pos + 8 -le $len) {
            $fs.Position = $pos
            $hdr = $br.ReadBytes(16)
            if ($hdr.Length -lt 8) { break }
            $sz = U32 $hdr 0; $ty = Ascii $hdr 4 4; $h = 8
            if ($sz -eq 1) { $sz = U64 $hdr 8; $h = 16 } elseif ($sz -eq 0) { $sz = $len - $pos }
            if ($ty -eq 'moov' -and $sz -gt $h -and ($pos + $sz) -le $len) {
                $sawMoov = $true
                $fs.Position = $pos + $h
                $buf = $br.ReadBytes([int]($sz - $h))
                $script:Mp4Track = $null
                Parse-Boxes $buf 0 $buf.Length
            }
            if ($ty -eq 'mdat') { $sawMdat = $true }
            if ($sz -lt $h) { break }
            if ($pos + $sz -gt $len) { $complete = $false; break }   # a box still being written
            $pos += $sz
        }
        $video = $state.Traks | Where-Object Handler -eq 'vide' | Select-Object -First 1
        $audio = $state.Traks | Where-Object Handler -eq 'soun' | Select-Object -First 1
        [pscustomobject]@{
            Path = $full
            Bytes = $len
            Complete = ($sawMoov -and $complete)     # $false while a recorder is still writing
            FastStart = ($sawMoov -and -not $sawMdat)
            Width = $video.Width
            Height = $video.Height
            VideoCodec = $video.Codec
            HasAudio = [bool]$audio
            AudioCodec = $audio.Codec
            Duration = if ($state.Timescale) { [Math]::Round($state.DurationUnits / $state.Timescale, 3) } elseif ($video.Timescale) { [Math]::Round($video.DurationUnits / $video.Timescale, 3) } else { $null }
            Created = $state.Created
            Modified = $state.Modified
        }
    } finally { $br.Dispose(); $fs.Dispose() }
}

function Format-VttTime {
    param([double]$Seconds)
    if ($Seconds -lt 0) { $Seconds = 0 }
    $t = [TimeSpan]::FromMilliseconds([Math]::Round($Seconds * 1000))
    '{0:00}:{1:00}:{2:00}.{3:000}' -f [int]$t.TotalHours, $t.Minutes, $t.Seconds, $t.Milliseconds
}

function Split-CaptionLines {
    <#
    Splits one utterance into caption cues: a sentence at a time, each cue at
    most two lines of about 40 characters. Returns strings in which a newline
    marks the line break inside a cue.
    #>
    param([string]$Text, [int]$Width = 40)
    $flat = ($Text -replace '\s+', ' ').Trim()
    if (-not $flat) { return }
    foreach ($sentence in @($flat -split '(?<=[.!?])\s+')) {
        $words = $sentence.Split(' ')
        $lines = [System.Collections.Generic.List[string]]::new()
        if ($sentence.Length -le $Width) {
            $lines.Add($sentence)
        } elseif ($sentence.Length -le ($Width * 2)) {
            # two lines, split at the word nearest the middle
            $best = 0; $bestGap = [int]::MaxValue; $upTo = 0
            for ($i = 0; $i -lt ($words.Length - 1); $i++) {
                $upTo += $words[$i].Length + 1
                $gap = [Math]::Abs($upTo - ($sentence.Length / 2))
                if ($gap -lt $bestGap) { $bestGap = $gap; $best = $i + 1 }
            }
            $lines.Add((($words[0..($best - 1)]) -join ' ')); $lines.Add((($words[$best..($words.Length - 1)]) -join ' '))
        } else {
            $cur = ''
            foreach ($word in $words) {
                $try = if ($cur) { $cur + ' ' + $word } else { $word }
                if ($try.Length -le $Width) { $cur = $try } else { if ($cur) { $lines.Add($cur) }; $cur = $word }
            }
            if ($cur) { $lines.Add($cur) }
        }
        for ($i = 0; $i -lt $lines.Count; $i += 2) {
            if ($i + 1 -lt $lines.Count) { $lines[$i] + "`n" + $lines[$i + 1] } else { $lines[$i] }
        }
    }
}

function Export-DemoCaptions {
    <#
    WebVTT with what is said and when, from the demo's own speech events.
    -Offset is where the demo starts inside the recording, in seconds.
    #>
    param(
        [Parameter(Mandatory)][object[]]$Events,
        [Parameter(Mandatory)][string]$Path,
        [double]$Offset = 0
    )
    $sb = [System.Text.StringBuilder]::new()
    $null = $sb.AppendLine('WEBVTT')
    $n = 0
    foreach ($ev in $Events | Where-Object kind -eq 'speech') {
        $start = [double]$ev.start + $Offset; $end = [double]$ev.end + $Offset + 0.3
        $chunks = @(Split-CaptionLines -Text ([string]$ev.text))
        $total = ($chunks | ForEach-Object { ($_ -replace "`n", ' ').Length } | Measure-Object -Sum).Sum
        $cursor = $start
        foreach ($c in $chunks) {
            $len = ($c -replace "`n", ' ').Length
            $dur = ($end - $start) * ($len / [Math]::Max(1, $total))
            $n++
            $null = $sb.AppendLine()
            $null = $sb.AppendLine($n)
            $null = $sb.AppendLine((Format-VttTime $cursor) + ' --> ' + (Format-VttTime ($cursor + $dur)))
            $null = $sb.AppendLine($c)
            $cursor += $dur
        }
    }
    $dir = Split-Path -Parent $Path
    if ($dir) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    [System.IO.File]::WriteAllText($Path, $sb.ToString(), [System.Text.UTF8Encoding]::new($false))
    $n
}

function Export-DemoTranscript {
    <#
    The text alternative shown under the player: the commands typed and what
    they printed (CLI demo), or the steps taken (UI demo).
    #>
    param(
        [Parameter(Mandatory)][object[]]$Events,
        [Parameter(Mandatory)][string]$Path,
        [string]$Title = 'Transcript'
    )
    $sb = [System.Text.StringBuilder]::new()
    $null = $sb.AppendLine('# ' + $Title)
    $pendingOutput = $false
    foreach ($ev in $Events) {
        switch ($ev.kind) {
            'section' { if ($pendingOutput) { $null = $sb.AppendLine('```'); $pendingOutput = $false }; $null = $sb.AppendLine(); $null = $sb.AppendLine('## ' + $ev.text) }
            'note' { if ($pendingOutput) { $null = $sb.AppendLine('```'); $pendingOutput = $false }; $null = $sb.AppendLine(); $null = $sb.AppendLine('_' + $ev.text + '_') }
            'command' {
                if ($pendingOutput) { $null = $sb.AppendLine('```'); $pendingOutput = $false }
                $null = $sb.AppendLine(); $null = $sb.AppendLine('```powershell')
                $null = $sb.AppendLine($ev.text); $null = $sb.AppendLine('```')
            }
            'output' {
                $null = $sb.AppendLine('```text'); $pendingOutput = $true
                $null = $sb.Append([string]$ev.text + "`n")
            }
            'speech' { if ($pendingOutput) { $null = $sb.AppendLine('```'); $pendingOutput = $false }; $null = $sb.AppendLine(); $null = $sb.AppendLine('**Speaks:** ' + $ev.text) }
            'step' { if ($pendingOutput) { $null = $sb.AppendLine('```'); $pendingOutput = $false }; $null = $sb.AppendLine(); $null = $sb.AppendLine($ev.text) }
            'click' { if ($pendingOutput) { $null = $sb.AppendLine('```'); $pendingOutput = $false }; $null = $sb.AppendLine(); $null = $sb.AppendLine('- Click **' + $ev.text + '**') }
            'type' { $null = $sb.AppendLine('- Type `' + $ev.text + '`') }
        }
    }
    if ($pendingOutput) { $null = $sb.AppendLine('```') }
    $dir = Split-Path -Parent $Path
    if ($dir) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    [System.IO.File]::WriteAllText($Path, $sb.ToString(), [System.Text.UTF8Encoding]::new($false))
}

function Format-FileSize { param([double]$Bytes) '{0:N1} MB' -f ($Bytes / 1MB) }
