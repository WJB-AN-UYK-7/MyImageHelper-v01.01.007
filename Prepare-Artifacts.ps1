<#
Prepare-Artifacts.ps1
Interactive artifact preparation script: builds, publishes, archives previous artifacts,
promotes a stable publish, and writes a README. Includes robust cleanup to avoid leaving
background jobs or event subscribers attached to the shell.

This version fixes Start-Process ArgumentList handling (no null/empty args) and includes cleanup.
#>

param(
  [string]$ProjectRoot = 'C:\Users\BillB\MyImageHelper\MyImageHelperBUILD',
  [string]$ArchiveRoot = 'C:\Users\BillB\MyImageHelper\MyImageHelperARCHIVE',
  [string]$ArtifactsPath = 'C:\Users\BillB\MyImageHelper\MyImageHelperBUILD\Artifacts',
  [string]$RID = 'win-x64',
  [string]$Framework = 'net8.0-windows',
  [string]$DotnetExe = (Get-Command dotnet.exe -ErrorAction SilentlyContinue).Path,
  [string]$AppVersion = '01.01.004',
  [switch]$Confirm,
  [switch]$PublishNow,
  [switch]$PromoteToPublish
)

function Log([string]$m) {
  $ts = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
  Write-Host "[$ts] $m"
}

function ThrowIfNoDotnet {
  if (-not $DotnetExe -or $DotnetExe -eq '') {
    throw "dotnet CLI not found in PATH. Please install .NET SDK or ensure dotnet.exe is on PATH."
  }
}

# Hardened process runner: filter null/empty args and avoid passing -ArgumentList when empty.
function Run-Process([string]$FilePath, [string[]]$Arguments) {
  $arguments = @()
  if ($Arguments) {
    $arguments = $Arguments | Where-Object { $_ -ne $null -and $_ -ne '' }
  }
  $argString = if ($arguments -and $arguments.Count -gt 0) { $arguments -join ' ' } else { '' }
  Log "Running: $FilePath $argString"

  # Allow either a full path or a command name resolvable by Get-Command
  if (-not (Test-Path $FilePath) -and -not (Get-Command $FilePath -ErrorAction SilentlyContinue)) {
    throw "Executable not found: $FilePath"
  }

  try {
    if ($arguments -and $arguments.Count -gt 0) {
      $proc = Start-Process -FilePath $FilePath -ArgumentList $arguments -NoNewWindow -Wait -PassThru -ErrorAction Stop
    } else {
      $proc = Start-Process -FilePath $FilePath -NoNewWindow -Wait -PassThru -ErrorAction Stop
    }
    return $proc.ExitCode
  } catch {
    throw "Process failed: $($_.Exception.Message)"
  }
}

# Main
$startTime = Get-Date
$scriptPid = $PID
Log "Prepare-Artifacts starting"
Log "ProjectRoot: $ProjectRoot"
Log "ArtifactsPath: $ArtifactsPath"
Log "ArchiveRoot: $ArchiveRoot"
Log "AppVersion (raw): $AppVersion"

# Normalize version to 4-segment informational
$sanitizedVersion = ($AppVersion -split '[^0-9]+' | Where-Object { $_ -ne '' }) -join '.'
if (($sanitizedVersion -split '\.').Count -lt 3) { $sanitizedVersion = $sanitizedVersion + '.0' }
if (($sanitizedVersion -split '\.').Count -lt 4) { $sanitizedVersion = $sanitizedVersion + '.0' }
Log "AppVersion (sanitized): $sanitizedVersion"

$timestamp = Get-Date -Format 'yyyyMMdd_HHmmss'
$versionedFolder = "{0}_{1}" -f $sanitizedVersion, $timestamp
$buildOut = Join-Path -Path $ArtifactsPath -ChildPath ("build\$versionedFolder\$Framework\$RID")
$publishOut = Join-Path -Path $ArtifactsPath -ChildPath ("publish\$RID")

$createdArtifacts = $false

