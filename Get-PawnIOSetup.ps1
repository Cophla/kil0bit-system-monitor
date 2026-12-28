$ErrorActionPreference = 'Stop'
$installerPath = Join-Path $PSScriptRoot 'PawnIO_setup.exe'

if (-not (Test-Path -LiteralPath $installerPath -PathType Leaf)) {
    $downloadUrl = 'https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe'
    Invoke-WebRequest -Uri $downloadUrl -OutFile $installerPath
}
