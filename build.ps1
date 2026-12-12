param(
    [switch]$SkipVersion
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $root 'src'
$lib = Join-Path $root 'lib'
$dist = Join-Path $root 'dist'

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw 'The .NET Framework 4.x C# compiler was not found.' }
foreach ($dll in @('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll')) {
    if (-not (Test-Path (Join-Path $lib $dll))) { throw "Missing $dll in lib. Run the SDK setup first." }
}

if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory -Force -Path $dist | Out-Null

$nextVersion = Join-Path $root '..\tools\next-version.ps1'
if (-not (Test-Path $nextVersion)) { $nextVersion = Join-Path $root 'tools\next-version.ps1' }
$versionInfo = & $nextVersion -StateFile (Join-Path $root 'version.json') -NoIncrement:$SkipVersion
$version = $versionInfo.Version
$versionFile = Join-Path $dist 'VersionInfo.cs'
@"
using System.Reflection;
[assembly: AssemblyVersion("$version.0")]
[assembly: AssemblyFileVersion("$version.0")]
[assembly: AssemblyInformationalVersion("$version")]
"@ | Set-Content -Path $versionFile -Encoding UTF8
Write-Host "Version $version"

$sources = Get-ChildItem $src -Filter '*.cs' | ForEach-Object { $_.FullName }
$sources += $versionFile
$arguments = @(
    '/nologo',
    '/target:winexe',
    '/platform:x64',
    '/optimize+',
    '/utf8output',
    ('/out:' + (Join-Path $dist 'PowerPOS client for window.exe')),
    ('/win32manifest:' + (Join-Path $src 'app.manifest')),
    '/reference:System.dll',
    '/reference:System.Core.dll',
    '/reference:System.Drawing.dll',
    '/reference:System.Windows.Forms.dll',
    '/reference:System.Web.Extensions.dll',
    ('/reference:' + (Join-Path $lib 'Microsoft.Web.WebView2.Core.dll')),
    ('/reference:' + (Join-Path $lib 'Microsoft.Web.WebView2.WinForms.dll'))
)
$icon = Join-Path $root 'app.ico'
if (Test-Path $icon) { $arguments += '/win32icon:' + $icon }
$arguments += $sources

$output = & $csc @arguments 2>&1
$compileExit = $LASTEXITCODE
if ($output) { $output | ForEach-Object { Write-Host $_ } }
Write-Host "csc exit: $compileExit"
if ($compileExit -ne 0) { throw 'Compilation failed.' }

Copy-Item (Join-Path $lib 'Microsoft.Web.WebView2.Core.dll') $dist -Force
Copy-Item (Join-Path $lib 'Microsoft.Web.WebView2.WinForms.dll') $dist -Force
Copy-Item (Join-Path $lib 'WebView2Loader.dll') $dist -Force
Copy-Item (Join-Path $lib 'WebView2-LICENSE.txt') $dist -Force
Copy-Item (Join-Path $root 'README.md') $dist -Force
Copy-Item (Join-Path $root 'setting.json') $dist -Force
Copy-Item $icon $dist -Force -ErrorAction SilentlyContinue

Get-ChildItem $dist -File | Select-Object Name, Length, LastWriteTime | Format-Table -AutoSize
Write-Host 'Built:', (Join-Path $dist 'PowerPOS client for window.exe')
