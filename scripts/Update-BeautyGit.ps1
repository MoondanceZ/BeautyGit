#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Message,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string[]]$StagedFiles,
    [switch]$PublishWorkspace,
    [switch]$NoLaunch
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$releaseRoot = Join-Path $root 'artifacts'
$live = Join-Path $releaseRoot 'win-x64/BeautyGit.exe'
$work = Join-Path $root '.work'
$run = Join-Path $work ('update-' + [guid]::NewGuid().ToString('N'))
$source = Join-Path $run 'source'
$publish = Join-Path $run 'publish'

function Invoke-BeautyGitCommand {
    param([string]$Command, [string[]]$Arguments)
    & $Command @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Command $($Arguments[0]) 失败，退出码 $LASTEXITCODE" }
}

function Get-BeautyGitVersion {
    $tags = @(& git tag --merged HEAD --list 'v[0-9]*' 2>$null) | Where-Object { $_ -match '^v\d+\.\d+\.\d+(?:\.\d+)?(?:-[0-9A-Za-z.-]+)?$' }
    $raw = $tags | Sort-Object {
        $null = $_ -match '^v(?<maj>\d+)\.(?<min>\d+)\.(?<pat>\d+)(?:\.(?<rev>\d+))?(?:-(?<pre>.+))?$'
        [tuple]::Create([int]$Matches['maj'], [int]$Matches['min'], [int]$Matches['pat'], $(if ($Matches['rev']) { [int]$Matches['rev'] } else { 0 }), $(if ($Matches['pre']) { 0 } else { 1 }), $(if ($Matches['pre']) { $Matches['pre'] } else { '' }))
    } -Descending | Select-Object -First 1
    if ([string]::IsNullOrWhiteSpace($raw)) {
        return [pscustomobject]@{ Release = '0.0.0'; Numeric = '0.0.0' }
    }
    $clean = $raw.Trim().Substring(1)
    $null = $clean -match '^(?<num>\d+\.\d+\.\d+(?:\.\d+)?)(?<pre>-[0-9A-Za-z.-]+)?$'
    return [pscustomobject]@{ Release = $clean; Numeric = $Matches['num'] }
}

