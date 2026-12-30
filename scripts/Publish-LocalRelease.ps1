[CmdletBinding()]
param(
    [string]$Version,
    [switch]$SkipTag,
    [switch]$NoExplorer,
    [switch]$NoPause,
    [switch]$DryRun
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$artifacts = Join-Path $root 'artifacts'
$work = Join-Path $root '.work'
$run = Join-Path $work ('local-release-' + [guid]::NewGuid().ToString('N'))

function Invoke-Step {
    param(
        [string]$Command,
        [string[]]$Arguments
    )
    & $Command @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$Command $($Arguments[0]) 执行失败，退出码 $LASTEXITCODE"
    }
}

function Get-Sha256Hex {
    param([string]$Path)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $stream = [System.IO.File]::OpenRead($Path)
        try {
            $bytes = $sha.ComputeHash($stream)
            return ([System.BitConverter]::ToString($bytes) -replace '-', '').ToLowerInvariant()
        } finally {
            $stream.Dispose()
        }
    } finally {
        $sha.Dispose()
    }
}

function Resolve-NextVersion {
    param([string]$ExplicitVersion)

    if (-not [string]::IsNullOrWhiteSpace($ExplicitVersion)) {
        $ver = $ExplicitVersion.Trim()
        if ($ver.StartsWith('v')) { $ver = $ver.Substring(1) }
        if ($ver -notmatch '^(?<num>\d+\.\d+\.\d+(?:\.\d+)?)(?<pre>-[0-9A-Za-z.-]+)?$') {
            throw "版本号格式无效：$ExplicitVersion（示例：0.20.3、v0.20.3 或 v0.21.0-rc.1）"
        }
        return [PSCustomObject]@{
            LatestTag      = $null
            ReleaseVersion = $ver
            MsiVersion     = $Matches['num']
            TagName        = "v$ver"
        }
    }

    $tags = @(& git tag --list 'v[0-9]*' 2>$null) | Where-Object {
        $_ -match '^v\d+\.\d+\.\d+(?:\.\d+)?(?:-[0-9A-Za-z.-]+)?$'
    }

    $latest = $tags | Sort-Object {
        $null = $_ -match '^v(?<maj>\d+)\.(?<min>\d+)\.(?<pat>\d+)(?:\.(?<rev>\d+))?(?:-(?<pre>.+))?$'
        [tuple]::Create(
            [int]$Matches['maj'],
            [int]$Matches['min'],
            [int]$Matches['pat'],
            $(if ($Matches['rev']) { [int]$Matches['rev'] } else { 0 }),
            $(if ($Matches['pre']) { 0 } else { 1 }),
            $(if ($Matches['pre']) { $Matches['pre'] } else { '' })
        )
    } -Descending | Select-Object -First 1

    if (-not $latest) {
        return [PSCustomObject]@{
            LatestTag      = '(无)'
            ReleaseVersion = '0.1.0'
            MsiVersion     = '0.1.0'
            TagName        = 'v0.1.0'
        }
    }

    $latest = $latest.Trim()
    $null = $latest -match '^v(?<maj>\d+)\.(?<min>\d+)\.(?<pat>\d+)(?:\.(?<rev>\d+))?(?:-(?<pre>.+))?$'
    $maj = [int]$Matches['maj']
    $min = [int]$Matches['min']
    $pat = [int]$Matches['pat']

    if ($Matches['rev']) {
        $rev = [int]$Matches['rev'] + 1
        $next = "$maj.$min.$pat.$rev"
    } elseif ($Matches['pre']) {
        $next = "$maj.$min.$pat"
    } else {
        $pat = $pat + 1
        $next = "$maj.$min.$pat"
    }

    return [PSCustomObject]@{
        LatestTag      = $latest
        ReleaseVersion = $next
        MsiVersion     = $next
        TagName        = "v$next"
    }
}

