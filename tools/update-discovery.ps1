param(
    [string]$Output = "",
    [string]$Token = $env:GITHUB_TOKEN,
    [int]$PerKind = 60
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($Output)) {
    $Output = Join-Path $root "assets\discovery.json"
}

$headers = @{
    "User-Agent" = "Cuewheel-Discovery"
    "Accept"     = "application/vnd.github+json"
}
if (-not [string]::IsNullOrWhiteSpace($Token)) {
    $headers["Authorization"] = "Bearer " + $Token
}

$cacheDir = Join-Path $env:TEMP "cuewheel-discovery-cache"
if (-not (Test-Path $cacheDir)) { New-Item -ItemType Directory -Force $cacheDir | Out-Null }

function Invoke-GitHub([string]$Uri, [int]$CacheHours = 12) {
    $key = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($Uri)) -replace "[^A-Za-z0-9]", ""
    $cache = Join-Path $cacheDir ($key + ".json")
    if ($CacheHours -gt 0 -and (Test-Path $cache)) {
        if (((Get-Date) - (Get-Item $cache).LastWriteTime).TotalHours -lt $CacheHours) {
            return (Get-Content $cache -Raw -Encoding UTF8 | ConvertFrom-Json)
        }
    }
    for ($attempt = 0; $attempt -lt 4; $attempt++) {
        try {
            $result = Invoke-RestMethod -Headers $headers -Uri $Uri -TimeoutSec 40
            if ($CacheHours -gt 0) {
                try { $result | ConvertTo-Json -Depth 8 | Set-Content $cache -Encoding UTF8 } catch { }
            }
            return $result
        }
        catch {
            $code = 0
            try { $code = [int]$_.Exception.Response.StatusCode } catch { }
            if ($code -eq 403 -or $code -eq 429) {
                Start-Sleep -Seconds (8 * ($attempt + 1))
                continue
            }
            throw
        }
    }
    throw "GitHub request failed: $Uri"
}

function Get-Categories([string]$Name, [string]$Summary, $Topics) {
    $text = ($Name + " " + $Summary + " " + (@($Topics) -join " ")).ToLowerInvariant()
    $cats = New-Object System.Collections.Generic.List[string]
    if ($text -match "arxiv|paper|scholar|zotero|academic|scientific|literature|latex|bibtex|bibliography|thesis|dissertation|scholarly|preprint|论文|科研|学术|文献|实验室") { $cats.Add("科研") }
    if ($text -match "code|coding|developer|programming|\bide\b|\bgit\b|debug|\btest\b|开发|编程|代码") { $cats.Add("编程") }
    if ($text -match "browser|chrome|playwright|crawl|scrap|web automation|浏览器|爬虫") { $cats.Add("浏览器") }
    if ($text -match "database|sql|postgres|mongo|redis|data |analytics|excel|spreadsheet|数据|数据库|表格") { $cats.Add("数据") }
    if ($text -match "office|email|gmail|calendar|notion|obsidian|slack|document|productivity|办公|文档|笔记") { $cats.Add("办公") }
    if ($text -match "design|figma|image|video|audio|chart|diagram|设计|图像|视频|图表") { $cats.Add("设计") }
    if ($text -match "marketing|\bseo\b|social media|growth|advertis|营销|广告|增长") { $cats.Add("营销") }
    return @($cats)
}

function Clean-Text([string]$Text, [int]$Max) {
    if ([string]::IsNullOrWhiteSpace($Text)) { return "" }
    $s = [System.Net.WebUtility]::HtmlDecode($Text)
    $s = [regex]::Replace($s, "<[^>]+>", " ")
    $s = [regex]::Replace($s, "!\[[^\]]*\]\([^)]*\)", " ")
    $s = [regex]::Replace($s, "\[([^\]]+)\]\([^)]*\)", '$1')
    $s = [regex]::Replace($s, "\s+", " ").Trim()
    if ($Max -gt 0 -and $s.Length -gt $Max) {
        $s = $s.Substring(0, $Max - 1).TrimEnd() + "…"
    }
    return $s
}

function Test-Noise($Repo) {
    $name = [string]$Repo.full_name
    $desc = [string]$Repo.description
    $topics = @($Repo.topics)
    if ($Repo.archived -or $Repo.fork) { return $true }
    if ($Repo.stargazers_count -lt 200) { return $true }
    if ($name -match "(?i)/awesome-|awesome[-_]mcp|awesome[-_]claude") { return $true }
    if ($desc -match "(?i)curated list|awesome list|learning|course|curriculum|tutorial|getting started|roadmap|interview") { return $true }
    if ($desc -match "(?i)\b(framework|sdk|library|module|adapter|proxy|gateway)\b") { return $true }
    if ($name -match "(?i)mcp-for-beginners|MCP-Chinese-Getting-Started|Awesome-MCP|mcp-agent|mcp-nest|arcade-mcp|mcp-hub|mcp-use|mcp-adapter") { return $true }
    return $false
}

