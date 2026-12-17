# Publishes self-contained Sesame (single file, no .NET install needed, ReadyToRun for a fast start) and builds the installer.
# Output: artifacts\Sesame-Setup-<version>.exe
param([string]$Version = "", [string]$Iscc = "")
$ErrorActionPreference = "Stop"
# One version for everything: Directory.Build.props, unless one is passed.
if (-not $Version) { $Version = ([xml](Get-Content "$PSScriptRoot\..\Directory.Build.props")).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1 }
$root = Resolve-Path "$PSScriptRoot\.."
$pub = Join-Path $root "artifacts\publish"
if (Test-Path $pub) { Remove-Item -Recurse -Force $pub }
dotnet publish "$root\src\Sesame\Sesame.csproj" -c Release -r win-x64 --self-contained true -m:1 `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishReadyToRun=true `
    -p:DebugType=none -p:SatelliteResourceLanguages=en%3Btr -p:Version=$Version -o $pub
if ($LASTEXITCODE -ne 0) { throw "publish failed" }
if (-not $Iscc) {
    $Iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") |
        Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $Iscc) { throw "Inno Setup 6 not found (winget install JRSoftware.InnoSetup)" }
& $Iscc "/Q" "/DAppVersion=$Version" "/DSourceDir=$pub" "$root\installer\Sesame.iss"
if ($LASTEXITCODE -ne 0) { throw "ISCC failed" }
Get-ChildItem "$root\artifacts\Sesame-Setup-$Version.exe"