$failed = $false
Push-Location -LiteralPath $root
try {
    if (-not (Test-Path -LiteralPath '.git') -or -not (Test-Path -LiteralPath 'BeautyGit.slnx')) {
        throw '请在 BeautyGit 仓库根目录运行此脚本。'
    }
    foreach ($tool in @('git', 'dotnet', 'wix', 'pwsh')) {
        if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) {
            throw "未找到必需工具：$tool，请确认已安装并加入 PATH。"
        }
    }

    $verInfo = Resolve-NextVersion -ExplicitVersion $Version
    $releaseVersion = $verInfo.ReleaseVersion
    $msiVersion = $verInfo.MsiVersion
    $tagName = $verInfo.TagName

    if (-not $SkipTag) {
        $existing = @(& git tag --list $tagName 2>$null)
        if ($existing.Count -gt 0) {
            throw "本地标签 $tagName 已存在。如需指定其他版本号，请传入 -Version，或加 -SkipTag 仅重新打包。"
        }
    }

    $dirty = @(& git status --porcelain 2>$null)
    if ($dirty.Count -gt 0) {
        Write-Warning "当前工作区有 $($dirty.Count) 项未提交改动：本地安装包将包含当前工作区代码，而标签 $tagName 会打在当前 HEAD。"
    }

    $msiPath = Join-Path $artifacts "BeautyGit-$releaseVersion-win-x64.msi"
    $zipPath = Join-Path $artifacts "BeautyGit-$releaseVersion-win-x64.zip"
    $sumsPath = Join-Path $artifacts "BeautyGit-$releaseVersion-SHA256SUMS.txt"

    Write-Host ''
    Write-Host '=== BeautyGit 本地发版 ===' -ForegroundColor Cyan
    if ($verInfo.LatestTag) {
        Write-Host "当前最新标签：$($verInfo.LatestTag)"
    }
    Write-Host "本次发布版本：$releaseVersion（标签：$tagName，仅本地不推送远程）"
    Write-Host "输出目录：    $artifacts"
    Write-Host ''

    if ($DryRun) {
        Write-Host '[DryRun] 预览模式，未执行构建与打标签：' -ForegroundColor Yellow
        Write-Host "  - MSI:    $msiPath"
        Write-Host "  - ZIP:    $zipPath"
        Write-Host "  - SHA256: $sumsPath"
        if (-not $SkipTag) {
            Write-Host "  - Tag:    $tagName -> $(& git rev-parse --short HEAD)"
        }
        return
    }

    New-Item -ItemType Directory -Path $artifacts -Force | Out-Null
    $publishDir = Join-Path $run 'publish'
    $buildDir = Join-Path $run 'build'

    Write-Host '[1/4] 发布 Windows x64 Native AOT 单文件程序...' -ForegroundColor Cyan
    Invoke-Step dotnet @(
        'publish', (Join-Path $root 'src\BeautyGit'),
        '-c', 'Release',
        '-r', 'win-x64',
        '-p:PublishAot=true',
        '-p:DebugType=None',
        '-p:NuGetAudit=false',
        '-p:IncludeSourceRevisionInInformationalVersion=false',
        "-p:Version=$releaseVersion",
        "-p:FileVersion=$msiVersion",
        "-p:AssemblyVersion=$msiVersion",
        '--artifacts-path', $buildDir,
        '-o', $publishDir
    )

    $extra = @(Get-ChildItem -LiteralPath $publishDir -File -Recurse | Where-Object { $_.Name -ne 'BeautyGit.exe' -and $_.Extension -ne '.pdb' })
    if ($extra.Count -gt 0) {
        throw "Native AOT 发布包含额外运行文件：$($extra.Name -join ', ')"
    }
    $exePath = (Resolve-Path -LiteralPath (Join-Path $publishDir 'BeautyGit.exe')).Path

    Write-Host '[2/4] 打包 MSI 安装包...' -ForegroundColor Cyan
    Invoke-Step pwsh @(
        '-NoProfile',
        '-File', (Join-Path $root 'scripts\Build-BeautyGitMsi.ps1'),
        '-Version', $releaseVersion,
        '-BinaryPath', $exePath,
        '-OutputPath', $msiPath
    )

    Write-Host '[3/4] 打包便携版 ZIP 并生成 SHA256 校验文件...' -ForegroundColor Cyan
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    if (Test-Path -LiteralPath $zipPath) {
        Remove-Item -LiteralPath $zipPath -Force
    }
    $zip = [System.IO.Compression.ZipFile]::Open($zipPath, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $exePath, 'BeautyGit.exe', [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    } finally {
        $zip.Dispose()
    }

    $msiFile = Get-Item -LiteralPath $msiPath
    $zipFile = Get-Item -LiteralPath $zipPath
    $msiHash = Get-Sha256Hex -Path $msiFile.FullName
    $zipHash = Get-Sha256Hex -Path $zipFile.FullName
    $sumLines = @(
        "$msiHash  $($msiFile.Name)"
        "$zipHash  $($zipFile.Name)"
    )
    [System.IO.File]::WriteAllLines($sumsPath, $sumLines, (New-Object System.Text.UTF8Encoding($false)))

    if (-not $SkipTag) {
        Write-Host "[4/4] 创建本地 Git 标签 $tagName..." -ForegroundColor Cyan
        Invoke-Step git @('tag', $tagName)
    } else {
        Write-Host '[4/4] 已跳过创建 Git 标签（-SkipTag）。' -ForegroundColor Yellow
    }

    Write-Host ''
    Write-Host '=== 本地发布完成 ===' -ForegroundColor Green
    Write-Host ("MSI：   {0} ({1:N2} MB)" -f $msiFile.FullName, ($msiFile.Length / 1MB))
    Write-Host ("ZIP：   {0} ({1:N2} MB)" -f $zipFile.FullName, ($zipFile.Length / 1MB))
    Write-Host "SHA256：$sumsPath"
    Write-Host "  $msiHash  $($msiFile.Name)"
    Write-Host "  $zipHash  $($zipFile.Name)"
    if (-not $SkipTag) {
        Write-Host "标签：  $tagName（仅本地，未推送；如需触发 GitHub Release 可执行：git push origin $tagName）"
    }

    if (-not $NoExplorer) {
        Start-Process -FilePath 'explorer.exe' -ArgumentList "/select,`"$($msiFile.FullName)`""
    }
} catch {
    $failed = $true
    Write-Host ''
    Write-Host "本地发布失败：$($_.Exception.Message)" -ForegroundColor Red
} finally {
    Pop-Location
    if ((Test-Path -LiteralPath $run) -and
        (Resolve-Path -LiteralPath $run).Path -eq $run -and
        $run.StartsWith($work + '\local-release-', [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -LiteralPath $run -Recurse -Force -ErrorAction SilentlyContinue
    }
    if (-not $NoPause -and -not [Console]::IsInputRedirected) {
        Write-Host ''
        $null = Read-Host '按回车键关闭窗口'
    }
}

if ($failed) {
    exit 1
}
