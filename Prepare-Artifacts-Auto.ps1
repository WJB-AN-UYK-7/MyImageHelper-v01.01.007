<#
Prepare-Artifacts-Auto.ps1
Non-interactive variant of Prepare-Artifacts for automated builds / CI.

Key behaviors:
 - Separates human AppVersion from timestamped build folder names.
 - Writes InformationalVersion for AppVersion (safe free-form).
 - Only sets numeric AssemblyVersion/FileVersion when -SetAssemblyVersions is requested and AppVersion normalizes to 4-segment numeric.
 - Archives existing Artifacts to an archive root with label prefixed by "v" when AppVersion present.
 - Creates versioned build folders and a stable publish location: Artifacts\publish\<RID>
#>

param(
  [string]$ProjectRoot = 'C:\Users\BillB\MyImageHelper\MyImageHelperBUILD',
  [string]$ArtifactsRelative = 'Artifacts',
  [string]$ArchiveRoot = 'C:\Users\BillB\MyImageHelper\MyImageHelperARCHIVE',
  [string]$AppVersion = '',                # Human readable release version (e.g. "01.01.004"). Optional.
  [switch]$Purge,
  [switch]$PublishNow,
  [string]$PublishRID = 'win-x64',
  [string]$PublishFramework = 'net8.0-windows',
  [switch]$PromoteToPublish,
  [switch]$SetAssemblyVersions,            # Attempt to set numeric assembly/file versions (only if AppVersion normalizes)
  [string]$DotNetPath = 'dotnet'
)

