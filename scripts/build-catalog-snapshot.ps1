<#
.SYNOPSIS
Writes what the quick start takes from the TTS Voice Catalog dataset, as C#.

.DESCRIPTION
Reads a TTS-Dataset checkout (https://github.com/willwade/TTS-Dataset) and
writes two tables under VoiceGarden.UI/Services:

  KeyedLanguagesTable.g.cs   Which languages each cloud service that needs a
                             key lists voices in, from the dataset's raw
                             catalogs (data\raw), which were collected with
                             keys.
  PreviewClipsTable.g.cs     A short clip of each voice the dataset has one
                             for, from its published catalog
                             (data\static\voices-site.json): a WAV on the web.

The speech runtime lists a service's voices only with a key, all but six
services, so the quick start cannot say which languages Azure or ElevenLabs
cover. And an offline voice cannot be heard until its model is on the
computer, which for most voices means a download first; a clip of it lets it
be heard at once.

Both are snapshots: run this again when the dataset has been brought up to
date. The results are committed, so builds and CI do not need the dataset.

Which catalog or clip belongs to which service or model is decided here and
nowhere else in VoiceGarden: the app reads the tables by the speech runtime's
engine and model ids, and knows nothing of the dataset's names.

.PARAMETER DatasetRoot
  The checkout to read. Default: a TTS-Dataset folder beside this repository.
.PARAMETER LanguagesOutput
  Where to write the languages table.
.PARAMETER ClipsOutput
  Where to write the clips table.
#>
[CmdletBinding()]
param(
    [string]$DatasetRoot = (Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'TTS-Dataset'),
    [string]$LanguagesOutput = (Join-Path (Split-Path $PSScriptRoot -Parent) 'VoiceGarden.UI\Services\KeyedLanguagesTable.g.cs'),
    [string]$ClipsOutput = (Join-Path (Split-Path $PSScriptRoot -Parent) 'VoiceGarden.UI\Services\PreviewClipsTable.g.cs')
)

$ErrorActionPreference = 'Stop'

# The dataset names a catalog by the collector that gathered it; the speech
# runtime names the service by its engine id. A catalog not listed here is
# not read: the dataset also holds catalogs of services VoiceGarden does not
# have (eSpeak, the macOS and Windows voices, the legacy sets).
$catalogs = [ordered]@{
    'microsoft-azure' = 'azure'
    'elevenlabs'      = 'elevenlabs'
    'aws-polly'       = 'polly'
    'ibm-watson'      = 'watson'
    'murf'            = 'murf'
    'upliftai'        = 'upliftai'
    'mistral'         = 'mistral'
    'hume-ai'         = 'hume'
    'unreal-speech'   = 'unrealspeech'
    'modelslab'       = 'modelslab'
    'xai'             = 'xai'
}

# A language as a service writes it ("af-ZA", "en_US", "ur") gives its
# primary subtag. Anything else is no code this app can use.
function Get-LanguageKey([string]$code) {
    $primary = ($code -split '[-_]')[0].ToLowerInvariant()
    if ($primary -cmatch '^[a-z]{2,3}$') { return $primary }
    return $null
}

# The dataset's name for a voice of an engine whose voices the quick start
# offers offline, as the speech runtime names the model that makes it. Its
# other engines are not the quick start's (their voices come from the runtime,
# or are not VoiceGarden's at all).
function Get-ModelId([string]$engine, [string]$id) {
    if ($engine -eq 'Sherpa-ONNX') { return $id }
    if ($engine -eq 'PhonoTTS') {
        # A Phonon voice is named for its model and "default"; the one named
        # for neither is the English 31m model's.
        if ($id -eq 'default') { return 'phonon-31m-en' }
        return ($id -split '/')[0]
    }
    return $null
}

$raw = Join-Path $DatasetRoot 'data\raw'
$site = Join-Path $DatasetRoot 'data\static\voices-site.json'
if (-not (Test-Path $raw) -or -not (Test-Path $site)) {
    throw "No data\raw and data\static\voices-site.json under '$DatasetRoot': pass -DatasetRoot with a TTS-Dataset checkout."
}

$commit = (git -C $DatasetRoot rev-parse --short=12 HEAD 2>$null)
if (-not $commit) { throw "'$DatasetRoot' is not a git checkout: its commit cannot be recorded." }
$changed = @(git -C $DatasetRoot status --porcelain -- data/raw data/static)
if ($changed.Count -gt 0) {
    Write-Warning "data\raw or data\static has $($changed.Count) uncommitted change(s) in the dataset: the tables will say they came from $commit, which will not be all of the truth."
}

# ----- which languages the keyed services list -----

$rows = [ordered]@{}
$unread = @()
foreach ($file in Get-ChildItem $raw -Filter '*-voices.json' | Sort-Object Name) {
    $stem = $file.Name.Substring(0, $file.Name.Length - '-voices.json'.Length)
    if (-not $catalogs.Contains($stem)) { $unread += $stem; continue }

    $voices = Get-Content $file.FullName -Raw | ConvertFrom-Json
    if ($voices -isnot [array]) {
        if ($voices.voices) { $voices = @($voices.voices) }
        else { throw "$($file.Name) is not a list of voices." }
    }

    $keys = @($voices |
        ForEach-Object { $_.language_codes } |
        Where-Object { $_ } |
        ForEach-Object { Get-LanguageKey ([string]$_) } |
        Where-Object { $_ } |
        Sort-Object -Unique)
    $rows[$catalogs[$stem]] = [pscustomobject]@{ Voices = @($voices).Count; Keys = $keys }
}

# ----- a clip of each voice there is one for -----

$published = Get-Content $site -Raw | ConvertFrom-Json
if (-not $published.voices) { throw 'data\static\voices-site.json has no list of voices.' }
$clips = [ordered]@{}
$clipsNotRead = @{}
foreach ($voice in @($published.voices)) {
    if (-not $voice.preview_audio -or -not $voice.id) { continue }
    $modelId = Get-ModelId ([string]$voice.engine) ([string]$voice.id)
    if (-not $modelId) { $clipsNotRead[[string]$voice.engine] = 1 + [int]$clipsNotRead[[string]$voice.engine]; continue }
    if (-not $clips.Contains($modelId)) { $clips[$modelId] = [string]$voice.preview_audio }
}

# ----- the files -----

function Write-CSharp([string]$path, [string[]]$lines) {
    $full = [System.IO.Path]::GetFullPath($path)
    [System.IO.File]::WriteAllText($full, (($lines -join "`r`n") + "`r`n"), (New-Object System.Text.UTF8Encoding($false)))
    Write-Host "Wrote $full"
}

$head = @(
    '// <auto-generated>',
    '//   Written by scripts/build-catalog-snapshot.ps1',
    "//   from the TTS Voice Catalog dataset at $commit, on $(Get-Date -Format 'yyyy-MM-dd').",
    '//   Do not edit: run the script again.',
    '// </auto-generated>',
    'namespace VoiceGarden.UI.Services;',
    ''
)
$source = "TTS Voice Catalog dataset (willwade/TTS-Dataset@$commit)"

$languages = [System.Collections.Generic.List[string]]::new()
foreach ($line in $head) { $languages.Add($line) }
$languages.Add('/// <summary>')
$languages.Add('/// Which languages each cloud service that needs a key is known to list')
$languages.Add('/// voices in, as the TTS Voice Catalog dataset found when it collected the')
$languages.Add("/// service's catalog with one. The speech runtime lists these services'")
$languages.Add("/// voices only with a key, which the quick start does not have.")
$languages.Add('/// </summary>')
$languages.Add('public static class KeyedLanguagesTable')
$languages.Add('{')
$languages.Add('    /// <summary>Where this came from.</summary>')
$languages.Add('    public const string Source = "' + $source + ', data/raw";')
$languages.Add('')
$languages.Add('    /// <summary>The speech runtime''s engine id, and the languages its voices are listed in.</summary>')
$languages.Add('    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Languages =')
$languages.Add('        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)')
$languages.Add('    {')
foreach ($row in $rows.GetEnumerator()) {
    $keys = ($row.Value.Keys | ForEach-Object { '"' + $_ + '"' }) -join ', '
    $languages.Add(('        ["{0}"] = new[] {{ {1} }},' -f $row.Key, $keys))
}
$languages.Add('    };')
$languages.Add('}')

$clipLines = [System.Collections.Generic.List[string]]::new()
foreach ($line in $head) { $clipLines.Add($line) }
$clipLines.Add('/// <summary>')
$clipLines.Add('/// A short clip of each voice the TTS Voice Catalog dataset has one for:')
$clipLines.Add('/// a few seconds of speech, as a WAV on the web. An offline voice cannot be')
$clipLines.Add('/// heard until its model is on the computer, and for most voices that means a')
$clipLines.Add('/// download first; where there is a clip, it is played instead.')
$clipLines.Add('/// </summary>')
$clipLines.Add('public static class PreviewClipsTable')
$clipLines.Add('{')
$clipLines.Add('    /// <summary>Where this came from.</summary>')
$clipLines.Add('    public const string Source = "' + $source + ', data/static/voices-site.json";')
$clipLines.Add('')
$clipLines.Add('    /// <summary>The speech runtime''s model id, and the clip of a voice it makes.</summary>')
$clipLines.Add('    public static readonly IReadOnlyDictionary<string, string> Clips = new Dictionary<string, string>(StringComparer.Ordinal)')
$clipLines.Add('    {')
foreach ($entry in $clips.GetEnumerator()) {
    $clipLines.Add(('        ["{0}"] = "{1}",' -f $entry.Key, $entry.Value))
}
$clipLines.Add('    };')
$clipLines.Add('}')

Write-CSharp $LanguagesOutput $languages.ToArray()
Write-CSharp $ClipsOutput $clipLines.ToArray()

Write-Host "  from willwade/TTS-Dataset@$commit"
foreach ($row in $rows.GetEnumerator()) {
    Write-Host ("  {0,-12} {1,4} voices, {2,3} languages" -f $row.Key, $row.Value.Voices, $row.Value.Keys.Count)
}
if ($unread.Count -gt 0) {
    Write-Host "  catalogs not read (no service of ours): $($unread -join ', ')"
}
Write-Host ("  clips: {0} voices" -f $clips.Count)
foreach ($engine in $clipsNotRead.Keys) {
    Write-Host ("  clips not read: {0} ({1} voices are not the quick start's to offer)" -f $engine, $clipsNotRead[$engine])
}