function Get-BeautyGitInstance {
    $roots = @($releaseRoot, (Join-Path $root 'src/BeautyGit/bin'))
    foreach ($app in Get-Process -Name BeautyGit -ErrorAction SilentlyContinue) {
        if ($app.HasExited -or !$app.Path -or $app.SessionId -ne [Diagnostics.Process]::GetCurrentProcess().SessionId) { continue }
        foreach ($folder in $roots) {
            if ($app.Path.StartsWith($folder + '\', [StringComparison]::OrdinalIgnoreCase)) {
                $app
                break
            }
        }
    }
}

function Start-BeautyGitWindow {
    $app = Start-Process -FilePath $live -WorkingDirectory $root -WindowStyle Normal -PassThru
    for ($i = 0; $i -lt 100; $i++) {
        Start-Sleep -Milliseconds 200
        $app.Refresh()
        if ($app.HasExited) { throw "BeautyGit 启动失败，退出码 $($app.ExitCode)" }
        if ($app.MainWindowHandle -ne 0 -and $app.Responding) { return $app }
    }
    throw "未能确认 BeautyGit 主窗口就绪，进程 $($app.Id)"
}

Push-Location -LiteralPath $root
try {
    if (!$IsWindows -or !(Test-Path -LiteralPath '.git') -or !(Test-Path -LiteralPath 'BeautyGit.slnx')) {
        throw '请在 Windows 上的 BeautyGit Git 工作区运行此脚本。'
    }
    # Check the explicit list and build the index snapshot, excluding unrelated work in progress.
    $staged = @(Invoke-BeautyGitCommand git @('-c','core.quotepath=false','diff','--cached','--name-only','--no-renames'))
    $approved = @($StagedFiles | ForEach-Object { $_.Replace('\','/') } | Sort-Object -Unique)
    if (!$staged.Count -or (Compare-Object $approved $staged -CaseSensitive)) {
        throw '暂存文件为空或与本次核对的文件不一致，请检查 git diff --cached。'
    }
    Invoke-BeautyGitCommand git @('diff','--cached','--check')
    $tree = Invoke-BeautyGitCommand git @('write-tree')
    $head = Invoke-BeautyGitCommand git @('rev-parse','HEAD')
    New-Item -ItemType Directory -Path $source -Force | Out-Null
    Invoke-BeautyGitCommand git @('checkout-index','--all',('--prefix=' + $source.Replace('\','/') + '/'))
    $verInfo = Get-BeautyGitVersion
    $versionFlags = @("-p:Version=$($verInfo.Release)", "-p:FileVersion=$($verInfo.Numeric)", "-p:AssemblyVersion=$($verInfo.Numeric)")
    $flags = @('-c','Release','--artifacts-path',(Join-Path $run 'build'),'-p:NuGetAudit=false','-p:IncludeSourceRevisionInInformationalVersion=false') + $versionFlags
    Invoke-BeautyGitCommand dotnet (@('build',(Join-Path $source 'BeautyGit.slnx')) + $flags)
    $publishRoot = $source
    if ($PublishWorkspace) {
        Write-Host '发布已验证的本地工作区，提交仍限于核对过的暂存内容。'
        $publishRoot = $root
        $flags = @('-c','Release','--artifacts-path',(Join-Path $run 'integrated'),'-p:NuGetAudit=false','-p:IncludeSourceRevisionInInformationalVersion=false') + $versionFlags
    }
    Invoke-BeautyGitCommand dotnet (@('publish',(Join-Path $publishRoot 'src/BeautyGit')) + $flags + @(
        '-r','win-x64','-p:PublishAot=true','-p:DebugType=None','-o',$publish))
    # Only the executable is installed. Never silently drop a runtime dependency.
    if (Get-ChildItem -LiteralPath $publish -File -Recurse | Where-Object { $_.Name -ne 'BeautyGit.exe' -and $_.Extension -ne '.pdb' }) {
        throw 'Native AOT 发布包含额外运行文件，已停止替换单文件版本。'
    }
    $candidate = Get-Item -LiteralPath (Join-Path $publish 'BeautyGit.exe')
    $version = $candidate.VersionInfo.ProductVersion
    if (!$candidate.Length -or $version -notmatch '^\d+(\.\d+){2,3}(-[\w.-]+)?$') { throw '无法验证发布文件或版本号。' }
    $hash = (Get-FileHash -LiteralPath $candidate.FullName).Hash
    if ($head -ne (Invoke-BeautyGitCommand git @('rev-parse','HEAD')) -or $tree -ne (Invoke-BeautyGitCommand git @('write-tree'))) {
        throw '构建期间提交或暂存区发生变化，请重新核对。'
    }
    Invoke-BeautyGitCommand git @('commit','-m',$Message)
    $commit = Invoke-BeautyGitCommand git @('rev-parse','--short','HEAD')
    if ($tree -ne (Invoke-BeautyGitCommand git @('rev-parse','HEAD^{tree}'))) { throw '提交与构建内容不一致，已保留旧版。' }

    $archive = Join-Path $releaseRoot "BeautyGit-$version-win-x64"
    if ($PublishWorkspace) { $archive = Join-Path $releaseRoot "BeautyGit-$version-workspace-$commit-win-x64" }
    elseif (Test-Path -LiteralPath $archive) { $archive = Join-Path $releaseRoot "BeautyGit-$version-$commit-win-x64" }
    New-Item -ItemType Directory -Path $archive | Out-Null
    Copy-Item -LiteralPath $candidate.FullName -Destination $archive
    if ((Get-FileHash -LiteralPath (Join-Path $archive 'BeautyGit.exe')).Hash -ne $hash) { throw '存档校验失败。' }

    if ($NoLaunch) {
        $archivedExe = Join-Path $archive 'BeautyGit.exe'
        Write-Host "Archive: $archivedExe"
        Write-Host "BeautyGit $version  $commit  (archived, NoLaunch)"
        return
    }

    # Close old previews first so the current client saves its session last.
    $old = @(Get-BeautyGitInstance | Sort-Object { $_.Path -eq $live })
    foreach ($app in $old) {
        try {
            if ($app.HasExited) { continue }
            Write-Host "正常关闭 BeautyGit PID $($app.Id)  $($app.Path)"
            $null = $app.CloseMainWindow()
            if (!$app.WaitForExit(15000)) { throw "进程 $($app.Id) 尚未退出，已停止替换，未强制结束进程。" }
        } finally { $app.Dispose() }
    }
    # The process list can still contain an exiting window or a short-lived preview.
    for ($i = 0; $i -lt 30 -and (Get-BeautyGitInstance); $i++) { Start-Sleep -Milliseconds 200 }
    $remaining = @(Get-BeautyGitInstance)
    if ($remaining.Count) { throw "仍有 BeautyGit 实例正在运行，已停止替换。PID $($remaining.Id -join ', ')" }
    $backup = Join-Path $work "BeautyGit-before-$commit.bak"
    New-Item -ItemType Directory -Path (Split-Path -Parent $live) -Force | Out-Null
    if (Test-Path -LiteralPath $live) {
        [IO.File]::Replace($candidate.FullName, $live, $backup)
    } else {
        Copy-Item -LiteralPath $candidate.FullName -Destination $live
    }
    try {
        if ((Get-FileHash -LiteralPath $live).Hash -ne $hash) { throw '启动入口校验失败。' }
        $started = Start-BeautyGitWindow
        Write-Host "BeautyGit $version  $commit  PID $($started.Id)  $live"
    } catch {
        if ((Test-Path -LiteralPath $backup) -and !(Get-BeautyGitInstance)) {
            Copy-Item -LiteralPath $backup -Destination $live -Force
            $null = Start-BeautyGitWindow
            Write-Warning '已恢复并启动之前的版本。'
        }
        throw
    }
} finally {
    Pop-Location
    if ((Test-Path -LiteralPath $run) -and (Resolve-Path -LiteralPath $run).Path -eq $run -and
        $run.StartsWith($work + '\update-', [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -LiteralPath $run -Recurse -Force
    }
    if (Test-Path -LiteralPath $work) {
        Get-ChildItem -LiteralPath $work -Filter 'BeautyGit-before-*.bak' -File -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime -Descending |
            Select-Object -Skip 2 |
            Remove-Item -Force -ErrorAction SilentlyContinue
    }
}
