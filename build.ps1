param(
    [string]$OutDir = "dist"
)

$ErrorActionPreference = "Stop"
$projDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$fx = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"

# Locate Roslyn csc.dll from installed .NET SDK (supports modern C# syntax targeting .NET Framework 4.8)
$cscDll = Get-ChildItem "C:\Program Files\dotnet\sdk" -Directory -ErrorAction SilentlyContinue |
    Sort-Object Name -Descending |
    ForEach-Object { Join-Path $_.FullName "Roslyn\bincore\csc.dll" } |
    Where-Object { Test-Path $_ } |
    Select-Object -First 1

if (-not $cscDll) {
    throw "未找到 .NET SDK Roslyn 编译器 (csc.dll)，请安装 .NET SDK 或使用 Visual Studio 编译。"
}

$outFull = Join-Path $projDir $OutDir
if (-not (Test-Path $outFull)) { New-Item -ItemType Directory -Path $outFull | Out-Null }
$outExe = Join-Path $outFull "KartRiderChallengerTool.exe"

# 先构建内嵌的 Launcher_V2 真闯关进度插件 (ChallengerProgressMod.dll)
$modScript = Join-Path $projDir "Mod\ChallengerProgressMod\build_mod.ps1"
$modDll = Join-Path $projDir "Mod\ChallengerProgressMod\dist\ChallengerProgressMod.dll"
if (Test-Path $modScript) {
    & powershell -ExecutionPolicy Bypass -File $modScript
    if ($LASTEXITCODE -ne 0) { throw "ChallengerProgressMod 编译失败" }
}

$sources = Get-ChildItem -Path $projDir -Recurse -Filter "*.cs" |
    Where-Object { $_.FullName -notmatch "\\(obj|bin|dist|tests|Mod)\\" } |
    ForEach-Object { $_.FullName }

$rspPath = Join-Path $outFull "build.rsp"
$lines = @(
    "/target:winexe",
    "/platform:x64",
    "/optimize+",
    "/langversion:latest",
    "/utf8output",
    "/win32manifest:`"$(Join-Path $projDir 'app.manifest')`"",
    "/out:`"$outExe`"",
    "/nostdlib+",
    "/r:`"$fx\mscorlib.dll`"",
    "/r:`"$fx\System.dll`"",
    "/r:`"$fx\System.Core.dll`"",
    "/r:`"$fx\System.Drawing.dll`"",
    "/r:`"$fx\System.Windows.Forms.dll`"",
    "/r:`"$fx\System.Xml.dll`"",
    "/r:`"$fx\System.Xml.Linq.dll`"",
    "/r:`"$fx\System.Web.Extensions.dll`"",
    "/r:`"$fx\System.Runtime.Serialization.dll`"",
    "/r:`"$fx\System.IO.Compression.dll`"",
    "/r:`"$fx\System.IO.Compression.FileSystem.dll`""
)
if (Test-Path $modDll) {
    $lines += "/resource:`"$modDll`",KartRiderChallengerTool.ChallengerProgressMod.dll"
}
foreach ($s in $sources) {
    $lines += "`"$s`""
}

[System.IO.File]::WriteAllLines($rspPath, $lines, [System.Text.Encoding]::UTF8)

Write-Host "Building $outExe with Roslyn ($cscDll)..."
& dotnet $cscDll "@$rspPath"
if ($LASTEXITCODE -ne 0) {
    throw "编译失败 (ExitCode=$LASTEXITCODE)"
}
Remove-Item $rspPath -Force -ErrorAction SilentlyContinue
$fi = Get-Item $outExe
Write-Host "Build succeeded: $($fi.FullName) ($([Math]::Round($fi.Length / 1KB, 1)) KB)"
