param([switch]$List)

$ErrorActionPreference = "SilentlyContinue"
try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false } catch { }
try { $OutputEncoding = [System.Text.Encoding]::UTF8 } catch { }
try { $Host.UI.RawUI.WindowTitle = "Claude CLI · 会话记录" } catch { }

$claudeHome = $env:CLAUDE_CONFIG_DIR
if ([string]::IsNullOrWhiteSpace($claudeHome)) {
    $claudeHome = Join-Path $env:USERPROFILE ".claude"
}
$projectsDir = Join-Path $claudeHome "projects"
$historyPath = Join-Path $claudeHome "history.jsonl"

function Get-Prop($obj, [string]$name) {
    if ($null -eq $obj) { return $null }
    $p = $obj.PSObject.Properties[$name]
    if ($null -eq $p) { return $null }
    return $p.Value
}

function Get-MessageText($entry) {
    $summary = [string](Get-Prop $entry "summary")
    if (-not [string]::IsNullOrWhiteSpace($summary)) { return $summary }
    $message = Get-Prop $entry "message"
    if ($null -eq $message) { return "" }
    $content = Get-Prop $message "content"
    if ($content -is [string]) { return $content }
    if ($null -eq $content) { return "" }
    $parts = New-Object System.Collections.Generic.List[string]
    foreach ($block in $content) {
        if ((Get-Prop $block "type") -eq "text") {
            $text = [string](Get-Prop $block "text")
            if (-not [string]::IsNullOrWhiteSpace($text)) { $parts.Add($text) }
        }
    }
    return ($parts -join " ")
}

function Test-Meaningful($text) {
    $t = Clean-Title $text
    if ([string]::IsNullOrWhiteSpace($t)) { return $false }
    if ($t -match '^(/[a-zA-Z]+|![a-zA-Z]*)$') { return $false }
    if ($t -match '^\d{1,4}$') { return $false }
    return $true
}

function Clean-Title($text) {
    if ($null -eq $text) { return "" }
    $t = [string]$text
    $t = $t -replace '(?s)<(ide_opened_file|system-reminder|command-name|command-message|command-args|local-command-stdout|local-command-stderr)>.*?</\1>', ' '
    $t = $t -replace '<[^>]{0,400}>', ' '
    $t = $t -replace '[\r\n\t]+', ' '
    $t = $t -replace '\s{2,}', ' '
    $t = $t.Trim()
    if ($t.Length -gt 240) { $t = $t.Substring(0, 240) }
    return $t
}

function Read-Header($path) {
    $cwd = ""
    $title = ""
    $fallback = ""
    $reader = $null
    try {
        $reader = New-Object System.IO.StreamReader($path, [System.Text.Encoding]::UTF8, $true)
        $n = 0
        while (($line = $reader.ReadLine()) -ne $null -and $n -lt 100) {
            $n++
            if ([string]::IsNullOrWhiteSpace($line)) { continue }
            if ($cwd -and $title) { break }
            try { $o = $line | ConvertFrom-Json } catch { continue }
            if (-not $cwd) {
                $c = [string](Get-Prop $o "cwd")
                if (-not [string]::IsNullOrWhiteSpace($c)) { $cwd = $c }
            }
            if (-not $title -and [string](Get-Prop $o "type") -eq "user") {
                $t = Clean-Title (Get-MessageText $o)
                if ($t) {
                    if (-not $fallback) { $fallback = $t }
                    if (Test-Meaningful $t) { $title = $t }
                }
            }
        }
    } catch {
    } finally {
        if ($reader) { $reader.Close() }
    }
    if (-not $title -and (Test-Meaningful $fallback)) { $title = $fallback }
    return @{ Cwd = $cwd; Title = $title }
}

