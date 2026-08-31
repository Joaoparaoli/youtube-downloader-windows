[CmdletBinding()]
param(
    [string]$PublishedDirectory,
    [string]$AuthorizedUrl = 'https://www.youtube.com/watch?v=cJqTxwwPb98',
    [string]$AuthorizedVideoId = 'cJqTxwwPb98'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$projectRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if ([string]::IsNullOrWhiteSpace($PublishedDirectory)) {
    $worktreeRoot = [System.IO.Path]::GetFullPath((Join-Path $projectRoot '..\..'))
    $commonGitDirectory = (& git -C $worktreeRoot rev-parse --path-format=absolute --git-common-dir 2>$null)
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($commonGitDirectory)) {
        throw 'Não foi possível localizar o pacote publicado pelo Git.'
    }

    $workspaceRoot = [System.IO.Path]::GetFullPath((Split-Path -Parent $commonGitDirectory.Trim()))
    $PublishedDirectory = Join-Path $workspaceRoot 'outputs\YouTube Downloader'
}
else {
    $PublishedDirectory = [System.IO.Path]::GetFullPath($PublishedDirectory)
}

$applicationPath = Join-Path $PublishedDirectory 'YouTube Downloader.exe'
$ffmpegPath = Join-Path $PublishedDirectory 'tools\ffmpeg\ffmpeg.exe'
$ffprobePath = Join-Path $PublishedDirectory 'tools\ffmpeg\ffprobe.exe'
$documents = [Environment]::GetFolderPath([Environment+SpecialFolder]::MyDocuments)
$videoFolderName = 'V' + [char]0x00ED + 'deos'
$audioFolderName = [char]0x00C1 + 'udios'
$videoButtonName = 'Baixar v' + [char]0x00ED + 'deo'
$audioButtonName = 'Baixar ' + [char]0x00E1 + 'udio'
$urlFieldName = 'URL do v' + [char]0x00ED + 'deo'
$completedPrefix = 'Conclu' + [char]0x00ED + 'do.'
$openFolderButtonName = 'Abrir pasta'
$videoDirectory = Join-Path $documents (Join-Path 'YouTube Downloader' $videoFolderName)
$audioDirectory = Join-Path $documents (Join-Path 'YouTube Downloader' $audioFolderName)
$baselineVideo = @(Get-ChildItem -LiteralPath $videoDirectory -File -ErrorAction SilentlyContinue | Where-Object {
    $_.Extension -eq '.mp4' -and $_.BaseName.EndsWith(" [$AuthorizedVideoId]", [System.StringComparison]::OrdinalIgnoreCase)
} | ForEach-Object FullName)
$baselineAudio = @(Get-ChildItem -LiteralPath $audioDirectory -File -ErrorAction SilentlyContinue | Where-Object {
    $_.Extension -eq '.mp3' -and $_.BaseName.EndsWith(" [$AuthorizedVideoId]", [System.StringComparison]::OrdinalIgnoreCase)
} | ForEach-Object FullName)
$createdMedia = [System.Collections.Generic.List[string]]::new()
$application = $null
$openedExplorerWindow = $null

if ($AuthorizedVideoId -notmatch '^[A-Za-z0-9_-]{11}$') {
    throw "ID autorizado inválido: $AuthorizedVideoId"
}

function Find-DescendantByName {
    param(
        [System.Windows.Automation.AutomationElement]$Root,
        [string]$Name,
        [System.Windows.Automation.ControlType]$ControlType
    )

    $condition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, $Name),
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, $ControlType))
    $Root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Get-StatusText {
    param([System.Windows.Automation.AutomationElement]$Root)

    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Text)
    $texts = $Root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)
    for ($index = 0; $index -lt $texts.Count; $index++) {
        $name = $texts.Item($index).Current.Name
        if ($name -ne $script:urlFieldName) {
            return $name
        }
    }

    return ''
}

function Get-DescendantProcessIds {
    param([int]$RootProcessId)

    $processes = @(Get-CimInstance -ClassName Win32_Process -Property ProcessId, ParentProcessId, Name)
    $queue = [System.Collections.Generic.Queue[int]]::new()
    $visited = [System.Collections.Generic.HashSet[int]]::new()
    $descendants = [System.Collections.Generic.List[int]]::new()
    $queue.Enqueue($RootProcessId)
    $null = $visited.Add($RootProcessId)
    while ($queue.Count -gt 0) {
        $parent = $queue.Dequeue()
        foreach ($process in $processes) {
            $processId = [int]$process.ProcessId
            if ([int]$process.ParentProcessId -eq $parent -and $visited.Add($processId)) {
                $descendants.Add($processId)
                $queue.Enqueue($processId)
            }
        }
    }

    return @($descendants)
}