function Add-Repo($Repo, [string]$Kind, [string[]]$ExtraTags, [bool]$Curated, [bool]$Official) {
    if ($null -eq $Repo -or [string]::IsNullOrWhiteSpace($Repo.full_name)) { return }
    if ($script:items.ContainsKey([string]$Repo.full_name)) {
        $existing = $script:items[[string]$Repo.full_name]
        if ($Curated) { $existing.curated = $true }
        if ($Official) { $existing.official = $true }
        foreach ($tag in $ExtraTags) {
            if (-not $existing.topics.Contains($tag)) {
                $existing.topics = @(@($existing.topics) + $tag)
            }
        }
        return
    }
    if (-not $Curated -and (Test-Noise $Repo)) { return }

    $topics = New-Object System.Collections.Generic.List[string]
    foreach ($tag in @($ExtraTags)) {
        if (-not [string]::IsNullOrWhiteSpace($tag) -and -not $topics.Contains($tag)) { $topics.Add($tag) }
    }
    foreach ($topic in @($Repo.topics)) {
        if ([string]::IsNullOrWhiteSpace($topic)) { continue }
        if ($topic -match "^(mcp|mcp-server|model-context-protocol|ai|llm|agent|agents|skills?|claude|claude-code|ai-cli|tool|tools)$") { continue }
        if (-not $topics.Contains([string]$topic) -and $topics.Count -lt 8) { $topics.Add([string]$topic) }
    }

    $license = "未标注"
    if ($Repo.license -and -not [string]::IsNullOrWhiteSpace([string]$Repo.license.spdx_id) -and $Repo.license.spdx_id -ne "NOASSERTION") {
        $license = [string]$Repo.license.spdx_id
    }
    $updated = ""
    if ($Repo.pushed_at) {
        try { $updated = ([datetime]$Repo.pushed_at).ToUniversalTime().ToString("yyyy-MM-dd") } catch { }
    }

    $summary = Clean-Text ([string]$Repo.description) 260
    $script:items[[string]$Repo.full_name] = [ordered]@{
        kind        = $Kind
        name        = [string]$Repo.name
        fullName    = [string]$Repo.full_name
        summary     = $summary
        categories  = @(Get-Categories ([string]$Repo.name) $summary $topics)
        repoUrl     = [string]$Repo.html_url
        homepage    = [string]$Repo.homepage
        stars       = [int]$Repo.stargazers_count
        stars7d     = -1
        language    = [string]$Repo.language
        license     = $license
        updatedAt   = $updated
        topics      = @($topics)
        curated     = [bool]$Curated
        official    = [bool]$Official
    }
}

$searchQueries = @(
    @{ kind = "mcp"; q = "topic:mcp-server mcp in:name archived:false" }
    @{ kind = "mcp"; q = "topic:model-context-protocol mcp in:name archived:false" }
    @{ kind = "skill"; q = "topic:claude-skills skill in:name archived:false" }
    @{ kind = "skill"; q = "topic:agent-skills skill in:name archived:false" }
    @{ kind = "skill"; q = "topic:claude-skills skills in:name archived:false" }
    @{ kind = "tool"; q = "topic:ai-cli archived:false" }
)

$searchDelay = if ([string]::IsNullOrWhiteSpace($Token)) { 7 } else { 1 }
$script:items = @{}

foreach ($query in $searchQueries) {
    $uri = "https://api.github.com/search/repositories?q=" + [uri]::EscapeDataString($query.q) +
        "&sort=stars&order=desc&per_page=100"
    Write-Host ("Searching: " + $query.q)
    $result = Invoke-GitHub $uri
    foreach ($repo in @($result.items)) {
        Add-Repo $repo $query.kind @() $false $false
    }
    Start-Sleep -Seconds $searchDelay
}

