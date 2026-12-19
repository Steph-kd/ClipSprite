param(
    [Parameter(Mandatory = $true)]
    [string]$InputPath,

    [Parameter(Mandatory = $true)]
    [string]$OutputDir,

    [string]$Name,

    [string]$Preset = "sticker",

    [switch]$Overwrite,

    [switch]$CheckerPreview,

    [switch]$AllowExternalInput
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root ".work"
New-Item -ItemType Directory -Force -Path $work | Out-Null

$env:PYTHONUTF8 = "1"
$env:PYTHONIOENCODING = "utf-8"
$env:PYTHONDONTWRITEBYTECODE = "1"
$env:TMP = $work
$env:TEMP = $work
$env:TMPDIR = $work
$env:QT_QPA_PLATFORM = "offscreen"

$pythonCommand = Get-Command python.exe -ErrorAction SilentlyContinue
if ($null -eq $pythonCommand) {
    throw "Python was not found. Please ensure python.exe is available on PATH."
}
$python = $pythonCommand.Source

$arguments = @(
    "-B",
    (Join-Path $PSScriptRoot "vectorize.py"),
    "--input", $InputPath,
    "--output-dir", $OutputDir,
    "--preset", $Preset
)

if (-not [string]::IsNullOrWhiteSpace($Name)) {
    $arguments += @("--name", $Name)
}
if ($Overwrite) {
    $arguments += "--overwrite"
}
if ($CheckerPreview) {
    $arguments += "--checker-preview"
}
if ($AllowExternalInput) {
    $arguments += "--allow-external-input"
}

& $python @arguments
exit $LASTEXITCODE
