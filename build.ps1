param(
    [string]$Output = "",
    [switch]$Debug
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $root "src"
$assets = Join-Path $root "assets"
if ([string]::IsNullOrWhiteSpace($Output)) {
    $dist = Join-Path $root "dist"
} else {
    $dist = $Output
}
$outputExe = Join-Path $dist "CopilotRadial.exe"

$csc = Join-Path $env:windir "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    $csc = Join-Path $env:windir "Microsoft.NET\Framework\v4.0.30319\csc.exe"
}
if (-not (Test-Path $csc)) {
    throw "Cannot find .NET Framework 4.x csc.exe"
}

function Get-AssemblyPath([string]$name) {
    $a = [System.Reflection.Assembly]::LoadWithPartialName($name)
    if ($null -eq $a) { throw "Cannot locate assembly: $name" }
    return $a.Location
}

$references = @(
    (Get-AssemblyPath "PresentationFramework"),
    (Get-AssemblyPath "PresentationCore"),
    (Get-AssemblyPath "WindowsBase"),
    (Get-AssemblyPath "System.Xaml")
)

$sources = @(Get-ChildItem (Join-Path $src "*.cs") | ForEach-Object { $_.FullName })
if ($sources.Count -eq 0) { throw "No C# sources found in src" }

if (-not (Test-Path (Join-Path $assets "app.ico"))) {
    Write-Host "Generating application icon..."
    & (Join-Path $root "tools\make-icon.ps1")
}

New-Item -ItemType Directory -Force -Path $dist | Out-Null

$arguments = New-Object System.Collections.Generic.List[string]
$arguments.Add("/nologo")
$arguments.Add("/target:winexe")
$arguments.Add("/platform:anycpu")
$arguments.Add("/optimize+")
if ($Debug) {
    $arguments.Add("/debug+")
    $arguments.Add("/define:DEBUG")
} else {
    $arguments.Add("/debug-")
}
$arguments.Add("/warn:4")
$arguments.Add("/langversion:5")
$arguments.Add("/codepage:65001")
$arguments.Add("/win32icon:" + (Join-Path $assets "app.ico"))
$arguments.Add("/win32manifest:" + (Join-Path $src "app.manifest"))
$arguments.Add("/resource:" + (Join-Path $assets "app.ico") + ",app.ico")
$arguments.Add("/resource:" + (Join-Path $assets "app.png") + ",app.png")
$arguments.Add("/resource:" + (Join-Path $assets "claude-sessions.ps1") + ",claude-sessions.ps1")
$arguments.Add("/resource:" + (Join-Path $assets "cli-claude.png") + ",cli-claude.png")
$arguments.Add("/resource:" + (Join-Path $assets "cli-codex.png") + ",cli-codex.png")
$arguments.Add("/resource:" + (Join-Path $assets "cli-pi.png") + ",cli-pi.png")
$arguments.Add("/resource:" + (Join-Path $assets "discovery.json") + ",discovery.json")
foreach ($r in $references) {
    $arguments.Add("/reference:" + $r)
}
$arguments.Add("/out:" + $outputExe)
foreach ($s in $sources) {
    $arguments.Add($s)
}

Write-Host "Building Cuewheel..." -ForegroundColor Cyan
Write-Host ("Sources: {0}" -f $sources.Count)
$output = & $csc $arguments.ToArray() 2>&1
$exitCode = $LASTEXITCODE
if ($output) { $output | ForEach-Object { Write-Host $_ } }
if ($exitCode -ne 0) {
    throw "Build failed (exit $exitCode)"
}
if (-not (Test-Path $outputExe)) { throw "Build produced no exe" }

$info = Get-Item $outputExe
Write-Host ""
Write-Host ("Output: {0}" -f $info.FullName) -ForegroundColor Green
Write-Host ("Size: {0:N1} KB" -f ($info.Length / 1KB))
Write-Host ""
