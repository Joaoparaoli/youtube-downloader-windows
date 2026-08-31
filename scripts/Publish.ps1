[CmdletBinding()]
param(
    [string]$DependenciesDirectory,
    [string]$OutputsRoot
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Assert-FileSha256 {
    param(
        [Parameter(Mandatory)]
        [string]$Path,
        [Parameter(Mandatory)]
        [string]$ExpectedHash
    )

    $actualHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $Path).Hash
    if (-not $actualHash.Equals($ExpectedHash, [System.StringComparison]::OrdinalIgnoreCase)) {
        $fileName = Split-Path -Leaf $Path
        throw "SHA-256 inválido para $fileName. Esperado: $ExpectedHash. Obtido: $actualHash. Publicação interrompida antes do build."
    }
}

function Assert-PathInsideRoot {
    param(
        [Parameter(Mandatory)]
        [string]$Path,
        [Parameter(Mandatory)]
        [string]$Root
    )

    $fullPath = [System.IO.Path]::GetFullPath($Path)
    $fullRoot = [System.IO.Path]::GetFullPath($Root).TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
    if (-not $fullPath.StartsWith($fullRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Caminho recusado fora de outputs: $fullPath"
    }
}

function Assert-NoReparsePoints {
    param(
        [Parameter(Mandatory)]
        [string]$Path
    )

    if (-not (Test-Path -LiteralPath $Path)) {
        return
    }

    $pending = [System.Collections.Generic.Stack[string]]::new()
    $pending.Push([System.IO.Path]::GetFullPath($Path))
    while ($pending.Count -gt 0) {
        $current = $pending.Pop()
        $attributes = [System.IO.File]::GetAttributes($current)
        if (($attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "ReparsePoint recusado na publicação: $current"
        }

        if (($attributes -band [System.IO.FileAttributes]::Directory) -eq 0) {
            continue
        }

        foreach ($entry in [System.IO.Directory]::EnumerateFileSystemEntries($current)) {
            $entryAttributes = [System.IO.File]::GetAttributes($entry)
            if (($entryAttributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "ReparsePoint recusado na publicação: $entry"
            }

            if (($entryAttributes -band [System.IO.FileAttributes]::Directory) -ne 0) {
                $pending.Push($entry)
            }
        }
    }
}

function Remove-VerifiedTree {
    param(
        [Parameter(Mandatory)]
        [string]$Path
    )

    if (-not (Test-Path -LiteralPath $Path)) {
        return
    }

    Assert-NoReparsePoints -Path $Path
    $root = [System.IO.Path]::GetFullPath($Path)
    $pending = [System.Collections.Generic.Stack[string]]::new()
    $directories = [System.Collections.Generic.List[string]]::new()
    $files = [System.Collections.Generic.List[string]]::new()
    $pending.Push($root)
    while ($pending.Count -gt 0) {
        $current = $pending.Pop()
        $directories.Add($current)
        foreach ($entry in [System.IO.Directory]::EnumerateFileSystemEntries($current)) {
            $attributes = [System.IO.File]::GetAttributes($entry)
            if (($attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "ReparsePoint recusado durante limpeza segura: $entry"
            }

            if (($attributes -band [System.IO.FileAttributes]::Directory) -ne 0) {
                $pending.Push($entry)
            }
            else {
                $files.Add($entry)
            }
        }
    }

    foreach ($file in $files) {
        [System.IO.File]::Delete($file)
    }

    $orderedDirectories = @($directories | Sort-Object { $_.Length } -Descending)
    foreach ($directory in $orderedDirectories) {
        [System.IO.Directory]::Delete($directory, $false)
    }
}

$projectRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$worktreeRoot = [System.IO.Path]::GetFullPath((Join-Path $projectRoot '..\..'))
$projectFile = Join-Path $projectRoot 'src\YouTubeDownloader\YouTubeDownloader.csproj'
$dotnet = Join-Path $worktreeRoot 'work\tools\dotnet\dotnet.exe'
$dependencies = if ([string]::IsNullOrWhiteSpace($DependenciesDirectory)) {
    Join-Path $projectRoot 'dependencies'
}
else {
    [System.IO.Path]::GetFullPath($DependenciesDirectory)
}
$readme = Join-Path $projectRoot 'LEIA-ME.txt'
$dependencyManifest = @(
    [pscustomobject]@{ Name = 'yt-dlp.exe'; Path = (Join-Path $dependencies 'yt-dlp.exe'); Sha256 = '66674953FE251B89F4D08C5F0E35E0728679BD67AB3D7D05C0562AF101DD3E7A' },
    [pscustomobject]@{ Name = 'ffmpeg.exe'; Path = (Join-Path $dependencies 'ffmpeg.exe'); Sha256 = '1326DDE4C84FF1F96FE6B8916C5BED29E163E9B5DCCF995F6F3DB069D143EC5E' },
    [pscustomobject]@{ Name = 'ffprobe.exe'; Path = (Join-Path $dependencies 'ffprobe.exe'); Sha256 = 'B49CCC7C6547B141AD5A2F6EC69CC04323D7133D7704D70B331B904C63EECB07' },
    [pscustomobject]@{ Name = 'deno.exe'; Path = (Join-Path $dependencies 'deno.exe'); Sha256 = '2FF9493DFA356BE2975F477025EA770088E9E9CB2C83D983236D13561B96B7A6' }
)

foreach ($requiredFile in @($projectFile, $dotnet, $readme) + @($dependencyManifest | ForEach-Object Path)) {
    if (-not (Test-Path -LiteralPath $requiredFile -PathType Leaf)) {
        throw "Arquivo obrigatório ausente: $requiredFile"
    }
}

foreach ($dependency in $dependencyManifest) {
    Assert-FileSha256 -Path $dependency.Path -ExpectedHash $dependency.Sha256
}

if ([string]::IsNullOrWhiteSpace($OutputsRoot)) {
    $commonGitDirectory = (& git -C $worktreeRoot rev-parse --path-format=absolute --git-common-dir 2>$null)
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($commonGitDirectory)) {
        throw 'Não foi possível localizar a raiz principal do workspace pelo Git.'
    }

    $workspaceRoot = [System.IO.Path]::GetFullPath((Split-Path -Parent $commonGitDirectory.Trim()))
    $OutputsRoot = Join-Path $workspaceRoot 'outputs'
}

$resolvedOutputsRoot = [System.IO.Path]::GetFullPath($OutputsRoot)
if (-not (Test-Path -LiteralPath $resolvedOutputsRoot)) {
    New-Item -ItemType Directory -Path $resolvedOutputsRoot | Out-Null
}

$outputsRootAttributes = [System.IO.File]::GetAttributes($resolvedOutputsRoot)
if (($outputsRootAttributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
    throw "ReparsePoint recusado como raiz de outputs: $resolvedOutputsRoot"
}

$outputDirectory = [System.IO.Path]::GetFullPath((Join-Path $resolvedOutputsRoot 'YouTube Downloader'))
$operationId = [guid]::NewGuid().ToString('N')
$stagingDirectory = [System.IO.Path]::GetFullPath((Join-Path $resolvedOutputsRoot ('.YouTube Downloader.staging.' + $operationId)))
$backupDirectory = [System.IO.Path]::GetFullPath((Join-Path $resolvedOutputsRoot ('.YouTube Downloader.backup.' + $operationId)))
foreach ($ownedPath in @($outputDirectory, $stagingDirectory, $backupDirectory)) {
    Assert-PathInsideRoot -Path $ownedPath -Root $resolvedOutputsRoot
}

Assert-NoReparsePoints -Path $outputDirectory
if ((Test-Path -LiteralPath $stagingDirectory) -or (Test-Path -LiteralPath $backupDirectory)) {
    throw "Staging ou backup já existe para a operação $operationId."
}

$publishDirectory = Join-Path $stagingDirectory 'publish'
$packageDirectory = Join-Path $stagingDirectory 'package'
$destinationMovedToBackup = $false
$packageMovedToDestination = $false

try {
    New-Item -ItemType Directory -Path $publishDirectory | Out-Null
    New-Item -ItemType Directory -Path $packageDirectory | Out-Null
    Assert-NoReparsePoints -Path $stagingDirectory

    & $dotnet publish $projectFile `
        -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
        --output $publishDirectory
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish falhou com código $LASTEXITCODE."
    }

    Assert-NoReparsePoints -Path $stagingDirectory
    $publishedExecutable = Join-Path $publishDirectory 'YouTubeDownloader.exe'
    if (-not (Test-Path -LiteralPath $publishedExecutable -PathType Leaf)) {
        throw "Executável publicado não encontrado: $publishedExecutable"
    }

    $ffmpegOutputDirectory = Join-Path $packageDirectory 'tools\ffmpeg'
    $denoOutputDirectory = Join-Path $packageDirectory 'tools\deno'
    New-Item -ItemType Directory -Path $ffmpegOutputDirectory | Out-Null
    New-Item -ItemType Directory -Path $denoOutputDirectory | Out-Null

    Copy-Item -LiteralPath $publishedExecutable -Destination (Join-Path $packageDirectory 'YouTube Downloader.exe')
    Copy-Item -LiteralPath $readme -Destination (Join-Path $packageDirectory 'LEIA-ME.txt')
    Copy-Item -LiteralPath (Join-Path $dependencies 'yt-dlp.exe') -Destination (Join-Path $packageDirectory 'tools\yt-dlp.exe')
    Copy-Item -LiteralPath (Join-Path $dependencies 'ffmpeg.exe') -Destination (Join-Path $ffmpegOutputDirectory 'ffmpeg.exe')
    Copy-Item -LiteralPath (Join-Path $dependencies 'ffprobe.exe') -Destination (Join-Path $ffmpegOutputDirectory 'ffprobe.exe')
    Copy-Item -LiteralPath (Join-Path $dependencies 'deno.exe') -Destination (Join-Path $denoOutputDirectory 'deno.exe')
    Assert-NoReparsePoints -Path $stagingDirectory

    $expectedPackageFiles = @(
        'LEIA-ME.txt',
        'tools\deno\deno.exe',
        'tools\ffmpeg\ffmpeg.exe',
        'tools\ffmpeg\ffprobe.exe',
        'tools\yt-dlp.exe',
        'YouTube Downloader.exe'
    ) | Sort-Object
    $actualPackageFiles = @(Get-ChildItem -LiteralPath $packageDirectory -Recurse -File | ForEach-Object {
        $_.FullName.Substring($packageDirectory.Length).TrimStart('\', '/')
    } | Sort-Object)
    if ([string]::Join("`n", $actualPackageFiles) -ne [string]::Join("`n", $expectedPackageFiles)) {
        throw "Manifesto do pacote divergente. Esperado: $($expectedPackageFiles -join ', '). Obtido: $($actualPackageFiles -join ', ')."
    }

    if (Test-Path -LiteralPath $outputDirectory) {
        Assert-NoReparsePoints -Path $outputDirectory
        Move-Item -LiteralPath $outputDirectory -Destination $backupDirectory
        $destinationMovedToBackup = $true
    }

    Move-Item -LiteralPath $packageDirectory -Destination $outputDirectory
    $packageMovedToDestination = $true
    Assert-NoReparsePoints -Path $outputDirectory

    if ($destinationMovedToBackup) {
        Remove-VerifiedTree -Path $backupDirectory
        $destinationMovedToBackup = $false
    }
}
catch {
    $originalError = $_
    if ($packageMovedToDestination -and (Test-Path -LiteralPath $outputDirectory)) {
        try {
            Remove-VerifiedTree -Path $outputDirectory
            $packageMovedToDestination = $false
        }
        catch {
            throw "Falha na publicação e na remoção segura do novo destino. Backup preservado em '$backupDirectory'. Erro original: $($originalError.Exception.Message). Erro de recuperação: $($_.Exception.Message)"
        }
    }

    if ($destinationMovedToBackup -and -not (Test-Path -LiteralPath $outputDirectory) -and (Test-Path -LiteralPath $backupDirectory)) {
        Move-Item -LiteralPath $backupDirectory -Destination $outputDirectory
        $destinationMovedToBackup = $false
    }

    throw $originalError
}
finally {
    if (Test-Path -LiteralPath $stagingDirectory) {
        Remove-VerifiedTree -Path $stagingDirectory
    }
}

$files = Get-ChildItem -LiteralPath $outputDirectory -Recurse -File | Sort-Object FullName
Write-Host "Pacote portatil criado em: $outputDirectory"
$files | ForEach-Object {
    $relativePath = $_.FullName.Substring($outputDirectory.Length).TrimStart('\', '/')
    $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $_.FullName).Hash
    Write-Host "$relativePath`t$($_.Length) bytes`tSHA-256 $hash"
}
