$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root
$dist = Join-Path $root 'dist'
$exe = Join-Path $dist 'PowerPOS client for window.exe'
if (-not (Test-Path $exe)) { throw 'Build the client first with build.ps1.' }
$nextVersion = Join-Path $root '..\tools\next-version.ps1'
if (-not (Test-Path $nextVersion)) { $nextVersion = Join-Path $root 'tools\next-version.ps1' }
$versionInfo = & $nextVersion -StateFile (Join-Path $root 'version.json') -NoIncrement
$version = $versionInfo.Version
Write-Host "Packaging version $version"

$wix = Join-Path $root 'build\wix'
if (-not (Test-Path (Join-Path $wix 'candle.exe'))) {
    New-Item -ItemType Directory -Force -Path (Join-Path $root 'build') | Out-Null
    $zip = Join-Path $root 'build\wix314-binaries.zip'
    if (-not (Test-Path $zip)) {
        Write-Host 'Downloading WiX toolset...'
        & curl.exe -L --fail --silent --show-error --max-time 180 -o $zip 'https://github.com/wixtoolset/wix3/releases/download/wix3141rtm/wix314-binaries.zip'
        if ($LASTEXITCODE -ne 0) { throw 'WiX download failed.' }
    }
    Expand-Archive -Path $zip -DestinationPath $wix -Force
}

function X([string]$value) { return [System.Security.SecurityElement]::Escape($value) }
$wxs = Join-Path $root 'build\client.wxs'
$icon = Join-Path $dist 'app.ico'
$sb = New-Object System.Text.StringBuilder
function A([string]$line) { [void]$sb.AppendLine($line) }

A '<?xml version="1.0" encoding="UTF-8"?>'
A '<Wix xmlns="http://schemas.microsoft.com/wix/2006/wi">'
A ('  <Product Id="*" Name="PowerPOS client for window" Language="1033" Codepage="1252" Version="' + $version + '" Manufacturer="PowerPOS" UpgradeCode="{9C4B4A53-7E6D-4A61-9B1A-6F0B5D2C8E11}">')
A '    <Package InstallerVersion="500" Compressed="yes" InstallScope="perMachine" Platform="x64" SummaryCodepage="1252" />'
A '    <MajorUpgrade AllowSameVersionUpgrades="yes" DowngradeErrorMessage="A newer version of PowerPOS client for window is already installed." />'
A '    <MediaTemplate EmbedCab="yes" />'
A ('    <Icon Id="AppIcon" SourceFile="' + (X $icon) + '" />')
A '    <Property Id="ARPPRODUCTICON" Value="AppIcon" />'
A '    <Property Id="ARPNOREPAIR" Value="1" />'
A '    <UIRef Id="WixUI_Minimal" />'
A '    <Directory Id="TARGETDIR" Name="SourceDir">'
A '      <Directory Id="ProgramFiles64Folder">'
A '        <Directory Id="INSTALLDIR" Name="PowerPOS Client">'
A '          <Component Id="MainApp" Guid="{E6A2D9B7-4C1F-4D8A-9B3E-7F2A6C5D8E42}">'
A ('            <File Id="ClientExe" Source="' + (X $exe) + '" KeyPath="yes">')
A '              <Shortcut Id="DesktopShortcut" Directory="DesktopFolder" Name="PowerPOS client for window" WorkingDirectory="INSTALLDIR" Icon="AppIcon" Advertise="no" />'
A '              <Shortcut Id="StartMenuShortcut" Directory="ProgramMenuDir" Name="PowerPOS client for window" WorkingDirectory="INSTALLDIR" Icon="AppIcon" Advertise="no" />'
A '            </File>'
A '          </Component>'
$refs = @('MainApp')
$i = 0
foreach ($file in Get-ChildItem $dist -File | Where-Object { $_.Name -ne 'PowerPOS client for window.exe' -and $_.Name -ne 'app.ico' -and $_.Name -ne 'VersionInfo.cs' }) {
    $i++
    $component = 'Comp{0:D3}' -f $i
    $fileId = 'File{0:D3}' -f $i
    A ('          <Component Id="' + $component + '" Guid="*"><File Id="' + $fileId + '" Source="' + (X $file.FullName) + '" KeyPath="yes" /></Component>')
    $refs += $component
}
A '        </Directory>'
A '      </Directory>'
A '      <Directory Id="DesktopFolder" />'
A '      <Directory Id="ProgramMenuFolder">'
A '        <Directory Id="ProgramMenuDir" Name="PowerPOS client for window" />'
A '      </Directory>'
A '    </Directory>'
A '    <Feature Id="MainFeature" Title="PowerPOS client for window" Level="1">'
A '      <ComponentGroupRef Id="ProductComponents" />'
A '    </Feature>'
A '    <ComponentGroup Id="ProductComponents">'
foreach ($ref in $refs) { A ('      <ComponentRef Id="' + $ref + '" />') }
A '    </ComponentGroup>'
A '  </Product>'
A '</Wix>'
[System.IO.File]::WriteAllText($wxs, $sb.ToString(), (New-Object System.Text.UTF8Encoding($false)))

$wixobj = Join-Path $root 'build\client.wixobj'
$msi = Join-Path $root ("PowerPOS-client-for-window-" + $version + ".msi")
Remove-Item $msi -Force -ErrorAction SilentlyContinue
& (Join-Path $wix 'candle.exe') -nologo -ext WixUIExtension -out $wixobj $wxs
if ($LASTEXITCODE -ne 0) { throw 'candle failed.' }
$lightExit = 1
for ($attempt = 1; $attempt -le 2 -and $lightExit -ne 0; $attempt++) {
    & (Join-Path $wix 'light.exe') -nologo -sval -ext WixUIExtension -cultures:en-us -out $msi $wixobj
    $lightExit = $LASTEXITCODE
    if ($lightExit -ne 0) { Start-Sleep -Seconds 1 }
}
if ($lightExit -ne 0) { throw 'light failed.' }
Get-Item $msi | Select-Object Name, Length, LastWriteTime

$zip = Join-Path $root ("PowerPOS-client-for-window-" + $version + ".zip")
$portableStage = Join-Path $root 'build\portable'
if (Test-Path $portableStage) { Remove-Item $portableStage -Recurse -Force }
New-Item -ItemType Directory -Force -Path $portableStage | Out-Null
Get-ChildItem $dist -Force | Where-Object { $_.Name -ne 'VersionInfo.cs' } |
    ForEach-Object { Copy-Item $_.FullName $portableStage -Recurse -Force }
Compress-Archive -Path (Join-Path $portableStage '*') -DestinationPath $zip -CompressionLevel Optimal -Force
Get-Item $zip | Select-Object Name, Length, LastWriteTime
