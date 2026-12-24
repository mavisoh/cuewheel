# Fills the "stars in the last N days" field in assets/discovery.json.
#
# GitHub's privacy-safe star-history endpoint returns weekly buckets with
# per-day counts. We use the two newest buckets, so one request per repo is
# enough for a 7-day window. The endpoint is part of the normal REST rate
# limit; without a token only a fraction of the catalog can be refreshed in
# one hour. Set GITHUB_TOKEN (or -Token) to refresh every repository.
param(
    [string]$Path = (Join-Path (Split-Path -Parent $PSScriptRoot) "assets\discovery.json"),
    [string]$Token = $env:GITHUB_TOKEN,
    [int]$Days = 7,
    [int]$MaxRequests = 0,
    [switch]$ResetAll
)

$ErrorActionPreference = "Stop"
if ([string]::IsNullOrWhiteSpace($Token)) { $Token = $env:GH_TOKEN }
if ($Days -lt 1) { $Days = 7 }

$Path = [System.IO.Path]::GetFullPath($Path)
if (-not (Test-Path $Path)) { throw "Discovery data not found: $Path" }

$data = Get-Content $Path -Raw -Encoding UTF8 | ConvertFrom-Json
$items = @($data.items)
if ($items.Count -eq 0) { throw "Discovery data contains no items" }

function Ensure-IntProp($Object, [string]$Name, [int]$Default) {
    $prop = $Object.PSObject.Properties[$Name]
    if ($null -eq $prop) {
        $Object | Add-Member -NotePropertyName $Name -NotePropertyValue $Default -Force
    }
}

foreach ($item in $items) {
    Ensure-IntProp $item "stars7d" -1
    if ($ResetAll) {
        $item.stars7d = -1
    }
}

$headers = @{
    "Accept" = "application/vnd.github+json"
    "X-GitHub-Api-Version" = "2026-03-10"
}
if (-not [string]::IsNullOrWhiteSpace($Token)) {
    $headers["Authorization"] = "Bearer " + $Token
}

$cacheDir = Join-Path $env:TEMP "cuewheel-star-growth-cache"
if (-not (Test-Path $cacheDir)) { New-Item -ItemType Directory -Force $cacheDir | Out-Null }

function Get-CachePath([string]$FullName) {
    $key = ($FullName -replace "[^A-Za-z0-9._-]", "_")
    return (Join-Path $cacheDir ($key + ".json"))
}

function Read-CachedWeeks([string]$FullName) {
    $cachePath = Get-CachePath $FullName
    if (-not (Test-Path $cachePath)) { return $null }
    try {
        $cached = Get-Content $cachePath -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($null -eq $cached.weeks) { return $null }
        $age = [DateTime]::UtcNow - [DateTimeOffset]::Parse([string]$cached.cachedAt).UtcDateTime
        if ($age.TotalHours -gt 12) { return $null }
        return @($cached.weeks)
    }
    catch {
        return $null
    }
}

function Write-CachedWeeks([string]$FullName, $Weeks) {
    try {
        $wrap = [pscustomobject]@{
            cachedAt = [DateTime]::UtcNow.ToString("o")
            weeks = @($Weeks)
        }
        [System.IO.File]::WriteAllText((Get-CachePath $FullName),
            ($wrap | ConvertTo-Json -Depth 6), (New-Object System.Text.UTF8Encoding($false)))
    }
    catch { }
}

function Get-RecentGrowth($Weeks, [int]$WindowDays) {
    $today = [DateTime]::UtcNow.Date
    $start = $today.AddDays(-($WindowDays - 1))
    $sum = 0
    foreach ($week in @($Weeks)) {
        if ($null -eq $week -or $null -eq $week.week) { continue }
        try {
            $weekStart = [DateTimeOffset]::FromUnixTimeSeconds([long]$week.week).UtcDateTime.Date
        }
        catch { continue }
        $days = @($week.days)
        for ($i = 0; $i -lt 7; $i++) {
            $date = $weekStart.AddDays($i)
            if ($date -lt $start -or $date -gt $today) { continue }
            if ($i -lt $days.Count) { $sum += [int]$days[$i] }
        }
    }
    return [int]$sum
}

function Save-Data {
    [System.IO.File]::WriteAllText($Path,
        ($data | ConvertTo-Json -Depth 8), (New-Object System.Text.UTF8Encoding($false)))
}

# First pass: reuse recent cache entries without spending API quota.
$cacheHits = 0
foreach ($item in $items) {
    if ([int]$item.stars7d -ge 0) { continue }
    $weeks = Read-CachedWeeks ([string]$item.fullName)
    if ($null -ne $weeks) {
        $item.stars7d = Get-RecentGrowth $weeks $Days
        $cacheHits++
    }
}

# Curated entries are what the "精选推荐" view shows; fill them before the
# long tail when running without a token.
$queue = @($items | Where-Object { [int]$_.stars7d -lt 0 } |
    Sort-Object @{ Expression = { if ($_.curated) { 0 } else { 1 } } },
                @{ Expression = { [int]$_.stars }; Descending = $true })

$remaining = 0
try {
    $rate = Invoke-RestMethod -Headers $headers -UserAgent "CuewheelStarGrowth" -Uri "https://api.github.com/rate_limit" -TimeoutSec 20
    $remaining = [int]$rate.resources.core.remaining
}
catch {
    Write-Warning ("Could not read GitHub rate limit: " + $_.Exception.Message)
}
if ($MaxRequests -gt 0 -and $remaining -gt $MaxRequests) { $remaining = $MaxRequests }

Write-Host ("Growth refresh: {0} missing, {1} cache hits, {2} API requests available" -f $queue.Count, $cacheHits, $remaining)
if ($cacheHits -gt 0) { Save-Data }

$fetched = 0
$failed = 0
$stop = $false
foreach ($item in $queue) {
    if ($stop -or $remaining -le 0) { break }
    $fullName = [string]$item.fullName
    if ([string]::IsNullOrWhiteSpace($fullName)) { continue }
    try {
        $uri = "https://api.github.com/repos/" + $fullName + "/stargazers/history?per_page=2"
        $result = Invoke-RestMethod -Headers $headers -UserAgent "CuewheelStarGrowth" -Uri $uri -TimeoutSec 30
        $weeks = @($result)
        $item.stars7d = Get-RecentGrowth $weeks $Days
        Write-CachedWeeks $fullName $weeks
        $fetched++
        $remaining--
        if (($fetched % 10) -eq 0) { Save-Data; Write-Host ("  ... {0} repositories updated" -f $fetched) }
        Start-Sleep -Milliseconds 250
    }
    catch {
        $failed++
        $message = $_.Exception.Message
        if ($message -match "403|rate limit|Forbidden") {
            Write-Warning ("Rate limit reached: " + $message)
            $stop = $true
        }
        else {
            Write-Warning ("Growth failed: " + $fullName + " - " + $message)
        }
    }
}

$data.generatedAt = [DateTime]::UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
Save-Data

$known = @($items | Where-Object { [int]$_.stars7d -ge 0 }).Count
Write-Host ("Wrote {0}: growth known for {1}/{2} items ({3} fetched, {4} cache hits, {5} failed)" -f
    $Path, $known, $items.Count, $fetched, $cacheHits, $failed)
