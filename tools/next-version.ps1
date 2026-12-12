param(
    [Parameter(Mandatory = $true)][string]$StateFile,
    [switch]$NoIncrement
)
$ErrorActionPreference = 'Stop'

if (-not (Test-Path $StateFile)) {
    [pscustomobject]@{ major = 1; minor = 0; build = 0 } |
        ConvertTo-Json | Set-Content -Path $StateFile -Encoding UTF8
}

$state = Get-Content -Path $StateFile -Raw | ConvertFrom-Json
$major = [int]$state.major
$minor = [int]$state.minor
$build = [int]$state.build

if (-not $NoIncrement) {
    $build++
    if ($build -ge 100) {
        $build = 0
        $minor++
    }
    if ($minor -ge 100) {
        $minor = 0
        $major++
    }
    [pscustomobject]@{ major = $major; minor = $minor; build = $build } |
        ConvertTo-Json | Set-Content -Path $StateFile -Encoding UTF8
}

$version = "$major.$minor.$build"
[pscustomobject]@{
    Version = $version
    Code = ($major * 10000) + ($minor * 100) + $build
    Major = $major
    Minor = $minor
    Build = $build
}
