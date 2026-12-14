# Generates a CHANGELOG.md section from git history.
#
# Grouping is by Conventional Commit prefix (feat / fix / perf / refactor / docs /
# build / chore). Commits without a recognised prefix are listed as 其他.
#
# Called by build.ps1 before packing, so the exe always embeds a changelog that
# matches the commit it was built from.
#
# Behaviour:
#   * If CHANGELOG.md already has a "## <version>" heading, it is treated as
#     hand-written release notes and left untouched (the release manager owns it).
#   * Otherwise a generated section for <version> is prepended above the existing
#     content, so history accumulates instead of being overwritten.

param(
    [string]$Out = "$PSScriptRoot\..\CHANGELOG.md",
    [string]$Version = '',
    [int]$MaxCommits = 200
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Push-Location $repo
try {
    $isRepo = $true
    try { & git rev-parse --git-dir 2>$null | Out-Null } catch { $isRepo = $false }
    if (-not $isRepo) {
        Write-Host 'Not a git repository; keeping the existing CHANGELOG.md.' -ForegroundColor Yellow
        exit 0
    }

    $commit = (& git rev-parse --short=12 HEAD 2>$null)
    if (-not $commit) { $commit = '000000000000' }

    if (-not $Version) {
        $Version = ([xml](Get-Content (Join-Path $repo 'Directory.Build.props'))).Project.PropertyGroup.Version
    }

    # A hand-written section for this version always wins.
    if (Test-Path $Out) {
        $existing = Get-Content $Out -Raw -ErrorAction SilentlyContinue
        if ($existing -and $existing -match ('(?m)^##\s+' + [regex]::Escape($Version) + '(\s|$)')) {
            Write-Host "changelog: $Version already documented; keeping it." -ForegroundColor DarkGray
            exit 0
        }
    }

    $previous = ''
    if (Test-Path $Out) {
        $previous = Get-Content $Out -Raw -ErrorAction SilentlyContinue
    }

    $date = (Get-Date).ToString('yyyy-MM-dd')

    # "<short-sha>|<subject>" per line, newest first.
    $log = & git log -n $MaxCommits --pretty=format:'%h|%s' 2>$null
    if (-not $log) {
        Write-Host 'No commits yet; keeping the existing CHANGELOG.md.' -ForegroundColor Yellow
        exit 0
    }

    $buckets = [ordered]@{
        'feat'     = @{ Title = '新增'; Items = New-Object System.Collections.Generic.List[string] }
        'fix'      = @{ Title = '修复'; Items = New-Object System.Collections.Generic.List[string] }
        'perf'     = @{ Title = '性能'; Items = New-Object System.Collections.Generic.List[string] }
        'refactor' = @{ Title = '重构'; Items = New-Object System.Collections.Generic.List[string] }
        'docs'     = @{ Title = '文档'; Items = New-Object System.Collections.Generic.List[string] }
        'build'    = @{ Title = '构建'; Items = New-Object System.Collections.Generic.List[string] }
        'chore'    = @{ Title = '杂项'; Items = New-Object System.Collections.Generic.List[string] }
        'other'    = @{ Title = '其他'; Items = New-Object System.Collections.Generic.List[string] }
    }

    foreach ($line in $log) {
        $parts = $line -split '\|', 2
        if ($parts.Count -lt 2) { continue }
        $sha = $parts[0]
        $subject = $parts[1]

        # "feat(ui): add thing"  -> type=feat, text="add thing"
        $type = 'other'
        $text = $subject
        if ($subject -match '^(?<type>[a-zA-Z]+)(\([^)]*\))?!?:\s*(?<text>.+)$') {
            $candidate = $Matches['type'].ToLowerInvariant()
            if ($buckets.Contains($candidate)) {
                $type = $candidate
                $text = $Matches['text']
            }
        }

        if ($text.Length -gt 0) {
            $text = $text.Substring(0, 1).ToUpperInvariant() + $text.Substring(1)
        }

        # No markdown decorations: the changelog is rendered as plain text in-app.
        $buckets[$type].Items.Add(('{0} ({1})' -f $text, $sha))
    }

    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine("## $Version — $date")

    $any = $false
    foreach ($key in $buckets.Keys) {
        $bucket = $buckets[$key]
        if ($bucket.Items.Count -eq 0) { continue }
        $any = $true
        [void]$sb.AppendLine()
        [void]$sb.AppendLine("### $($bucket.Title)")
        [void]$sb.AppendLine()
        foreach ($item in $bucket.Items) {
            [void]$sb.AppendLine("- $item")
        }
    }

    if (-not $any) {
        [void]$sb.AppendLine()
        [void]$sb.AppendLine('- （本次构建没有可列出的提交）')
    }

    $generated = $sb.ToString().TrimEnd()
    if ($previous) {
        # Keep older sections below the new one.
        $generated = $generated + "`r`n`r`n" + $previous.TrimEnd()
    }

    Set-Content -Path $Out -Value $generated -Encoding utf8
    $total = ($buckets.Values | ForEach-Object { $_.Items.Count } | Measure-Object -Sum).Sum
    Write-Host "changelog: $Out ($total entries)" -ForegroundColor DarkGray
}
finally {
    Pop-Location
}
