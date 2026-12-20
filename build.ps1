param(
    [string]$Sdk = "$PSScriptRoot\work\yx-sdk",
    [string]$Refs = "$PSScriptRoot\refs",
    [string]$Dotnet = "dotnet",
    [switch]$TestOnly
)
$ErrorActionPreference = 'Stop'
$Sdk = (Resolve-Path -LiteralPath $Sdk).Path
# The Core lifecycle/config/input API is 1.0.0. Manager 1.0.6 resolves
# against 1.0.1 even when it ships the same Core DLL as the 1.0.2 SDK.
$manifest = Get-Content -Raw -Encoding utf8 "$PSScriptRoot\manifest.json" | ConvertFrom-Json
if ($manifest.sdkVersion -ne '>=1.0.0 <2.0.0') { throw "Check Core compatibility with manager 1.0.6" }
$base = $PSScriptRoot
$build = Join-Path $base ("work\replay-build-" + [guid]::NewGuid().ToString("N"))
$plugins = Join-Path $PSScriptRoot "plugins"
New-Item -ItemType Directory -Force -Path $build,$plugins | Out-Null
$sdks = & $Dotnet --list-sdks
$item = $sdks | Select-Object -Last 1
if ($item -notmatch '^(\d+\.\d+\.\d+) \[(.+)\]') { throw "Need .NET SDK 8+" }
$version = [version]$Matches[1]
$sdkPath = $Matches[2]
$tfm = $version.Major.ToString()+".0"
$compiler = "$sdkPath\$version\Roslyn\bincore\csc.dll"
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$refDir = Get-ChildItem "$sdkPath\..\packs\Microsoft.NETCore.App.Ref" -Directory -Filter "$tfm.*" |
    Sort-Object { [version]$_.Name } | Select-Object -Last 1
$references = Get-ChildItem "$($refDir.FullName)\ref\net$tfm\*.dll" | ForEach-Object { "/reference:" + $_.FullName }
$net = "$Sdk\sdk\netstandard2.0"
Copy-Item "$net\Yx.ModSdk.Core.dll","$net\Yx.ModSdk.Testing.dll" -Destination $build
$sources = @(Get-ChildItem "$PSScriptRoot\src\*.cs" -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })
$runner = "$build\Runner.dll"
$tests = @(Get-ChildItem "$PSScriptRoot\tests\*.cs" | ForEach-Object { $_.FullName })
& $Dotnet $compiler /nologo /noconfig /nostdlib /langversion:7.3 /target:exe "/out:$runner" @references "/r:$net\Yx.ModSdk.Core.dll" "/r:$net\Yx.ModSdk.Testing.dll" @sources @tests
if ($LASTEXITCODE) { throw "Test compilation failed" }
@{runtimeOptions=@{tfm="net$tfm";framework=@{name="Microsoft.NETCore.App";version="$tfm.0"}}} |
    ConvertTo-Json -Depth 4 | Set-Content -Encoding ascii "$build\Runner.runtimeconfig.json"
$runnerArgs = @("$build\fixtures")
& $Dotnet $runner @runnerArgs
if ($LASTEXITCODE) { throw "Host tests failed" }
if ($TestOnly) { return }
$dll = "$plugins\WenDao.ReplayArchive.dll"
$gameRefs = @('DarkSun.HotUpdate','DarkSun.UI','DarkSun.Utility','wProtobuf','UniRx','UniTask','UnityEngine','UnityEngine.CoreModule','UnityEngine.UI','UnityEngine.UIModule','ILRuntime') |
    ForEach-Object { '/r:' + (Resolve-Path -LiteralPath "$Refs\$_.dll").Path }
& $Dotnet $compiler /nologo /noconfig /nostdlib /langversion:7.3 /target:library /optimize+ /deterministic "/out:$dll" "/r:$framework\mscorlib.dll" "/r:$framework\System.dll" "/r:$framework\System.Core.dll" "/r:$Sdk\sdk\net40\Yx.ModSdk.Core.dll" @gameRefs @sources
if ($LASTEXITCODE) { throw "Mod compilation failed" }
# Build 27467814 strips this method from Path. TestHost uses desktop .NET,
# so the host tests alone cannot detect the missing IL2CPP call.
[void][Reflection.Assembly]::LoadFrom("$Sdk\tools\Mono.Cecil.dll")
$assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($dll)
try {
    foreach ($member in $assembly.MainModule.GetMemberReferences()) {
        if ($member.DeclaringType.FullName -eq 'System.IO.Path' -and $member.Name -eq 'GetRandomFileName') {
            throw "Path.GetRandomFileName is absent from the 1217 player"
        }
    }
} finally { $assembly.Dispose() }
$json = & "$Sdk\tools\yx-patch.exe" check $dll --manifest "$PSScriptRoot\manifest.json" --json
if ($LASTEXITCODE) { throw "Mod validation failed: $json" }
$report = $json | ConvertFrom-Json
if ($report.files.Count -ne 1 -or $report.unreadable.Count -or $report.errors -ne 0) { throw "Invalid mod: $json" }
# The SDK's ilruntime-rules.md explicitly permits the game's own List<int>.
# All other findings, including any other YX014 site, still fail the build.
foreach ($finding in $report.files[0].findings) {
    if ($finding.level -ne 'warning' -or $finding.rule -ne 'YX014' -or
        $finding.member -ne 'WenDao.ModMain::KnownBelowFloor' -or
        !$finding.detail.StartsWith('System.Collections.Generic.List`1<System.Int32> ')) {
        throw "Unexpected mod finding: $json"
    }
    Write-Warning "YX014: YiWenInfo.otherParams is the game's List<int>."
}
& "$Sdk\tools\yx-patch.exe" pack $PSScriptRoot
if ($LASTEXITCODE) { throw "Packaging failed" }
