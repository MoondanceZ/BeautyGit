#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Tag,
    [string]$Repository = 'MoondanceZ/BeautyGit',
    [string]$TargetRef = 'HEAD',
    [string]$OutputPath
)

$ErrorActionPreference = 'Stop'

function Parse-SemVer([string]$Name) {
    if ($Name -notmatch '^v(?<maj>\d+)\.(?<min>\d+)\.(?<pat>\d+)(?:\.(?<rev>\d+))?(?:-(?<pre>[0-9A-Za-z.-]+))?$') {
        return $null
    }
    $pre = $Matches['pre']
    return [pscustomobject]@{
        Tag      = $Name
        Major    = [int]$Matches['maj']
        Minor    = [int]$Matches['min']
        Patch    = [int]$Matches['pat']
        Revision = if ($Matches['rev']) { [int]$Matches['rev'] } else { 0 }
        IsStable = [string]::IsNullOrEmpty($pre)
        Pre      = if ($pre) { $pre } else { '' }
    }
}

function Compare-SemVer($A, $B) {
    foreach ($prop in @('Major', 'Minor', 'Patch', 'Revision')) {
        $diff = $A.$prop.CompareTo($B.$prop)
        if ($diff -ne 0) { return $diff }
    }
    if ($A.IsStable -ne $B.IsStable) { return $(if ($A.IsStable) { 1 } else { -1 }) }
    return [StringComparer]::OrdinalIgnoreCase.Compare($A.Pre, $B.Pre)
}

$currentVer = Parse-SemVer $Tag
if ($null -eq $currentVer) {
    throw "标签格式无效：$Tag（应为小写 v 开头的版本号，如 v0.20.1）"
}

$allTags = @(& git tag --merged $TargetRef --list 'v[0-9]*' 2>$null)
$previousCandidates = @()
foreach ($candidate in $allTags) {
    if ([string]::IsNullOrWhiteSpace($candidate) -or $candidate -eq $Tag) { continue }
    $parsed = Parse-SemVer $candidate.Trim()
    if ($null -eq $parsed) { continue }
    if ((Compare-SemVer $parsed $currentVer) -lt 0) {
        $previousCandidates += $parsed
    }
}

$prevTag = $null
if ($previousCandidates.Count -gt 0) {
    $sorted = [System.Collections.Generic.List[object]]::new()
    foreach ($item in $previousCandidates) { $sorted.Add($item) }
    $sorted.Sort([System.Comparison[object]]{ param($x, $y) -(Compare-SemVer $x $y) })
    $prevTag = $sorted[0].Tag
}

$gitArgs = @('log', '--no-merges', '--format=%H%x1f%h%x1f%s')
if ($prevTag) {
    $gitArgs += "$prevTag..$TargetRef"
} else {
    $gitArgs += @('-n', '50', $TargetRef)
}

$rawCommits = @(& git @gitArgs)
if ($LASTEXITCODE -ne 0) { throw "git log 失败，退出码 $LASTEXITCODE" }

$groups = [ordered]@{
    feat     = [System.Collections.Generic.List[string]]::new()
    fix      = [System.Collections.Generic.List[string]]::new()
    improve  = [System.Collections.Generic.List[string]]::new()
    chore    = [System.Collections.Generic.List[string]]::new()
    other    = [System.Collections.Generic.List[string]]::new()
}

foreach ($line in $rawCommits) {
    if ([string]::IsNullOrWhiteSpace($line)) { continue }
    $parts = $line -split "`u{001F}", 3
    if ($parts.Length -lt 3) { continue }
    $fullHash = $parts[0]
    $shortHash = $parts[1]
    $subject = $parts[2].Trim()

    $bucket = 'other'
    $display = $subject
    if ($subject -match '^(?<type>[a-zA-Z]+)(?:\((?<scope>[^)]+)\))?!?:\s*(?<desc>.+)$') {
        $type = $Matches['type'].ToLowerInvariant()
        $scope = $Matches['scope']
        $desc = $Matches['desc'].Trim()
        $display = if ($scope) { "**$scope**：$desc" } else { $desc }
        $bucket = switch ($type) {
            'feat' { 'feat' }
            'fix' { 'fix' }
            { $_ -in @('perf', 'refactor') } { 'improve' }
            { $_ -in @('docs', 'style', 'ci', 'chore', 'build', 'test') } { 'chore' }
            default { 'other' }
        }
    }

    $link = "[$shortHash](https://github.com/$Repository/commit/$fullHash)"
    $groups[$bucket].Add("- $display ($link)")
}

$titles = [ordered]@{
    feat    = '### ✨ 新增功能'
    fix     = '### 🐛 问题修复'
    improve = '### ⚡ 性能与重构'
    chore   = '### 📝 文档与工程'
    other   = '### 🔧 其他变更'
}

$lines = [System.Collections.Generic.List[string]]::new()
if ($prevTag) {
    $lines.Add("## 与 $prevTag 相比的变更")
    $lines.Add('')
} else {
    $lines.Add("## $Tag 变更摘要")
    $lines.Add('')
}

$hasItems = $false
foreach ($key in $titles.Keys) {
    if ($groups[$key].Count -eq 0) { continue }
    $hasItems = $true
    $lines.Add($titles[$key])
    $lines.Add('')
    foreach ($entry in $groups[$key]) {
        $lines.Add($entry)
    }
    $lines.Add('')
}

if (!$hasItems) {
    $lines.Add('本次发布无新增代码提交。')
    $lines.Add('')
}

if ($prevTag) {
    $lines.Add("**完整变更对比**：https://github.com/$Repository/compare/$prevTag...$Tag")
} else {
    $lines.Add("**完整提交记录**：https://github.com/$Repository/commits/$Tag")
}

$markdown = ($lines -join "`n").TrimEnd() + "`n"
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    Write-Output $markdown
} else {
    $parent = Split-Path -Parent $OutputPath
    if ($parent) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
    $fullOut = if ([IO.Path]::IsPathRooted($OutputPath)) { $OutputPath } else { Join-Path (Get-Location).Path $OutputPath }
    [IO.File]::WriteAllText($fullOut, $markdown, [Text.UTF8Encoding]::new($false))
    Write-Host "更新日志已生成：$fullOut（基准标签：$(if ($prevTag) { $prevTag } else { '首个版本' })，共 $($rawCommits.Count) 条提交）"
}