function Short-Project($path) {
    if ([string]::IsNullOrWhiteSpace($path)) { return "(未知目录)" }
    $p = $path.TrimEnd('\', '/')
    try {
        $leaf = Split-Path -LiteralPath $p -Leaf
        $parent = Split-Path -LiteralPath (Split-Path -LiteralPath $p -Parent) -Leaf
        if ($parent -and $leaf) { return "$parent\$leaf" }
        if ($leaf) { return $leaf }
    } catch { }
    return $p
}

function Cut-Text($text, [int]$max) {
    if ($null -eq $text) { return "" }
    $t = [string]$text
    if ($max -lt 4) { $max = 4 }
    if ($t.Length -le $max) { return $t }
    return $t.Substring(0, $max - 1) + [char]0x2026
}

function Get-DisplayWidth($text) {
    $w = 0
    foreach ($ch in $text.ToCharArray()) {
        $c = [int]$ch
        if (($c -ge 0x1100 -and $c -le 0x115F) -or
            ($c -ge 0x2E80 -and $c -le 0xA4CF) -or
            ($c -ge 0xAC00 -and $c -le 0xD7A3) -or
            ($c -ge 0xF900 -and $c -le 0xFAFF) -or
            ($c -ge 0xFE30 -and $c -le 0xFE4F) -or
            ($c -ge 0xFF00 -and $c -le 0xFF60) -or
            ($c -ge 0xFFE0 -and $c -le 0xFFE6) -or
            ($c -ge 0x1F000 -and $c -le 0x1FAFF)) { $w += 2 } else { $w += 1 }
    }
    return $w
}

function Pad-Display($text, [int]$width) {
    $w = Get-DisplayWidth $text
    if ($w -ge $width) { return $text }
    return $text + (" " * ($width - $w))
}

function Cut-Display($text, [int]$width) {
    if ($null -eq $text) { return "" }
    $t = [string]$text
    if ($width -lt 2) { return "" }
    $used = 0
    $i = 0
    while ($i -lt $t.Length) {
        $c = [int]$t[$i]
        $cw = 1
        if (($c -ge 0x1100 -and $c -le 0x115F) -or
            ($c -ge 0x2E80 -and $c -le 0xA4CF) -or
            ($c -ge 0xAC00 -and $c -le 0xD7A3) -or
            ($c -ge 0xF900 -and $c -le 0xFAFF) -or
            ($c -ge 0xFE30 -and $c -le 0xFE4F) -or
            ($c -ge 0xFF00 -and $c -le 0xFF60) -or
            ($c -ge 0xFFE0 -and $c -le 0xFFE6)) { $cw = 2 }
        if ($used + $cw -gt $width) {
            if ($i -le 0) { return "" }
            return $t.Substring(0, $i - 1) + [char]0x2026
        }
        $used += $cw
        $i++
    }
    return $t
}

# Collect session IDs from Claude's prompt history. This is much cheaper than
# walking the very large transcript files and also gives us the project path.
$history = @{}
if (Test-Path -LiteralPath $historyPath) {
    $reader = $null
    try {
        $reader = New-Object System.IO.StreamReader($historyPath, [System.Text.Encoding]::UTF8, $true)
        while (($line = $reader.ReadLine()) -ne $null) {
            if ([string]::IsNullOrWhiteSpace($line)) { continue }
            try { $o = $line | ConvertFrom-Json } catch { continue }
            $id = [string](Get-Prop $o "sessionId")
            if ([string]::IsNullOrWhiteSpace($id)) { continue }
            $ms = 0L
            [void][long]::TryParse([string](Get-Prop $o "timestamp"), [ref]$ms)
            $when = [DateTime]::MinValue
            if ($ms -gt 0) {
                try { $when = [DateTimeOffset]::FromUnixTimeMilliseconds($ms).LocalDateTime } catch { }
            }
            $project = [string](Get-Prop $o "project")
            $display = Clean-Title (Get-Prop $o "display")
            if (-not $history.ContainsKey($id)) {
                $history[$id] = [pscustomobject]@{
                    Project = $project; First = $display; FirstMeaningful = $null;
                    FirstMeaningfulAt = [DateTime]::MaxValue; Last = $display; LastAt = $when
                }
            } else {
                $h = $history[$id]
                if ($project) { $h.Project = $project }
                if ($when -gt $h.LastAt) { $h.LastAt = $when; $h.Last = $display }
                if (Test-Meaningful $display) {
                    if (-not $h.FirstMeaningfulAt -or $when -lt $h.FirstMeaningfulAt) {
                        $h.FirstMeaningful = $display
                        $h.FirstMeaningfulAt = $when
                    }
                }
            }
        }
    } finally {
        if ($reader) { $reader.Close() }
    }
}

$sessions = New-Object System.Collections.ArrayList
if (Test-Path -LiteralPath $projectsDir) {
    $files = @(Get-ChildItem -LiteralPath $projectsDir -Recurse -Filter "*.jsonl" -File -ErrorAction SilentlyContinue)
    foreach ($file in $files) {
        $id = $file.BaseName
        if ($id -notmatch '^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$') { continue }
        if (-not $file.Directory.Parent -or $file.Directory.Parent.FullName -ine $projectsDir) { continue }

        $h = $null
        if ($history.ContainsKey($id)) { $h = $history[$id] }
        $header = $null
        $project = ""
        $title = ""
        if ($h) {
            $project = [string]$h.Project
            if ($h.FirstMeaningful) { $title = $h.FirstMeaningful }
            elseif (Test-Meaningful $h.First) { $title = $h.First }
            elseif (Test-Meaningful $h.Last) { $title = $h.Last }
        }
        if (-not $project -or -not $title) {
            $header = Read-Header $file.FullName
            if (-not $project) { $project = [string]$header.Cwd }
            if (-not $title) { $title = [string]$header.Title }
        }
        if (-not $project) { $project = $file.Directory.Name }
        if (-not $title) { $title = "(无标题会话)" }
        $lastAt = $file.LastWriteTime
        if ($h -and $h.LastAt -and $h.LastAt -gt $lastAt) { $lastAt = $h.LastAt }

        [void]$sessions.Add([pscustomobject]@{
            Id = $id; Project = $project; Title = $title; LastAt = $lastAt; Path = $file.FullName
        })
    }
}
$items = @($sessions | Sort-Object -Property LastAt -Descending)

if ($items.Count -eq 0) {
    Write-Host ""
    Write-Host "  没有找到 Claude CLI 会话记录。" -ForegroundColor Yellow
    Write-Host "  先运行一次 claude，完成对话后再回来。" -ForegroundColor DarkGray
    Write-Host ""
    return
}

if ($List) {
    foreach ($s in $items) {
        "{0:yyyy-MM-dd HH:mm}  {1}  {2}" -f $s.LastAt, (Short-Project $s.Project), $s.Title
    }
    return
}

# Optional mouse support: ReadConsoleInput lets a click select a row. If the
# console host refuses the P/Invoke setup, fall back to ReadKey cleanly.
$useMouse = $false
try {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class CopilotCliConsole {
    private const int STD_INPUT_HANDLE = -10;
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetStdHandle(int nStdHandle);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetConsoleMode(IntPtr h, out uint mode);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleMode(IntPtr h, uint mode);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool ReadConsoleInput(IntPtr h, [Out] INPUT_RECORD[] buffer, uint length, out uint read);

    [StructLayout(LayoutKind.Explicit)]
    public struct INPUT_RECORD {
        [FieldOffset(0)] public ushort EventType;
        [FieldOffset(4)] public KEY_EVENT_RECORD KeyEvent;
        [FieldOffset(4)] public MOUSE_EVENT_RECORD MouseEvent;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct KEY_EVENT_RECORD {
        public int bKeyDown;
        public ushort wRepeatCount;
        public ushort wVirtualKeyCode;
        public ushort wVirtualScanCode;
        public char UnicodeChar;
        public uint dwControlKeyState;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct COORD { public short X; public short Y; }
    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSE_EVENT_RECORD {
        public COORD dwMousePosition;
        public uint dwButtonState;
        public uint dwControlKeyState;
        public uint dwEventFlags;
    }

    private static uint _oldMode;
    private static bool _saved;

    public static bool Enable() {
        IntPtr h = GetStdHandle(STD_INPUT_HANDLE);
        uint mode;
        if (!GetConsoleMode(h, out mode)) return false;
        _oldMode = mode;
        _saved = true;
        mode |= 0x0080; // ENABLE_EXTENDED_FLAGS
        mode |= 0x0010; // ENABLE_MOUSE_INPUT
        mode &= ~0x0040u; // ENABLE_QUICK_EDIT_MODE
        return SetConsoleMode(h, mode);
    }

    public static void Disable() {
        if (!_saved) return;
        IntPtr h = GetStdHandle(STD_INPUT_HANDLE);
        SetConsoleMode(h, _oldMode);
        _saved = false;
    }

    // Returns a virtual-key code, 0x10000 for a left click (mouseRow is set),
    // or -1 for a non-input event.
    public static int ReadEvent(out int mouseRow) {
        mouseRow = -1;
        IntPtr h = GetStdHandle(STD_INPUT_HANDLE);
        INPUT_RECORD[] buffer = new INPUT_RECORD[16];
        while (true) {
            uint read;
            if (!ReadConsoleInput(h, buffer, 16, out read)) return -1;
            for (uint i = 0; i < read; i++) {
                INPUT_RECORD r = buffer[i];
                if (r.EventType == 1) {
                    if (r.KeyEvent.bKeyDown == 0) continue;
                    int vk = r.KeyEvent.wVirtualKeyCode;
                    if (vk != 0) return vk;
                } else if (r.EventType == 2) {
                    if (r.MouseEvent.dwEventFlags == 0 && (r.MouseEvent.dwButtonState & 1) != 0) {
                        mouseRow = r.MouseEvent.dwMousePosition.Y;
                        return 0x10000;
                    }
                }
            }
        }
    }
}
'@
    $useMouse = [CopilotCliConsole]::Enable()
} catch {
    $useMouse = $false
}

function Read-Choice {
    if ($useMouse) {
        $row = -1
        try {
            $vk = [CopilotCliConsole]::ReadEvent([ref]$row)
        } catch {
            try { [CopilotCliConsole]::Disable() } catch { }
            $script:useMouse = $false
            return @{ Key = ""; Row = -1 }
        }
        if ($vk -eq -1) {
            try { [CopilotCliConsole]::Disable() } catch { }
            $script:useMouse = $false
            return @{ Key = ""; Row = -1 }
        }
        if ($vk -eq 0x10000) { return @{ Key = "Click"; Row = $row } }
        switch ($vk) {
            0x26 { return @{ Key = "Up"; Row = -1 } }
            0x28 { return @{ Key = "Down"; Row = -1 } }
            0x21 { return @{ Key = "PageUp"; Row = -1 } }
            0x22 { return @{ Key = "PageDown"; Row = -1 } }
            0x24 { return @{ Key = "Home"; Row = -1 } }
            0x23 { return @{ Key = "End"; Row = -1 } }
            0x0D { return @{ Key = "Enter"; Row = -1 } }
            0x1B { return @{ Key = "Escape"; Row = -1 } }
        }
        return @{ Key = ""; Row = -1 }
    }
    $k = [Console]::ReadKey($true)
    switch ($k.Key) {
        "UpArrow" { return @{ Key = "Up"; Row = -1 } }
        "DownArrow" { return @{ Key = "Down"; Row = -1 } }
        "PageUp" { return @{ Key = "PageUp"; Row = -1 } }
        "PageDown" { return @{ Key = "PageDown"; Row = -1 } }
        "Home" { return @{ Key = "Home"; Row = -1 } }
        "End" { return @{ Key = "End"; Row = -1 } }
        "Enter" { return @{ Key = "Enter"; Row = -1 } }
        "Escape" { return @{ Key = "Escape"; Row = -1 } }
    }
    return @{ Key = ""; Row = -1 }
}

$index = 0
$top = 0
$rowTop = 4

function Get-WindowSize {
    $w = 100
    $h = 26
    try { $w = [Console]::WindowWidth; } catch { }
    try { $h = [Console]::WindowHeight; } catch { }
    if ($w -lt 50) { $w = 100 }
    if ($h -lt 10) { $h = 26 }
    return @{ W = $w; H = $h }
}

function Write-Row($text, [ConsoleColor]$color) {
    $size = Get-WindowSize
    $line = Cut-Display $text ($size.W - 1)
    [Console]::ForegroundColor = $color
    $pad = Pad-Display $line ($size.W - 1)
    [Console]::Write($pad)
    [Console]::Write("`n")
    [Console]::ResetColor()
}

function Draw {
    $size = Get-WindowSize
    $page = [Math]::Max(3, $size.H - $rowTop - 3)
    if ($index -lt $top) { $script:top = $index }
    if ($index -ge $top + $page) { $script:top = $index - $page + 1 }
    if ($top -lt 0) { $script:top = 0 }
    $max = [Math]::Min($items.Count, $top + $page)

    [Console]::SetCursorPosition(0, 0)
    Write-Row ("Claude CLI 会话  ·  共 " + $items.Count + " 条") Cyan
    Write-Row "  ↑ / ↓ 选择    单击选择    PgUp / PgDn 翻页    Enter 打开    Esc 退出" DarkGray
    Write-Row ("  " + ("-" * [Math]::Max(10, $size.W - 5))) DarkGray
    Write-Row "" DarkGray
    for ($i = $top; $i -lt $max; $i++) {
        $s = $items[$i]
        $date = $s.LastAt.ToString("MM-dd HH:mm")
        $proj = Short-Project $s.Project
        $title = $s.Title
        $prefix = if ($i -eq $index) { "  > " } else { "    " }
        $fixed = 2 + 12 + 2
        $titleWidth = [Math]::Max(12, $size.W - $fixed - 30)
        $line = $prefix + $date + "  " + (Cut-Text $proj 28) + "  " + (Cut-Text $title $titleWidth)
        if ($i -eq $index) {
            Write-Row $line Cyan
        } else {
            Write-Row $line Gray
        }
    }
    for ($i = $max; $i -lt $top + $page; $i++) {
        Write-Row "" DarkGray
    }
    Write-Row "" DarkGray
    Write-Row ("  目录: " + $items[$index].Project) DarkGray
}

function Open-Session($s) {
    [Console]::CursorVisible = $true
    if ($useMouse) { [CopilotCliConsole]::Disable() }
    [Console]::Clear()
    $project = [string]$s.Project
    if ($project -and (Test-Path -LiteralPath $project)) {
        Set-Location -LiteralPath $project
    } else {
        Set-Location -LiteralPath $env:USERPROFILE
        Write-Host "  (原项目目录不存在，从用户目录恢复会话)" -ForegroundColor DarkGray
    }
    $command = Get-Command claude -ErrorAction SilentlyContinue
    if (-not $command) {
        Write-Host "  找不到 claude 命令，请确认已安装 Claude Code。" -ForegroundColor Yellow
        return
    }
    Write-Host ""
    Write-Host ("  正在打开: " + $s.Title) -ForegroundColor Cyan
    Write-Host ("  目录: " + (Get-Location)) -ForegroundColor DarkGray
    Write-Host ""
    & claude --resume $s.Id
    $code = $LASTEXITCODE
    Write-Host ""
    Write-Host ("  Claude 会话已结束（退出码 " + $code + "）") -ForegroundColor DarkGray
}

try {
    [Console]::CursorVisible = $false
    [Console]::Clear()
    :main while ($true) {
        Draw
        $choice = Read-Choice
        switch ($choice.Key) {
            "Up" { if ($index -gt 0) { $index-- } }
            "Down" { if ($index -lt $items.Count - 1) { $index++ } }
            "PageUp" { $index = [Math]::Max(0, $index - 8) }
            "PageDown" { $index = [Math]::Min($items.Count - 1, $index + 8) }
            "Home" { $index = 0 }
            "End" { $index = $items.Count - 1 }
            "Click" {
                $size = Get-WindowSize
                $page = [Math]::Max(3, $size.H - $rowTop - 3)
                $row = $choice.Row - $rowTop
                if ($row -ge 0 -and $row -lt $page) {
                    $picked = $top + $row
                    if ($picked -lt $items.Count) {
                        $index = $picked
                        Draw
                        Open-Session $items[$index]
                        break main
                    }
                }
            }
            "Enter" {
                Draw
                Open-Session $items[$index]
                break main
            }
            "Escape" { break main }
        }
    }
} finally {
    if ($useMouse) { try { [CopilotCliConsole]::Disable() } catch { } }
    try { [Console]::CursorVisible = $true } catch { }
    try { [Console]::ResetColor() } catch { }
}
