# Builds the self-contained app, the portable ZIP and (if Inno Setup 6 is present) the installer.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$publish = Join-Path $root 'publish\SonosWindowsBridge-win-x64'
$release = Join-Path $root 'release'
[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = ($props.Project.PropertyGroup.Version | Where-Object { $_ }) | Select-Object -First 1

$running = Get-Process SonosWindowsBridge.App -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith($publish, [StringComparison]::OrdinalIgnoreCase) }
if ($running) { throw "Quit the app from the tray first: it is running from $publish" }

if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
dotnet publish (Join-Path $root 'src\SonosWindowsBridge.App') -c Release -r win-x64 --self-contained `
    -p:DebugType=none -p:DebugSymbols=false -o $publish
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

foreach ($file in 'LICENSE', 'PRIVACY.md', 'THIRD-PARTY-NOTICES.md', 'README.md', 'README.de.md') {
    Copy-Item (Join-Path $root $file) $publish
}

New-Item -ItemType Directory -Force $release | Out-Null
$zip = Join-Path $release "SonosWindowsBridge-v$version-win-x64-portable.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path $publish -DestinationPath $zip -CompressionLevel Optimal
Write-Host "Portable: $zip"

$iscc = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
if (-not $iscc) {
    $iscc = @(${env:ProgramFiles(x86)}, $env:ProgramFiles, "$env:LOCALAPPDATA\Programs") |
        ForEach-Object { if ($_) { Join-Path $_ 'Inno Setup 6\ISCC.exe' } } |
        Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $iscc) {
    Write-Warning 'Inno Setup 6 (ISCC.exe) not found: installer skipped.'
    return
}

& $iscc "/DAppVersion=$version" (Join-Path $root 'installer\SonosWindowsBridge.iss')
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed.' }
Write-Host "Installer: $(Join-Path $release "SonosWindowsBridge-v$version-win-x64-Setup.exe")"
