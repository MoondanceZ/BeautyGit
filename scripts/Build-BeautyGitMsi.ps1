#Requires -Version 7.2
[CmdletBinding()]
param(
    [string]$Version,
    [string]$BinaryPath,
    [string]$OutputPath,
    [switch]$SkipPublish
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$icon = Join-Path $root 'src/BeautyGit/BeautyGit.ico'
$installerDir = Join-Path $root 'installer'
$artifacts = Join-Path $root 'artifacts'
$work = Join-Path $root '.work'
$run = Join-Path $work ('msi-' + [guid]::NewGuid().ToString('N'))

function Invoke-Step {
    param([string]$Command, [string[]]$Arguments)
    & $Command @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Command $($Arguments[0]) 失败，退出码 $LASTEXITCODE" }
}

Push-Location -LiteralPath $root
try {
    if (!$IsWindows) { throw '请在 Windows 上构建 BeautyGit MSI 安装包。' }
    if (!(Get-Command wix -ErrorAction SilentlyContinue)) {
        throw '未找到 WiX 5 CLI（wix），请先安装：dotnet tool install -g wix'
    }

    if ([string]::IsNullOrWhiteSpace($Version)) {
        $tags = @(& git tag --merged HEAD --list 'v[0-9]*' 2>$null) | Where-Object { $_ -match '^v\d+\.\d+\.\d+(?:\.\d+)?(?:-[0-9A-Za-z.-]+)?$' }
        $latest = $tags | Sort-Object {
            $null = $_ -match '^v(?<maj>\d+)\.(?<min>\d+)\.(?<pat>\d+)(?:\.(?<rev>\d+))?(?:-(?<pre>.+))?$'
            [tuple]::Create([int]$Matches['maj'], [int]$Matches['min'], [int]$Matches['pat'], $(if ($Matches['rev']) { [int]$Matches['rev'] } else { 0 }), $(if ($Matches['pre']) { 0 } else { 1 }), $(if ($Matches['pre']) { $Matches['pre'] } else { '' }))
        } -Descending | Select-Object -First 1
        $Version = if ($latest) { $latest.Trim() } else { '0.0.0' }
    }
    $releaseVersion = $Version.Trim()
    if ($releaseVersion.StartsWith('v')) { $releaseVersion = $releaseVersion.Substring(1) }
    if ($releaseVersion -notmatch '^(?<num>\d+\.\d+\.\d+(?:\.\d+)?)(?<pre>-[0-9A-Za-z.-]+)?$') {
        throw "版本号格式无效：$Version（应为 X.Y.Z、vX.Y.Z 或 vX.Y.Z-rc.1）"
    }
    $msiVersion = $Matches['num']

    $exePath = $BinaryPath
    if ([string]::IsNullOrWhiteSpace($exePath)) {
        if ($SkipPublish) {
            $exePath = Join-Path $artifacts 'win-x64/BeautyGit.exe'
        } else {
            $publishDir = Join-Path $run 'publish'
            $buildDir = Join-Path $run 'build'
            Invoke-Step dotnet @(
                'publish', (Join-Path $root 'src/BeautyGit'),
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
            if (Get-ChildItem -LiteralPath $publishDir -File -Recurse | Where-Object { $_.Name -ne 'BeautyGit.exe' -and $_.Extension -ne '.pdb' }) {
                throw 'Native AOT 发布包含额外运行文件，已停止打包 MSI。'
            }
            $exePath = Join-Path $publishDir 'BeautyGit.exe'
        }
    }
    $exePath = (Resolve-Path -LiteralPath $exePath).Path

    if ([string]::IsNullOrWhiteSpace($OutputPath)) {
        New-Item -ItemType Directory -Path $artifacts -Force | Out-Null
        $OutputPath = Join-Path $artifacts "BeautyGit-$releaseVersion-win-x64.msi"
    } else {
        $parent = Split-Path -Parent $OutputPath
        if ($parent) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
    }

    $intermediate = Join-Path $run 'wix'
    New-Item -ItemType Directory -Path $intermediate -Force | Out-Null

    Invoke-Step wix @(
        'build',
        (Join-Path $installerDir 'BeautyGit.wxs'),
        (Join-Path $installerDir 'BeautyGitUI.wxs'),
        '-loc', (Join-Path $installerDir 'zh-CN.wxl'),
        '-arch', 'x64',
        '-culture', 'zh-CN',
        '-ext', 'WixToolset.UI.wixext',
        '-ext', 'WixToolset.Util.wixext',
        '-d', "ProductVersion=$msiVersion",
        '-d', "ExePath=$exePath",
        '-d', "IconPath=$icon",
        '-intermediatefolder', $intermediate,
        '-pdbtype', 'none',
        '-o', $OutputPath
    )

    $msi = Get-Item -LiteralPath $OutputPath
    $hash = (Get-FileHash -LiteralPath $msi.FullName -Algorithm SHA256).Hash
    Write-Host "MSI 已生成：$($msi.FullName)  ($([Math]::Round($msi.Length / 1MB, 2)) MB)  SHA256 $hash"
} finally {
    Pop-Location
    if ((Test-Path -LiteralPath $run) -and (Resolve-Path -LiteralPath $run).Path -eq $run -and
        $run.StartsWith($work + '\msi-', [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -LiteralPath $run -Recurse -Force
    }
}
