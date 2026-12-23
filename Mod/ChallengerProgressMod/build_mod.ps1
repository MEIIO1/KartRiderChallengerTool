$ErrorActionPreference = "Stop"
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$outDir = Join-Path $dir "dist"
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir | Out-Null }

$cscDll = Get-ChildItem "C:\Program Files\dotnet\sdk" -Directory |
    Sort-Object Name -Descending |
    ForEach-Object { Join-Path $_.FullName "Roslyn\bincore\csc.dll" } |
    Where-Object { Test-Path $_ } |
    Select-Object -First 1

$refDir = Get-ChildItem "C:\Program Files\dotnet\packs\Microsoft.NETCore.App.Ref" -Directory |
    Sort-Object Name -Descending |
    ForEach-Object { Join-Path $_.FullName "ref\net8.0" } |
    Where-Object { Test-Path $_ } |
    Select-Object -First 1

if (-not $cscDll -or -not $refDir) { throw "Missing .NET 8 SDK or ref pack." }

$coreRefs = Get-ChildItem $refDir -Filter "*.dll" | ForEach-Object { "/r:`"$($_.FullName)`"" }

# 1. Build reference stub Launcher.dll
$stubDll = Join-Path $outDir "Launcher.dll"
$rsp1 = Join-Path $outDir "stub.rsp"
$lines1 = @("/target:library", "/optimize+", "/langversion:latest", "/utf8output", "/out:`"$stubDll`"") + $coreRefs + @("`"$(Join-Path $dir 'LauncherStub.cs')`"")
[System.IO.File]::WriteAllLines($rsp1, $lines1, [System.Text.Encoding]::UTF8)
& dotnet $cscDll "@$rsp1"
if ($LASTEXITCODE -ne 0) { throw "LauncherStub build failed" }

# 2. Build ChallengerProgressMod.dll referencing Launcher.dll
$modDll = Join-Path $outDir "ChallengerProgressMod.dll"
$rsp2 = Join-Path $outDir "mod.rsp"
$lines2 = @("/target:library", "/optimize+", "/langversion:latest", "/utf8output", "/out:`"$modDll`"", "/r:`"$stubDll`"") + $coreRefs + @("`"$(Join-Path $dir 'ChallengerProgressMod.cs')`"")
[System.IO.File]::WriteAllLines($rsp2, $lines2, [System.Text.Encoding]::UTF8)
& dotnet $cscDll "@$rsp2"
if ($LASTEXITCODE -ne 0) { throw "ChallengerProgressMod build failed" }

Remove-Item $rsp1, $rsp2, $stubDll -Force -ErrorAction SilentlyContinue
$fi = Get-Item $modDll
Write-Host "Mod built: $($fi.FullName) ($([Math]::Round($fi.Length / 1KB, 1)) KB)"
