[CmdletBinding()]
param(
    [string]$Version,
    [switch]$NewVersion,
    [switch]$PushTag,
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

function Get-LatestReleaseTag {
    param([switch]$MergedOnly)

    $tagArgs = @('tag', '--list', 'v[0-9]*')
    if ($MergedOnly) { $tagArgs += @('--merged', 'HEAD') }
    $tags = Invoke-Step git $tagArgs | Where-Object {
        $_ -match '^v\d+\.\d+\.\d+(?:\.\d+)?(?:-[0-9A-Za-z.-]+)?$'
    }

    $tags | Sort-Object {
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
}

function Get-NextReleaseVersion {
    param([string]$LatestTag)

    if (-not $LatestTag) { return '0.1.0' }
    $null = $LatestTag -match '^v(?<maj>\d+)\.(?<min>\d+)\.(?<pat>\d+)(?:\.(?<rev>\d+))?(?:-(?<pre>.+))?$'
    $maj = [int]$Matches['maj']
    $min = [int]$Matches['min']
    $pat = [int]$Matches['pat']

    if ($Matches['rev']) {
        $rev = [int]$Matches['rev'] + 1
        return "$maj.$min.$pat.$rev"
    }
    if ($Matches['pre']) { return "$maj.$min.$pat" }
    return "$maj.$min.$($pat + 1)"
}

function Publish-ReleaseTag {
    param([string]$Name)

    Write-Host "推送标签 $Name 到 origin..." -ForegroundColor Cyan
    # Limit the push to this tag even when push.followTags is enabled.
    $ref = "refs/tags/$Name"
    $pushArgs = @('push', '--no-follow-tags', 'origin', "${ref}:$ref")
    try {
        Invoke-Step git $pushArgs
    } catch {
        throw "$($_.Exception.Message)。本地标签 $Name 已保留。排查后可单独重试：git $($pushArgs -join ' ')"
    }
    Write-Host "标签 $Name 已与 origin 同步。可在 GitHub Actions 查看 Release MSI 工作流进度。" -ForegroundColor Green
}

$failed = $false
Push-Location -LiteralPath $root
try {
    if (-not (Test-Path -LiteralPath '.git') -or -not (Test-Path -LiteralPath 'BeautyGit.slnx')) {
        throw '请在 BeautyGit 仓库根目录运行此脚本。'
    }
    if ($SkipTag -and $PushTag) {
        throw '-SkipTag 与 -PushTag 不能同时使用。'
    }
    $pushOnly = $PushTag -and -not $NewVersion
    $tools = @('git')
    if (-not ($pushOnly -or $DryRun)) { $tools += @('dotnet', 'wix', 'pwsh') }
    foreach ($tool in $tools) {
        if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) {
            throw "未找到必需工具：$tool，请确认已安装并加入 PATH。"
        }
    }

    $latestTag = $null
    if ([string]::IsNullOrWhiteSpace($Version)) {
        # Rebuild the current branch by default. A new version must avoid tags on other branches too.
        $latestTag = Get-LatestReleaseTag -MergedOnly:(-not $NewVersion)
        $releaseVersion = if ($NewVersion) {
            Get-NextReleaseVersion $latestTag
        } elseif ($latestTag) {
            $latestTag.Substring(1)
        } elseif ($pushOnly) {
            throw '当前提交历史中没有可推送的本地版本标签。'
        } else {
            '0.0.0'
        }
    } else {
        $releaseVersion = $Version.Trim() -creplace '^v', ''
    }
    if ($releaseVersion -notmatch '^(?<num>\d+\.\d+\.\d+(?:\.\d+)?)(?:-[0-9A-Za-z.-]+)?$') {
        throw "版本号格式无效：$Version（示例：0.20.3、v0.20.3 或 v0.21.0-rc.1）"
    }
    $msiVersion = $Matches['num']
    $tagName = "v$releaseVersion"
    $createTag = $NewVersion -and -not $SkipTag
    $tagRef = "refs/tags/$tagName"

    if ($pushOnly) {
        if (-not (Invoke-Step git @('tag', '--list', $tagName))) {
            throw "本地标签 $tagName 不存在。请检查 -Version，或用 -NewVersion 创建新版本。"
        }
        $targetCommit = Invoke-Step git @('rev-parse', '--verify', "${tagRef}^{commit}")
        Write-Host "仅推送已有标签 $tagName 到 origin，不重新打包。目标提交 $targetCommit"
        if ($DryRun) {
            Write-Host '[DryRun] 仅预览，不连接远程。' -ForegroundColor Yellow
        } else {
            Publish-ReleaseTag $tagName
        }
        return
    }

    if ($createTag) {
        $targetCommit = Invoke-Step git @('rev-parse', '--verify', 'HEAD')
        if (Invoke-Step git @('tag', '--list', $tagName)) {
            throw "本地标签 $tagName 已存在。可用 -PushTag -Version $tagName 单独推送，或去掉 -NewVersion 和 -PushTag 重新打包。"
        }

        $dirty = @(Invoke-Step git @('status', '--porcelain'))
        if ($dirty.Count -gt 0) {
            Write-Warning "工作区有 $($dirty.Count) 项未提交改动。本地打包使用工作区代码，标签 $tagName 只包含已提交的内容。"
        }
    }

    $msiPath = Join-Path $artifacts "BeautyGit-$releaseVersion-win-x64.msi"
    $zipPath = Join-Path $artifacts "BeautyGit-$releaseVersion-win-x64.zip"
    $sumsPath = Join-Path $artifacts "BeautyGit-$releaseVersion-SHA256SUMS.txt"

    Write-Host ''
    Write-Host '=== BeautyGit 打包与发布 ===' -ForegroundColor Cyan
    if ($latestTag) {
        Write-Host "基准版本标签：$latestTag"
    }
    Write-Host "本次打包版本：$releaseVersion"
    if ($PushTag) {
        Write-Host "标签计划：    创建 $tagName 并推送到 origin，触发 GitHub Release 工作流"
    } elseif ($createTag) {
        Write-Host "标签计划：    仅在本地创建 $tagName，不推送"
    } else {
        Write-Host '标签计划：    仅打包，不创建或推送标签'
        if (-not $NewVersion -and -not $SkipTag) {
            Write-Host '              加 -NewVersion 创建本地版本，加 -NewVersion -PushTag 同时发布到远程。'
        }
    }
    Write-Host "输出目录：    $artifacts"
    Write-Host ''

    if ($DryRun) {
        Write-Host '[DryRun] 仅预览，不构建、不创建标签、不连接远程。' -ForegroundColor Yellow
        Write-Host "  - MSI:    $msiPath"
        Write-Host "  - ZIP:    $zipPath"
        Write-Host "  - SHA256: $sumsPath"
        if ($createTag) {
            Write-Host "  - Tag:    $tagName -> $targetCommit"
        }
        return
    }

    if ($PushTag) {
        Write-Host "检查 origin 上的标签 $tagName..." -ForegroundColor Cyan
        if (Invoke-Step git @('ls-remote', '--refs', '--tags', 'origin', $tagRef)) {
            throw "origin 已有标签 $tagName。请先执行 git fetch origin --tags 同步标签或用 -Version 指定新版本。"
        }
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

    if ($createTag) {
        Write-Host "[4/4] 创建本地 Git 标签 $tagName..." -ForegroundColor Cyan
        Invoke-Step git @('tag', $tagName, $targetCommit)
        if ($PushTag) { Publish-ReleaseTag $tagName }
    } else {
        Write-Host '[4/4] 仅本地打包，未创建或推送 Git 标签。' -ForegroundColor Cyan
    }

    Write-Host ''
    Write-Host '=== 打包完成 ===' -ForegroundColor Green
    Write-Host ("MSI：   {0} ({1:N2} MB)" -f $msiFile.FullName, ($msiFile.Length / 1MB))
    Write-Host ("ZIP：   {0} ({1:N2} MB)" -f $zipFile.FullName, ($zipFile.Length / 1MB))
    Write-Host "SHA256：$sumsPath"
    Write-Host "  $msiHash  $($msiFile.Name)"
    Write-Host "  $zipHash  $($zipFile.Name)"
    if ($createTag -and -not $PushTag) {
        Write-Host "标签：  $tagName 仅在本地创建。稍后可用 -PushTag -Version $tagName 单独推送。"
    }

    if (-not $NoExplorer) {
        try {
            Start-Process -FilePath 'explorer.exe' -ArgumentList "/select,`"$($msiFile.FullName)`""
        } catch {
            Write-Warning "未能打开资源管理器，请直接前往 $artifacts 查看打包文件。"
        }
    }
} catch {
    $failed = $true
    Write-Host ''
    Write-Host "发布失败：$($_.Exception.Message)" -ForegroundColor Red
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
