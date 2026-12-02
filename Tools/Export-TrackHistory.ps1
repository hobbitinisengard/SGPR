param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string]$FileName,

    [string]$Repository = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'

# Quote arguments for ProcessStartInfo on Windows PowerShell 5.1 as well as PS7.
function ConvertTo-NativeArgument([string]$Value) {
    '"' + [regex]::Replace(
        [regex]::Replace($Value, '(\\*)"', '$1$1\"'),
        '(\\+)$', '$1$1') + '"'
}

function Invoke-Git([string[]]$GitArguments, [string]$OutputFile) {
    $start = New-Object System.Diagnostics.ProcessStartInfo
    $start.FileName = 'git'
    $allArguments = @('-C', $script:repositoryRoot) + $GitArguments
    $start.Arguments = ($allArguments | ForEach-Object { ConvertTo-NativeArgument $_ }) -join ' '
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = New-Object System.Text.UTF8Encoding($false)
    $start.StandardErrorEncoding = New-Object System.Text.UTF8Encoding($false)
    $process = New-Object System.Diagnostics.Process
    $process.StartInfo = $start
    $stream = $null
    try {
        [void]$process.Start()
        $errorOutput = $process.StandardError.ReadToEndAsync()
        if ($OutputFile) {
            # Copy raw bytes: shell redirection in Windows PowerShell can corrupt .data.
            $stream = [System.IO.File]::Open($OutputFile, 'CreateNew', 'Write', 'None')
            $process.StandardOutput.BaseStream.CopyTo($stream)
            $result = $null
        }
        else {
            $result = $process.StandardOutput.ReadToEnd()
        }
        $process.WaitForExit()
        $errorText = $errorOutput.GetAwaiter().GetResult()
        if ($process.ExitCode -ne 0) { throw "Git: $errorText" }
        return $result
    }
    finally {
        if ($stream) { $stream.Dispose() }
        $process.Dispose()
    }
}

$script:repositoryRoot = [System.IO.Path]::GetFullPath($Repository)
$script:repositoryRoot = (Invoke-Git -GitArguments @('rev-parse', '--show-toplevel')).Trim()
$repositoryPrefix = $script:repositoryRoot.TrimEnd('/', '\') + [System.IO.Path]::DirectorySeparatorChar
$repositoryPrefix = [System.IO.Path]::GetFullPath($repositoryPrefix)

if ([System.IO.Path]::IsPathRooted($FileName)) {
    $fullPath = [System.IO.Path]::GetFullPath($FileName)
}
elseif ($FileName.Contains('/') -or $FileName.Contains('\')) {
    $fullPath = [System.IO.Path]::GetFullPath((Join-Path $repositoryPrefix $FileName))
}
else {
    $fullPath = [System.IO.Path]::GetFullPath((Join-Path $repositoryPrefix "Assets/StreamingAssets/tracks/$FileName"))
}
if (!$fullPath.StartsWith($repositoryPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw 'Plik musi znajdowac sie w podanym repozytorium.'
}
if ([System.IO.Path]::GetExtension($fullPath) -ine '.data') {
    throw 'Podaj nazwe pliku z rozszerzeniem .data.'
}
$relativePath = $fullPath.Substring($repositoryPrefix.Length).Replace('\', '/')

# Follow renames, examine all local refs, skip deletions (there is no blob to export).
# NUL-delimited paths preserve spaces and non-ASCII characters.
$history = Invoke-Git -GitArguments @(
    'log', '--all', '--date-order', '--follow', '-n', '3', '--diff-filter=AMR',
    '--format=%x1e%H%x1f%cI%x1f%s', '--name-only', '-z', '--', $relativePath
)
$versions = @($history.Split([char]0x1e) | Where-Object { $_.Trim([char]0, [char]10, [char]13).Length -gt 0 })
if ($versions.Count -eq 0) { throw "Brak historii pliku: $relativePath" }

$desktop = [Environment]::GetFolderPath('Desktop')
if ([string]::IsNullOrWhiteSpace($desktop)) { throw 'Nie znaleziono folderu Pulpit.' }
$baseName = [System.IO.Path]::GetFileNameWithoutExtension($fullPath)
$folderName = '{0} - historia {1}-{2}' -f $baseName, (Get-Date -Format 'yyyyMMdd-HHmmss'), ([guid]::NewGuid().ToString('N').Substring(0, 6))
$destination = Join-Path $desktop $folderName
[void][System.IO.Directory]::CreateDirectory($destination)
$manifest = @("Plik: $relativePath", 'Kolejnosc: od najnowszej wersji. Zawartosc po danym commicie.', '')
$index = 0
foreach ($version in $versions) {
    $record = $version.Trim([char]0, [char]10, [char]13)
    $newline = $record.IndexOf("`n")
    if ($newline -lt 0) { throw 'Nieoczekiwany format historii Git.' }
    $details = $record.Substring(0, $newline).TrimEnd([char]0, [char]13).Split([char]0x1f)
    $historicalPath = $record.Substring($newline + 1).Trim([char]0, [char]10, [char]13)
    $commit = $details[0]
    $blob = (Invoke-Git -GitArguments @('rev-parse', "${commit}:$historicalPath")).Trim()
    $index++
    $outputName = '{0:00}_{1}_{2}' -f $index, $commit.Substring(0, 8), [System.IO.Path]::GetFileName($fullPath)
    $outputPath = Join-Path $destination $outputName
    Invoke-Git -GitArguments @('cat-file', 'blob', $blob) -OutputFile $outputPath
    $manifest += @("$outputName", "Commit: $commit", "Data: $($details[1])", "Opis: $($details[2])", "Sciezka w commicie: $historicalPath", '')
    Write-Host $outputName
}
[System.IO.File]::WriteAllLines((Join-Path $destination 'commits.txt'), $manifest, (New-Object System.Text.UTF8Encoding($true)))
if ($index -lt 3) { Write-Warning "Znaleziono tylko $index wersji pliku." }
Write-Host "Zapisano w: $destination"
