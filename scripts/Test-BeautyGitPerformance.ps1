#Requires -Version 7.2
# Run from a new pwsh process so Git settings and debug switches stay isolated.
[CmdletBinding()]
param(
    [switch]$NativeAot,
    [switch]$KeepBuild
)

$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$work=Join-Path $root '.work'
$run=Join-Path $work ('performance-'+[guid]::NewGuid().ToString('N'))
$out=Join-Path $run '.work/tabwarm22/lab'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$build=Join-Path $run 'build'
$publish=Join-Path $run 'native'
$seed=Join-Path $run 'Seed'
$project=Join-Path $root 'src/BeautyGit'

$environment=@{}
foreach ($name in @('GIT_CONFIG_GLOBAL','GIT_CONFIG_NOSYSTEM','GIT_INDEX_FILE','GIT_DIR','GIT_WORK_TREE','GIT_COMMON_DIR',
    'GIT_OBJECT_DIRECTORY','BEAUTYGIT_SETTINGS','BEAUTYGIT_CAPTURE','BEAUTYGIT_TEST_WARM_TABS')) {
    $environment[$name]=[Environment]::GetEnvironmentVariable($name)
    [Environment]::SetEnvironmentVariable($name,[NullString]::Value)
}
try {
    if ($NativeAot) {
        # Keep the isolated UI probes in this test binary only.
        dotnet publish $project -c Debug -r win-x64 -p:PublishAot=true -p:Optimize=true -p:DebugType=None --artifacts-path $build -p:NuGetAudit=false --nologo -o $publish
    } else {
        dotnet build $project -c Debug --artifacts-path $build -p:NuGetAudit=false --nologo
    }
    if ($LASTEXITCODE) { throw '性能测试构建失败。' }

    $env:GIT_CONFIG_GLOBAL=Join-Path $run 'local.config'
    $env:GIT_CONFIG_NOSYSTEM='1'
    @('[user]','  name = UI Test','  email = local@example.invalid','[core]','  autocrlf = false') |
        Set-Content -LiteralPath $env:GIT_CONFIG_GLOBAL -Encoding ascii
    git init -q -b main $seed
    if ($LASTEXITCODE) { throw '创建临时仓库失败。' }
    foreach ($i in 1..5) {
        "class Sample { int x = $i; }" | Set-Content -LiteralPath (Join-Path $seed 'Test.cs') -Encoding utf8
        git -C $seed add -- Test.cs
        if ($LASTEXITCODE) { throw '暂存测试文件失败。' }
        git -C $seed commit -q -m "Sample change $i"
        if ($LASTEXITCODE) { throw '创建测试提交失败。' }
    }
    $paths=@(foreach ($i in 1..11) {
        $path=Join-Path $out "Tab$i"
        Copy-Item -LiteralPath $seed -Destination $path -Recurse -Force
        $path
    })
    $env:BEAUTYGIT_CAPTURE=$out
    $env:BEAUTYGIT_SETTINGS=Join-Path $out 'profile.json'
    $env:BEAUTYGIT_TEST_WARM_TABS='performance'
    $session=@{Paths=$paths;Active=$paths[0];Page='history'}
    @{Avatars=$false;DetailAvatars=$false;Recent=$paths;Session=$session;Projects=@(@{Name='Test';Members=$paths})} |
        ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $env:BEAUTYGIT_SETTINGS -Encoding utf8
    New-Item -ItemType File -Path (Join-Path $out 'performance-fixture') | Out-Null
    if ($NativeAot) {
        $app=Start-Process -FilePath (Join-Path $publish 'BeautyGit.exe') -WorkingDirectory $run -WindowStyle Hidden -PassThru
    } else {
        $dll=Join-Path $build 'bin/BeautyGit/debug/BeautyGit.dll'
        $app=Start-Process -FilePath dotnet -ArgumentList @('"' + $dll + '"') -WorkingDirectory $run -WindowStyle Hidden -PassThru
    }
    if (!$app.WaitForExit(120000)) { throw "性能测试超时，日志位于 $out" }
    $report=Join-Path $out 'performance.log'
    if (Test-Path -LiteralPath $report) { Get-Content -LiteralPath $report }
    $errorFile=Join-Path $out 'capture-error.txt'
    if (Test-Path -LiteralPath $errorFile) { throw (Get-Content -LiteralPath $errorFile -Raw) }
    if ($app.ExitCode -or !(Test-Path -LiteralPath $report) -or !(Test-Path -LiteralPath (Join-Path $out 'compact.png'))) {
        throw "性能测试未完成，日志位于 $out"
    }
    Write-Host "性能测试通过，日志与截图位于 $out"
}
finally {
    foreach ($name in $environment.Keys) { [Environment]::SetEnvironmentVariable($name,($environment[$name] ?? [NullString]::Value)) }
    if (!$KeepBuild -and (Test-Path -LiteralPath $run) -and (Resolve-Path -LiteralPath $run).Path -eq $run -and
        $run.StartsWith($work + '\performance-', [StringComparison]::OrdinalIgnoreCase)) {
        foreach ($tempDir in @($build, $publish, $seed)) {
            if (Test-Path -LiteralPath $tempDir) {
                Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
            }
        }
    }
}