function Log {
  param([string]$m)
  $s = ("[{0}] {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $m)
  Write-Host $s
}

function Normalize-VersionToFourSegments {
  param([string]$v)
  if (-not $v) { return $null }
  # Keep only digits and dots
  $clean = ($v -replace '[^0-9.]','').Trim('.')
  if (-not $clean) { return $null }
  $parts = $clean.Split('.') | ForEach-Object {
    if ($_ -match '^[0]+$') { '0' } else { $_.TrimStart('0'); if ($_ -eq '') { '0' } else { $_.TrimStart('0') } }
  }
  while ($parts.Length -lt 4) { $parts += '0' }
  $parts = $parts[0..3]
  $norm = $parts -join '.'
  if ($norm -match '^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$') { return $norm } else { return $null }
}

try {
  Log "Prepare-Artifacts-Auto starting"

  try {
    $ProjectRoot = (Resolve-Path -Path $ProjectRoot -ErrorAction Stop).ProviderPath
  } catch {
    throw "ProjectRoot not found or invalid: $ProjectRoot"
  }
  $ArtifactsPath = Join-Path $ProjectRoot $ArtifactsRelative

  $resolvedArchiveRoot = (Resolve-Path -Path $ArchiveRoot -ErrorAction SilentlyContinue)
  if ($resolvedArchiveRoot) { $ArchiveRoot = $resolvedArchiveRoot.ProviderPath }
  else { $ArchiveRoot = (Join-Path (Split-Path $ProjectRoot -Parent) 'MyImageHelperARCHIVE') }

  $timestamp = Get-Date -Format 'yyyyMMdd_HHmmss'
  $appVerSanitized = ''
  if ($AppVersion -and $AppVersion.Trim().Length -gt 0) {
    $appVerSanitized = ($AppVersion -replace '[\\/:*?"<>|]','_').Trim()
  }

  if ($appVerSanitized) {
    $versionedName = "$appVerSanitized" + "_" + $timestamp
    $archiveLabel = "v$appVerSanitized"
  } else {
    $versionedName = $timestamp
    $archiveLabel = $timestamp
  }

  Log "ProjectRoot: $ProjectRoot"
  Log "ArtifactsPath: $ArtifactsPath"
  Log "ArchiveRoot: $ArchiveRoot"
  Log "AppVersion (sanitized): $appVerSanitized"
  Log "Timestamp: $timestamp"
  Log "Versioned folder name: $versionedName"
  Log "Archive label: $archiveLabel"
  Log "Purge: $($Purge.IsPresent)  PublishNow: $($PublishNow.IsPresent)"

  if ($PublishNow) {
    $dotnetCmd = (Get-Command $DotNetPath -ErrorAction SilentlyContinue).Path
    if (-not $dotnetCmd) { throw "dotnet CLI not found at '$DotNetPath'. Install .NET SDK or supply correct -DotNetPath." }
    Log "dotnet CLI found: $dotnetCmd"
  }

  $running = Get-Process -Name MYImageHelper -ErrorAction SilentlyContinue
  if ($running) {
    $ids = ($running | ForEach-Object { $_.Id }) -join ', '
    Log "Stopping running MYImageHelper processes: $ids"
    $running | ForEach-Object { Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue }
    Start-Sleep -Seconds 1
  } else {
    Log "No running MYImageHelper processes found."
  }

  if (Test-Path $ArtifactsPath) {
    if ($Purge) {
      Log "Purging existing Artifacts at $ArtifactsPath"
      Remove-Item -Path $ArtifactsPath -Recurse -Force -ErrorAction Stop
      Log "Purge complete."
    } else {
      New-Item -Path $ArchiveRoot -ItemType Directory -Force | Out-Null
      $bak = Join-Path $ArchiveRoot ("Artifacts_backup_${archiveLabel}_$timestamp")
      if (Test-Path $bak) { $bak = $bak + "_" + (Get-Date -Format 'fff') }
      Log "Archiving existing Artifacts to: $bak"
      Move-Item -Path $ArtifactsPath -Destination $bak -Force
      Log "Archive complete."
    }
  } else {
    Log "No existing Artifacts folder to archive/purge."
  }

  # Create predictable folder layout
  $buildVersionFolder = Join-Path $ArtifactsPath ("build\$versionedName\$PublishFramework")
  $buildVersionRIDFolder = Join-Path $buildVersionFolder $PublishRID
  $publishStable = Join-Path $ArtifactsPath ("publish\$PublishRID")
  $installFolder = Join-Path $ArtifactsPath 'install'

  $dirsToCreate = @(
    $ArtifactsPath,
    (Join-Path $ArtifactsPath 'build'),
    $buildVersionFolder,
    $buildVersionRIDFolder,
    (Join-Path $ArtifactsPath 'publish'),
    $publishStable,
    $installFolder
  )

  foreach ($d in $dirsToCreate) {
    if (-not (Test-Path $d)) {
      New-Item -Path $d -ItemType Directory -Force | Out-Null
      Log "Created: $d"
    } else {
      Log "Exists: $d"
    }
  }

  # Ensure Assets folder exists under ProjectRoot
  $assetsRoot = Join-Path $ProjectRoot 'Assets'
  $assetsVersionFolder = Join-Path $assetsRoot 'MyImageHelper Version'
  if (-not (Test-Path $assetsVersionFolder)) {
    New-Item -Path $assetsVersionFolder -ItemType Directory -Force | Out-Null
    Log "Created assets folder: $assetsVersionFolder"
  } else {
    Log "Assets folder exists: $assetsVersionFolder"
  }

  # Optionally run dotnet publish into the versioned build folder
  if ($PublishNow) {
    $publishOutput = $buildVersionFolder

    # Build msbuild property arguments (InformationalVersion always safe)
    $msbuildProps = @()
    $informationalVersion = if ($appVerSanitized) { $appVerSanitized } else { $timestamp }
    $msbuildProps += "/p:InformationalVersion=$informationalVersion"

    # If user asked for numeric assembly/file versions, only attempt to set them when AppVersion exists and normalizes
    if ($SetAssemblyVersions) {
      if (-not $appVerSanitized) {
        Log "Warning: -SetAssemblyVersions requested but no AppVersion supplied. Skipping AssemblyVersion/FileVersion."
      } else {
        $norm = Normalize-VersionToFourSegments -v $appVerSanitized
        if ($norm) {
          Log "Normalized version for assembly/file metadata: $norm"
          $msbuildProps += "/p:Version=$norm"
          $msbuildProps += "/p:AssemblyVersion=$norm"
          $msbuildProps += "/p:FileVersion=$norm"
        } else {
          Log "Warning: Could not normalize AppVersion '$appVerSanitized' to numeric 4-segment form. Skipping AssemblyVersion/FileVersion; InformationalVersion will still be set."
        }
      }
    }

    # Ensure project file exists
    $csproj = Join-Path $ProjectRoot 'MYImageHelper.csproj'
    if (-not (Test-Path $csproj)) {
      throw "Project file not found at expected location: $csproj"
    }

    # Build argument array for dotnet publish
    $args = @('publish', $csproj, '-c', 'Release', '-f', $PublishFramework, '-r', $PublishRID, '-o', $publishOutput)
    if ($msbuildProps.Count -gt 0) { $args += $msbuildProps }

    Log "Running dotnet publish (this may take a while)..."
    Log "dotnet $($args -join ' ')"

    & $DotNetPath @args
    $exit = $LASTEXITCODE
    if ($exit -ne 0) {
      throw "dotnet publish failed with exit code $exit. Check the dotnet output above for details."
    }
    Log "dotnet publish completed successfully. Output written to: $publishOutput"

    # Verify published EXE exists
    $exeCandidate = Get-ChildItem -Path $publishOutput -Filter 'MYImageHelper.exe' -File -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $exeCandidate) {
      Log "Warning: No MYImageHelper.exe found in publish output at: $publishOutput"
    } else {
      Log "Published EXE found: $($exeCandidate.FullName)"
    }
  }

  # Optionally promote the build to the stable publish location (clean copy)
  if ($PublishNow -and $PromoteToPublish) {
    Log "Promoting build output from `"$buildVersionFolder`" to stable publish location `"$publishStable`" (clean copy)."
    # Remove existing contents of stable publish location
    if (Test-Path $publishStable) {
      try {
        Get-ChildItem -Path $publishStable -Force | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
      } catch {
        Log "Warning: could not fully empty publish stable folder: $($_.Exception.Message)"
      }
    }
    Copy-Item -Path (Join-Path $buildVersionFolder '*') -Destination $publishStable -Recurse -Force
    Log "Promotion complete. Stable publish folder: $publishStable"
  }

  # Write README into Artifacts
  $readme = Join-Path $ArtifactsPath 'README.txt'
  $readmeText = @"
Artifacts prepared on: $(Get-Date -Format 'u')
AppVersion (if supplied): $appVerSanitized
Timestamp: $timestamp
Versioned folder: $versionedName

Structure created:
- build\<VersionedName>\$PublishFramework\         (versioned build/publish output)
- build\<VersionedName>\$PublishFramework\$PublishRID\ (RID-specific native runtime files)
- publish\$PublishRID\                       (stable publish location for installer)
- install\                                   (optional staging)
- Assets\MyImageHelper Version\              (project assets placeholder)

Archive moved to: $ArchiveRoot (if existed)
"@
  $readmeText | Out-File -FilePath $readme -Encoding utf8 -Force
  Log "Wrote README to $readme"

  Log "Prepare-Artifacts-Auto completed successfully."
} catch {
  Write-Error "ERROR: $($_.Exception.Message)"
  if ($_.Exception.InnerException) { Write-Error ("Inner: " + $_.Exception.InnerException.Message) }
  exit 1
} finally {
  Log "Script finished."
}