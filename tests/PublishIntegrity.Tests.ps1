[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$projectRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$dependencies = Join-Path $projectRoot 'dependencies'
$publishScript = Join-Path $projectRoot 'scripts\Publish.ps1'
$dependencyNames = @('yt-dlp.exe', 'ffmpeg.exe', 'ffprobe.exe', 'deno.exe')
$temporaryRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("YouTubeDownloader-PublishIntegrity-" + [guid]::NewGuid().ToString('N'))
$temporaryDependencies = Join-Path $temporaryRoot 'dependencies'
$temporaryOutputs = Join-Path $temporaryRoot 'outputs'
$outsideDirectory = Join-Path ([System.IO.Path]::GetTempPath()) ("YouTubeDownloader-PublishIntegrity-Outside-" + [guid]::NewGuid().ToString('N'))
$junctionPath = $null
$hashesBefore = @{}

function Copy-CleanDependencies {
    foreach ($name in $script:dependencyNames) {
        Copy-Item -LiteralPath (Join-Path $script:dependencies $name) -Destination (Join-Path $script:temporaryDependencies $name) -Force
    }
}

function Invoke-PublishExpectingFailure {
    param(
        [Parameter(Mandatory)]
        [string]$ExpectedMessage
    )

    $failure = $null
    try {
        & $script:publishScript -DependenciesDirectory $script:temporaryDependencies -OutputsRoot $script:temporaryOutputs
    }
    catch {
        $failure = $_.Exception.Message
    }

    if ($failure -notlike "*$ExpectedMessage*") {
        throw "A publicação não falhou pelo motivo esperado '$ExpectedMessage'. Erro obtido: $failure"
    }
}

try {
    New-Item -ItemType Directory -Path $temporaryDependencies | Out-Null
    New-Item -ItemType Directory -Path $temporaryOutputs | Out-Null
    New-Item -ItemType Directory -Path $outsideDirectory | Out-Null

    foreach ($name in $dependencyNames) {
        $source = Join-Path $dependencies $name
        if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
            throw "Dependência de teste ausente: $source"
        }

        $hashesBefore[$name] = (Get-FileHash -Algorithm SHA256 -LiteralPath $source).Hash
    }

    foreach ($name in $dependencyNames) {
        Copy-CleanDependencies
        $tampered = Join-Path $temporaryDependencies $name
        $stream = [System.IO.File]::Open($tampered, [System.IO.FileMode]::Append, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
        try {
            $stream.WriteByte(0)
        }
        finally {
            $stream.Dispose()
        }

        Invoke-PublishExpectingFailure -ExpectedMessage "SHA-256 inválido para $name"
    }

    Copy-CleanDependencies
    $destination = Join-Path $temporaryOutputs 'YouTube Downloader'
    New-Item -ItemType Directory -Path $destination | Out-Null
    Set-Content -LiteralPath (Join-Path $outsideDirectory 'marker.txt') -Value 'não remover' -Encoding UTF8
    $junctionPath = Join-Path $destination 'linked-outside'
    New-Item -ItemType Junction -Path $junctionPath -Target $outsideDirectory | Out-Null

    Invoke-PublishExpectingFailure -ExpectedMessage 'ReparsePoint recusado'
    if (-not (Test-Path -LiteralPath (Join-Path $outsideDirectory 'marker.txt') -PathType Leaf)) {
        throw 'A publicação atravessou o junction e alterou o alvo externo.'
    }

    foreach ($name in $dependencyNames) {
        $currentHash = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $dependencies $name)).Hash
        if ($currentHash -ne $hashesBefore[$name]) {
            throw "O teste alterou a dependência original $name."
        }
    }

    Write-Host 'PUBLISH_INTEGRITY_TAMPER_TESTS=PASS'
    Write-Host 'PUBLISH_REPARSE_POINT_TEST=PASS'
}
finally {
    if ($null -ne $junctionPath -and (Test-Path -LiteralPath $junctionPath)) {
        [System.IO.Directory]::Delete($junctionPath, $false)
    }

    if (Test-Path -LiteralPath $temporaryRoot) {
        Remove-Item -LiteralPath $temporaryRoot -Recurse -Force
    }

    if (Test-Path -LiteralPath $outsideDirectory) {
        Remove-Item -LiteralPath $outsideDirectory -Recurse -Force
    }
}