# A hand-picked seed keeps the rankings useful even when GitHub's topic
# tagging is noisy or a well-known project does not carry the topic yet.
$seeds = @(
    @{ repo = "modelcontextprotocol/servers"; kind = "mcp"; official = $true; curated = $true; tags = @("官方", "参考实现") },
    @{ repo = "github/github-mcp-server"; kind = "mcp"; official = $true; curated = $true; tags = @("官方", "GitHub") },
    @{ repo = "microsoft/playwright-mcp"; kind = "mcp"; official = $true; curated = $true; tags = @("官方", "浏览器") },
    @{ repo = "ChromeDevTools/chrome-devtools-mcp"; kind = "mcp"; official = $true; curated = $true; tags = @("官方", "浏览器") },
    @{ repo = "upstash/context7"; kind = "mcp"; curated = $true; tags = @("文档", "搜索") },
    @{ repo = "oraios/serena"; kind = "mcp"; curated = $true; tags = @("代码", "语义检索") },
    @{ repo = "firecrawl/firecrawl-mcp-server"; kind = "mcp"; curated = $true; tags = @("抓取", "搜索") },
    @{ repo = "supabase-community/supabase-mcp"; kind = "mcp"; official = $true; curated = $true; tags = @("官方", "数据库") },
    @{ repo = "browserbase/mcp-server-browserbase"; kind = "mcp"; curated = $true; tags = @("浏览器", "自动化") },
    @{ repo = "cloudflare/mcp-server-cloudflare"; kind = "mcp"; official = $true; curated = $true; tags = @("官方", "云") },
    @{ repo = "mongodb-js/mongodb-mcp-server"; kind = "mcp"; official = $true; curated = $true; tags = @("官方", "数据库") },
    @{ repo = "redis/mcp-redis"; kind = "mcp"; official = $true; curated = $true; tags = @("官方", "数据库") },
    @{ repo = "grafana/mcp-grafana"; kind = "mcp"; official = $true; curated = $true; tags = @("官方", "可观测性") },
    @{ repo = "hashicorp/terraform-mcp-server"; kind = "mcp"; official = $true; curated = $true; tags = @("官方", "基础设施") },
    @{ repo = "stripe/agent-toolkit"; kind = "mcp"; official = $true; curated = $true; tags = @("官方", "支付") },
    @{ repo = "blazickjp/arxiv-mcp-server"; kind = "mcp"; curated = $true; tags = @("科研", "论文") },
    @{ repo = "openags/paper-search-mcp"; kind = "mcp"; curated = $true; tags = @("科研", "文献检索") },
    @{ repo = "54yyyu/zotero-mcp"; kind = "mcp"; curated = $true; tags = @("科研", "Zotero") },
    @{ repo = "anthropics/skills"; kind = "skill"; official = $true; curated = $true; tags = @("官方", "Agent Skills") },
    @{ repo = "addyosmani/agent-skills"; kind = "skill"; curated = $true; tags = @("工程", "开发") },
    @{ repo = "coreyhaines31/marketingskills"; kind = "skill"; curated = $true; tags = @("营销", "增长") },
    @{ repo = "wshobson/agents"; kind = "skill"; curated = $true; tags = @("Agent", "工作流") },
    @{ repo = "alirezarezvani/claude-skills"; kind = "skill"; curated = $true; tags = @("技能合集") },
    @{ repo = "K-Dense-AI/scientific-agent-skills"; kind = "skill"; curated = $true; tags = @("科研", "科学") },
    @{ repo = "brycewang-stanford/Auto-Empirical-Research-Skills"; kind = "skill"; curated = $true; tags = @("科研", "实证研究") },
    @{ repo = "WUBING2023/PaperSpine"; kind = "skill"; curated = $true; tags = @("科研", "文献综述") },
    @{ repo = "mvanhorn/last30days-skill"; kind = "skill"; curated = $true; tags = @("调研", "资料检索") },
    @{ repo = "obsidianmd/obsidian-skills"; kind = "skill"; official = $true; curated = $true; tags = @("官方", "笔记") },
    @{ repo = "google-gemini/gemini-cli"; kind = "tool"; official = $true; curated = $true; tags = @("官方", "CLI") },
    @{ repo = "openai/codex"; kind = "tool"; official = $true; curated = $true; tags = @("官方", "CLI") },
    @{ repo = "anthropics/claude-code"; kind = "tool"; official = $true; curated = $true; tags = @("官方", "CLI") },
    @{ repo = "Aider-AI/aider"; kind = "tool"; curated = $true; tags = @("CLI", "编程") },
    @{ repo = "block/goose"; kind = "tool"; curated = $true; tags = @("Agent", "本地") },
    @{ repo = "cline/cline"; kind = "tool"; curated = $true; tags = @("IDE", "Agent") },
    @{ repo = "continuedev/continue"; kind = "tool"; curated = $true; tags = @("IDE", "Agent") },
    @{ repo = "sst/opencode"; kind = "tool"; curated = $true; tags = @("CLI", "编程") },
    @{ repo = "QwenLM/qwen-code"; kind = "tool"; official = $true; curated = $true; tags = @("官方", "CLI") },
    @{ repo = "charmbracelet/crush"; kind = "tool"; curated = $true; tags = @("CLI", "终端") },
    @{ repo = "RooCodeInc/Roo-Code"; kind = "tool"; curated = $true; tags = @("IDE", "Agent") },
    @{ repo = "musistudio/claude-code-router"; kind = "tool"; curated = $true; tags = @("CLI", "路由") },
    @{ repo = "modelcontextprotocol/inspector"; kind = "tool"; official = $true; curated = $true; tags = @("官方", "调试") },
    @{ repo = "github/copilot-cli"; kind = "tool"; official = $true; curated = $true; tags = @("官方", "CLI") },
    @{ repo = "Future-House/paper-qa"; kind = "tool"; curated = $true; tags = @("科研", "文献问答") },
    @{ repo = "PDFMathTranslate/PDFMathTranslate"; kind = "tool"; curated = $true; tags = @("科研", "论文翻译") },
    @{ repo = "papersgpt/papersgpt-for-zotero"; kind = "tool"; curated = $true; tags = @("科研", "Zotero") },
    @{ repo = "SakanaAI/AI-Scientist"; kind = "tool"; curated = $true; tags = @("科研", "自动化研究") },
    @{ repo = "microsoft/RD-Agent"; kind = "tool"; official = $true; curated = $true; tags = @("官方", "科研") },
    @{ repo = "assafelovic/gpt-researcher"; kind = "tool"; curated = $true; tags = @("科研", "深度调研") },
    @{ repo = "stanford-oval/storm"; kind = "tool"; curated = $true; tags = @("科研", "报告生成") },
    @{ repo = "microsoft/markitdown"; kind = "tool"; official = $true; curated = $true; tags = @("官方", "文档") }
)