try {
  ThrowIfNoDotnet

  if (-not (Test-Path $ProjectRoot)) {
    throw "Project root not found: $ProjectRoot"
  }

  if (Test-Path $ArtifactsPath) {
    if ($Confirm) {
      $msg = @"
Prepare-Artifacts will ARCHIVE (move) the existing Artifacts at:
  $ArtifactsPath
Proceed? (Y/N):
"@
      $r = Read-Host -Prompt $msg
      if ($r -notmatch '^[Yy]') {
        Log "User cancelled archive operation. Exiting."
        return 0
      }
    }
    $archiveDest = Join-Path $ArchiveRoot ("Artifacts_backup_v{0}_{1}" -f $sanitizedVersion, $timestamp)
    Log "Archiving existing Artifacts to: $archiveDest"
    New-Item -Path (Split-Path $archiveDest) -ItemType Directory -Force | Out-Null
    try {
      Move-Item -Path $ArtifactsPath -Destination $archiveDest -Force
      Log "Archive complete."
    } catch {
      Log "Warning: Move-Item failed: $($_.Exception.Message). Attempting Copy fallback."
      New-Item -ItemType Directory -Path $archiveDest -Force | Out-Null
      Copy-Item -Path $ArtifactsPath -Destination $archiveDest -Recurse -Force
      Remove-Item -Path $ArtifactsPath -Recurse -Force -ErrorAction SilentlyContinue
      Log "Archive fallback (copy+remove) complete."
    }
  } else {
    Log "No existing Artifacts found at $ArtifactsPath"
  }

  Log "Creating artifact folders..."
  New-Item -Path $ArtifactsPath -ItemType Directory -Force | Out-Null
  New-Item -Path (Join-Path $ArtifactsPath 'build') -ItemType Directory -Force | Out-Null
  New-Item -Path $buildOut -ItemType Directory -Force | Out-Null
  New-Item -Path $publishOut -ItemType Directory -Force | Out-Null
  New-Item -Path (Join-Path $ArtifactsPath 'install') -ItemType Directory -Force | Out-Null
  $createdArtifacts = $true

  $assetsSrc = Join-Path $ProjectRoot 'Assets'
  if (Test-Path $assetsSrc) {
    Log "Assets folder exists: $assetsSrc"
    $destAssets = Join-Path $buildOut 'Assets'
    Copy-Item -Path (Join-Path $assetsSrc '*') -Destination $destAssets -Recurse -Force -ErrorAction SilentlyContinue
  }

  if ($PublishNow) {
    $projFile = Get-ChildItem -Path $ProjectRoot -Filter '*.csproj' -Recurse | Select-Object -First 1
    if (-not $projFile) { throw "Project file (.csproj) not found under $ProjectRoot" }
    Log "Running dotnet publish for $($projFile.FullName) ..."
    $pubArgs = @('publish', $projFile.FullName, '-c','Release','-f',$Framework,'-r',$RID,'-o',$buildOut, "/p:InformationalVersion=$sanitizedVersion")
    $exit = Run-Process $DotnetExe $pubArgs
    if ($exit -ne 0) { throw "dotnet publish failed with exit code $exit" }
    Log "dotnet publish completed successfully. Output written to: $buildOut"

    $publishedExe = Get-ChildItem -Path $buildOut -Filter 'MYImageHelper.exe' -Recurse -File -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $publishedExe) { throw "Published EXE not found in $buildOut" }
    Log "Published EXE found: $($publishedExe.FullName)"
  } else {
    Log "PublishNow not requested; skipping dotnet publish."
  }

  if ($PromoteToPublish -and (Test-Path $buildOut)) {
    Log "Promoting build output from `"$buildOut`" to stable publish location `"$publishOut`" (clean copy)."
    if (Test-Path $publishOut) {
      Get-ChildItem $publishOut -Force | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
    } else {
      New-Item -Path $publishOut -ItemType Directory -Force | Out-Null
    }
    Copy-Item -Path (Join-Path $buildOut '*') -Destination $publishOut -Recurse -Force
    Log "Promotion complete. Stable publish folder: $publishOut"
  }

  $readme = Join-Path $ArtifactsPath 'README.txt'
  $readmeText = @"
Prepare-Artifacts produced a publish for version: $sanitizedVersion
Timestamp: $timestamp
Build output: $buildOut
Stable publish: $publishOut
Archive root: $ArchiveRoot
"@
  $readmeText | Out-File -FilePath $readme -Encoding UTF8 -Force
  Log "Wrote README to $readme"

  if (Test-Path $buildOut) {
    Log "Published files (sample listing) at: $buildOut"
    Get-ChildItem $buildOut -Recurse | Sort-Object Length -Descending | Select-Object -First 10 | ForEach-Object {
      Log ("  " + $_.FullName + " (" + ($_.Length) + " bytes) - " + $_.LastWriteTime)
    }
  }

  Log "Prepare-Artifacts completed successfully."
  return 0

} catch {
  Write-Error "Error in Prepare-Artifacts: $($_.Exception.Message)"
  if ($_.Exception.InnerException) { Write-Error ("Inner: " + $_.Exception.InnerException.Message) }
  return 1
} finally {
  try {
    Log "Prepare-Artifacts cleanup: Shell PID: $scriptPid"

    $jobs = Get-Job -ErrorAction SilentlyContinue
    if ($jobs) {
      Log "Removing background jobs: $($jobs.Id -join ', ')"
      $jobs | Remove-Job -Force -ErrorAction SilentlyContinue
    }

    $events = Get-EventSubscriber -ErrorAction SilentlyContinue
    if ($events) {
      $ids = $events | ForEach-Object { $_.SourceIdentifier }
      Log "Unregistering event subscribers: $($ids -join ', ')"
      $events | ForEach-Object { Unregister-Event -SourceIdentifier $_.SourceIdentifier -ErrorAction SilentlyContinue }
    }

    Start-Sleep -Milliseconds 200

    [System.GC]::Collect()
    [System.GC]::WaitForPendingFinalizers()
    Log "Cleanup complete. Prepare-Artifacts finished at: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
  } catch {
    Log "Cleanup encountered an error: $($_.Exception.Message)"
  }
}