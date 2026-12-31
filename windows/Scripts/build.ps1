# SoriAmp Windows 판 만들기. 사용법: powershell -ExecutionPolicy Bypass -File Scripts\build.ps1 [-Version 0.1.0] [-Zip] [-SkipTests]
# 결과: build\말랑말랑 SoriAmp\mallang-soriamp.exe 와 Fonts 폴더. -Zip 을 주면 build\mallang-soriamp-Windows-<버전>.zip 과 .sha256 도 만듦
# .NET Framework 4.8(Windows 10·11에 기본 포함)을 쓰므로 런타임을 따로 넣지 않아 실행 파일이 작음
param(
    [string]$Version = "0.1.0",
    [switch]$Zip,
    [switch]$SkipTests
)
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot          # windows 폴더
$Repo = Split-Path -Parent $Root                  # 저장소 맨 위
$Build = Join-Path $Root "build"
$Out = Join-Path $Build "말랑말랑 SoriAmp"

# 최신 C# 컴파일러(Roslyn): Visual Studio 또는 Build Tools에 들어 있음
function Find-Csc {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere) {
        $found = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\Roslyn\csc.exe" | Select-Object -First 1
        if ($found) { return $found }
    }
    $cmd = Get-Command csc.exe -ErrorAction SilentlyContinue
    if ($cmd -and $cmd.Source -notmatch "Microsoft.NET\\Framework") { return $cmd.Source }
    throw "C# compiler (Roslyn csc.exe) not found. Install 'Visual Studio Build Tools' (winget install Microsoft.VisualStudio.2022.BuildTools)."
}

$csc = Find-Csc
$fw = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319"
$winmd = Join-Path $env:WINDIR "System32\WinMetadata"
$common = @("-nologo", "-preferreduilang:en-US", "-langversion:latest", "-nowarn:1591,1587,649", "-optimize+", "-deterministic")

function Invoke-Csc([string[]]$csArgs) {
    & $csc @common @csArgs
    if ($LASTEXITCODE -ne 0) { throw "compile failed" }
}

[void][IO.Directory]::CreateDirectory($Build)
$core = Get-ChildItem -LiteralPath (Join-Path $Root "src\Core") -Recurse -Filter *.cs | ForEach-Object FullName
$app = Get-ChildItem -LiteralPath (Join-Path $Root "src\App") -Recurse -Filter *.cs | ForEach-Object FullName

# 1. 테스트
if (-not $SkipTests) {
    $tests = Join-Path $Build "tests.exe"
    $testFiles = @(Get-ChildItem -LiteralPath (Join-Path $Root "tests") -Filter *.cs | ForEach-Object FullName)
    Invoke-Csc (@("-target:exe", "-out:$tests", "-r:System.Drawing.dll") + $core + $testFiles)
    & $tests
    if ($LASTEXITCODE -ne 0) { throw "tests failed" }
}

# 2. 버전 정보와 아이콘
$parts = ($Version -split "[^0-9]+" | Where-Object { $_ -ne "" } | Select-Object -First 3)
while ($parts.Count -lt 3) { $parts += "0" }
$numeric = ($parts -join ".") + ".0"
$versionFile = Join-Path $Build "Version.cs"
@"
using System.Reflection;
[assembly: AssemblyTitle("말랑말랑 SoriAmp")]
[assembly: AssemblyProduct("말랑말랑 SoriAmp")]
[assembly: AssemblyDescription("mallang-soriamp music player")]
[assembly: AssemblyCopyright("MIT License")]
[assembly: AssemblyVersion("$numeric")]
[assembly: AssemblyFileVersion("$numeric")]
[assembly: AssemblyInformationalVersion("$Version")]
"@ | Set-Content -Encoding UTF8 -LiteralPath $versionFile

$iconTool = Join-Path $Build "make-icon.exe"
$icon = Join-Path $Build "SoriAmp.ico"
Invoke-Csc @("-target:exe", "-out:$iconTool", "-r:System.Drawing.dll", (Join-Path $PSScriptRoot "make-icon.cs"))
& $iconTool $icon
if ($LASTEXITCODE -ne 0) { throw "icon failed" }

# 3. 앱
if (Test-Path -LiteralPath $Out) { Remove-Item -LiteralPath $Out -Recurse -Force }
[void][IO.Directory]::CreateDirectory($Out)
$refs = @(
    "System.Web.Extensions.dll", "System.IO.Compression.dll", "System.IO.Compression.FileSystem.dll", "System.Windows.Forms.dll",
    "System.Drawing.dll", "System.Runtime.InteropServices.RuntimeInformation.dll", "System.Runtime.dll",
    "System.Runtime.InteropServices.WindowsRuntime.dll", "Microsoft.VisualBasic.dll"
) | ForEach-Object { "-r:" + (Join-Path $fw $_) }
$refs += @("Windows.Media.winmd", "Windows.Foundation.winmd", "Windows.Storage.winmd") | ForEach-Object { "-r:" + (Join-Path $winmd $_) }
# 어셈블리 이름은 출력 파일 이름을 따름: 업데이터가 이 이름(SoriAmp)을 비교하므로 SoriAmp.exe로 만든 뒤 다른 이름으로 복사함
# 업데이터가 압축 안에서 0.4.1까지는 SoriAmp.exe를, 0.5.6까지는 Hossam SoriAmp.exe를 찾으므로 그 이름도 남김(켜지면 $exe로 넘김)
$legacy = Join-Path $Out "SoriAmp.exe"
$exe = Join-Path $Out "mallang-soriamp.exe"
$manifest = Join-Path $PSScriptRoot "app.manifest"
Invoke-Csc (@("-target:winexe", "-out:$legacy", "-win32icon:$icon", "-win32manifest:$manifest") + $refs + $core + $app + $versionFile)
Copy-Item -LiteralPath $legacy -Destination $exe
Copy-Item -LiteralPath $legacy -Destination (Join-Path $Out "Hossam SoriAmp.exe")

# 글꼴은 Mac 판과 함께 쓰려고 저장소 맨 위 Resources/Fonts에 둠
Copy-Item -LiteralPath (Join-Path $Repo "Resources\Fonts") -Destination (Join-Path $Out "Fonts") -Recurse
Copy-Item -LiteralPath (Join-Path $Repo "LICENSE") -Destination $Out -ErrorAction SilentlyContinue

$size = [math]::Round((Get-Item -LiteralPath $exe).Length / 1KB)
Write-Host "built $exe ($size KB)"

# 4. 배포 압축과 체크섬(자동 업데이트가 이 두 파일을 씀)
if ($Zip) {
    $zipName = "mallang-soriamp-Windows-$Version.zip"
    $zipPath = Join-Path $Build $zipName
    if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory($Out, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $true)
    $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $zipPath).Hash.ToLowerInvariant()
    [System.IO.File]::WriteAllText("$zipPath.sha256", "$hash  $zipName`n")
    # 0.5.6까지의 자동 업데이트는 이 이름의 파일을 받음. 내용은 같음
    $legacyZip = "Hossam-SoriAmp-Windows-$Version.zip"
    Copy-Item -LiteralPath $zipPath -Destination (Join-Path $Build $legacyZip) -Force
    [System.IO.File]::WriteAllText((Join-Path $Build "$legacyZip.sha256"), "$hash  $legacyZip`n")
    Write-Host "packed $zipPath"
    Write-Host "$hash  $zipName"
}