foreach ($seed in $seeds) {
    if ($script:items.ContainsKey($seed.repo)) {
        $existing = $script:items[$seed.repo]
        $existing.curated = $true
        if ($seed.official) { $existing.official = $true }
        foreach ($tag in @($seed.tags)) {
            if (-not $existing.topics.Contains($tag)) {
                $existing.topics = @(@($existing.topics) + $tag)
            }
        }
        continue
    }
    try {
        Write-Host ("Fetching seed: " + $seed.repo)
        $repo = Invoke-GitHub ("https://api.github.com/repos/" + $seed.repo)
        Add-Repo $repo $seed.kind @($seed.tags) $true ([bool]$seed.official)
        Start-Sleep -Milliseconds 300
    }
    catch {
        Write-Warning ("Seed failed: " + $seed.repo + " - " + $_.Exception.Message)
    }
}

foreach ($item in $script:items.Values) {
    $item.categories = @(Get-Categories $item.name $item.summary $item.topics)
}

$all = @($script:items.Values)
$resultItems = New-Object System.Collections.Generic.List[object]
foreach ($kind in @("mcp", "skill", "tool")) {
    $list = @($all | Where-Object { $_.kind -eq $kind } | Sort-Object { [int]$_.stars } -Descending)
    $selected = New-Object System.Collections.Generic.List[object]
    foreach ($item in $list) {
        if ($selected.Count -ge $PerKind -and -not $item.curated) { continue }
        $selected.Add($item)
    }
    foreach ($item in $selected) { $resultItems.Add($item) }
}

$counts = [ordered]@{ mcp = 0; skill = 0; tool = 0 }
foreach ($item in $resultItems) { $counts[$item.kind] = $counts[$item.kind] + 1 }
$file = [ordered]@{
    version     = 1
    generatedAt = [DateTime]::UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
    source      = "GitHub topics + curated seeds"
    counts      = $counts
    items       = $resultItems
}

$json = $file | ConvertTo-Json -Depth 8
$dir = Split-Path -Parent $Output
if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force $dir | Out-Null }
[System.IO.File]::WriteAllText($Output, $json, (New-Object System.Text.UTF8Encoding($false)))
Write-Host ("Wrote " + $resultItems.Count + " items to " + $Output)

# Star growth needs one extra request per repository. With a token this is
# cheap; without one it would exhaust the remaining hourly quota, so leave
# the field as unknown and let the user run update-star-growth.ps1 later.
if (-not [string]::IsNullOrWhiteSpace($Token)) {
    $growth = Join-Path $PSScriptRoot "update-star-growth.ps1"
    if (Test-Path $growth) {
        Write-Host "Refreshing 7-day star growth..."
        & $growth -Path $Output -Token $Token
    }
}