function Assert-NoOwnedDownloadProcesses {
    param([int]$ApplicationProcessId)

    $descendants = @(Get-DescendantProcessIds -RootProcessId $ApplicationProcessId)
    if ($descendants.Count -ne 0) {
        $details = @($descendants | ForEach-Object {
            $process = Get-Process -Id $_ -ErrorAction SilentlyContinue
            if ($null -eq $process) { "PID $_" } else { "$($process.ProcessName) (PID $_)" }
        })
        throw "Processos descendentes permaneceram ativos: $($details -join ', ')"
    }
}

function Find-NewMediaForId {
    param(
        [string]$Directory,
        [string]$Extension,
        [string[]]$Baseline
    )

    @(Get-ChildItem -LiteralPath $Directory -File | Where-Object {
        $_.Extension -eq $Extension -and
        $_.BaseName.EndsWith(" [$script:AuthorizedVideoId]", [System.StringComparison]::OrdinalIgnoreCase) -and
        $_.FullName -notin $Baseline
    })
}

function Get-ExplorerWindowsForPath {
    param([string]$Path)

    $target = [System.IO.Path]::GetFullPath($Path).TrimEnd('\')
    $shell = New-Object -ComObject Shell.Application
    $matches = [System.Collections.Generic.List[object]]::new()
    foreach ($window in @($shell.Windows())) {
        try {
            $folderPath = [System.IO.Path]::GetFullPath([string]$window.Document.Folder.Self.Path).TrimEnd('\')
            if ($folderPath.Equals($target, [System.StringComparison]::OrdinalIgnoreCase)) {
                $matches.Add($window)
            }
        }
        catch {
            # Ignore janelas do shell que não representam uma pasta do sistema de arquivos.
        }
    }

    return @($matches)
}

function Wait-ForDownload {
    param(
        [System.Windows.Automation.AutomationElement]$Root,
        [System.Windows.Automation.AutomationElement]$Button,
        [string]$Mode
    )

    $progressSeen = $false
    $deadline = [DateTime]::UtcNow.AddMinutes(10)
    while ([DateTime]::UtcNow -lt $deadline) {
        $status = Get-StatusText -Root $Root
        if ($status -match '\[download\]\s+\d+(?:\.\d+)?%') {
            $progressSeen = $true
        }

        if ($Button.Current.IsEnabled -and $status.StartsWith($script:completedPrefix)) {
            if (-not $progressSeen) {
                throw "$Mode concluiu sem progresso percentual observável na interface."
            }

            Assert-NoOwnedDownloadProcesses -ApplicationProcessId $script:application.Id
            Write-Output "$($Mode.ToUpperInvariant())_GUI_PROGRESS=True"
            Write-Output "$($Mode.ToUpperInvariant())_GUI_STATUS=$status"
            return
        }

        Start-Sleep -Milliseconds 100
    }

    throw "Tempo esgotado aguardando $Mode pela interface gráfica."
}

function Assert-Playable {
    param(
        [string]$Path,
        [string]$Mode
    )

    $probeOutput = (& $ffmpegPath -v error -i $Path -f null NUL 2>&1 | Out-String)
    if ($LASTEXITCODE -ne 0) {
        throw "$Mode não passou pela decodificação básica do FFmpeg: $probeOutput"
    }

    Write-Output "$($Mode.ToUpperInvariant())_PLAYABLE=True"
    Write-Output "$($Mode.ToUpperInvariant())_FILE=$Path"

    $probeMetadata = (& $ffprobePath -v error -show_entries format=format_name -of default=noprint_wrappers=1 $Path 2>&1 | Out-String)
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($probeMetadata)) {
        throw "$Mode não passou pela inspeção do FFprobe: $probeMetadata"
    }

    Write-Output "$($Mode.ToUpperInvariant())_FFPROBE=True"
}

try {
    $originalPath = $env:PATH
    try {
        $env:PATH = ''
        $application = Start-Process -FilePath $applicationPath -PassThru
    }
    finally {
        $env:PATH = $originalPath
    }
    Write-Output 'CLEAN_PATH_START=True'
    for ($attempt = 0; $attempt -lt 200 -and $application.MainWindowHandle -eq 0; $attempt++) {
        Start-Sleep -Milliseconds 100
        $application.Refresh()
    }

    if ($application.MainWindowHandle -eq 0) {
        throw 'A janela publicada não ficou acessível para automação.'
    }

    $root = [System.Windows.Automation.AutomationElement]::FromHandle($application.MainWindowHandle)
    $urlField = Find-DescendantByName -Root $root -Name $urlFieldName -ControlType ([System.Windows.Automation.ControlType]::Edit)
    $videoButton = Find-DescendantByName -Root $root -Name $videoButtonName -ControlType ([System.Windows.Automation.ControlType]::Button)
    $audioButton = Find-DescendantByName -Root $root -Name $audioButtonName -ControlType ([System.Windows.Automation.ControlType]::Button)
    $openFolderButton = Find-DescendantByName -Root $root -Name $openFolderButtonName -ControlType ([System.Windows.Automation.ControlType]::Button)
    if ($null -eq $urlField -or $null -eq $videoButton -or $null -eq $audioButton -or $null -eq $openFolderButton) {
        throw 'Controles esperados não foram encontrados na interface publicada.'
    }

    $valuePattern = [System.Windows.Automation.ValuePattern]$urlField.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $valuePattern.SetValue($AuthorizedUrl)

    $videoInvoke = [System.Windows.Automation.InvokePattern]$videoButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $videoInvoke.Invoke()
    Wait-ForDownload -Root $root -Button $videoButton -Mode 'video'

    $newVideo = @(Find-NewMediaForId -Directory $videoDirectory -Extension '.mp4' -Baseline $baselineVideo)
    if ($newVideo.Count -ne 1) {
        throw "Saída de vídeo inesperada: $($newVideo.FullName -join ', ')"
    }
    $createdMedia.Add($newVideo[0].FullName)
    Assert-Playable -Path $newVideo[0].FullName -Mode 'video'

    $audioInvoke = [System.Windows.Automation.InvokePattern]$audioButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $audioInvoke.Invoke()
    Wait-ForDownload -Root $root -Button $audioButton -Mode 'audio'

    $newAudio = @(Find-NewMediaForId -Directory $audioDirectory -Extension '.mp3' -Baseline $baselineAudio)
    if ($newAudio.Count -ne 1) {
        throw "Saída de áudio inesperada: $($newAudio.FullName -join ', ')"
    }
    $createdMedia.Add($newAudio[0].FullName)
    Assert-Playable -Path $newAudio[0].FullName -Mode 'audio'

    Assert-NoOwnedDownloadProcesses -ApplicationProcessId $application.Id

    $explorerBefore = @(Get-ExplorerWindowsForPath -Path $audioDirectory | ForEach-Object { [int64]$_.HWND })
    $openFolderInvoke = [System.Windows.Automation.InvokePattern]$openFolderButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $openFolderInvoke.Invoke()
    $folderDeadline = [DateTime]::UtcNow.AddSeconds(15)
    do {
        Start-Sleep -Milliseconds 100
        $explorerAfter = @(Get-ExplorerWindowsForPath -Path $audioDirectory)
        if ($explorerAfter.Count -gt 0) {
            $openedExplorerWindow = @($explorerAfter | Where-Object { [int64]$_.HWND -notin $explorerBefore } | Select-Object -First 1)
            break
        }
    } while ([DateTime]::UtcNow -lt $folderDeadline)
    if ($explorerAfter.Count -eq 0) {
        throw 'Abrir pasta não abriu a pasta de áudio esperada.'
    }
    Write-Output 'OPEN_FOLDER_ACCEPTANCE=True'
    Write-Output 'PUBLISHED_GUI_ACCEPTANCE=PASS'
}
finally {
    if ($null -ne $openedExplorerWindow) {
        try { $openedExplorerWindow.Quit() } catch { }
    }

    if ($null -ne $application -and -not $application.HasExited) {
        Stop-Process -Id $application.Id -Force
        $application.WaitForExit()
    }

    foreach ($mediaPath in $createdMedia) {
        $fullPath = [System.IO.Path]::GetFullPath($mediaPath)
        $allowedVideoRoot = [System.IO.Path]::GetFullPath($videoDirectory).TrimEnd('\') + '\'
        $allowedAudioRoot = [System.IO.Path]::GetFullPath($audioDirectory).TrimEnd('\') + '\'
        if (-not $fullPath.StartsWith($allowedVideoRoot, [System.StringComparison]::OrdinalIgnoreCase) -and
            -not $fullPath.StartsWith($allowedAudioRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "Remoção recusada fora das pastas de aceite: $fullPath"
        }

        if (Test-Path -LiteralPath $fullPath -PathType Leaf) {
            Remove-Item -LiteralPath $fullPath -Force
        }
    }

    Write-Output "ACCEPTANCE_MEDIA_DELETED=$($createdMedia.Count)"
}
