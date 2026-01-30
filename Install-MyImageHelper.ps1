<#
Install-MyImageHelper.ps1
Interactive, robust installer for MYImageHelper (overwrite-ready).

Updated: ConfigBackupRoot default changed to use MyImageHelperCONFIG\backups
#>

param(
  [string]$PublishFolder = 'C:\Users\BillB\MyImageHelper\MyImageHelperBUILD\Artifacts\publish\win-x64',
  [string]$InstallFolder = 'C:\Program Files\MyImageHelper',
  [string]$ConfigBackupRoot = 'C:\Users\BillB\MyImageHelper\MyImageHelperCONFIG\backups',
  [switch]$Force,
  [switch]$TestRun,
  [string]$TestArgument = 'I:\Graphic\New TWST\SANDBOX\Casey Raye'
)

function Log([string]$m) {
  $s = ("[{0}] {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $m)
  Write-Host $s
}

function Ensure-Admin {
  $current = [Security.Principal.WindowsPrincipal] [Security.Principal.WindowsIdentity]::GetCurrent()
  if (-not $current.IsInRole([Security.Principal.WindowsBuiltinRole]::Administrator)) {
    Log "This script requires Administrator privileges. Relaunching as Administrator..."
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'powershell.exe'
    $args = "-NoProfile -ExecutionPolicy Bypass -File `"" + $MyInvocation.MyCommand.Definition + "`""
    if ($PSBoundParameters.ContainsKey('PublishFolder')) { $args += " -PublishFolder `"$PublishFolder`"" }
    if ($PSBoundParameters.ContainsKey('InstallFolder')) { $args += " -InstallFolder `"$InstallFolder`"" }
    if ($PSBoundParameters.ContainsKey('ConfigBackupRoot')) { $args += " -ConfigBackupRoot `"$ConfigBackupRoot`"" }
    if ($PSBoundParameters.ContainsKey('Force')) { $args += " -Force" }
    if ($PSBoundParameters.ContainsKey('TestRun')) { $args += " -TestRun" }
    if ($PSBoundParameters.ContainsKey('TestArgument')) { $args += " -TestArgument `"$TestArgument`"" }
    $psi.Arguments = $args
    $psi.Verb = 'runas'
    try {
      [System.Diagnostics.Process]::Start($psi) | Out-Null
    } catch {
      Write-Error "Failed to relaunch as Administrator: $($_.Exception.Message)"
    }
    Exit
  }
}

# Simple install lock to avoid concurrent installs
$lockFile = Join-Path $env:TEMP "MyImageHelperInstall.lock"

try {
  Ensure-Admin

  if (Test-Path $lockFile) {
    throw "Install lock present at $lockFile. Another install may be running. Remove the lock file to continue."
  }
  New-Item -Path $lockFile -ItemType File -Force | Out-Null

  Log "Starting install. PublishFolder: $PublishFolder"

  if (-not (Test-Path $PublishFolder)) { throw "Publish folder not found: $PublishFolder" }

  # locate exe in publish folder
  $exe = Get-ChildItem -Path $PublishFolder -Filter 'MYImageHelper.exe' -Recurse -File -ErrorAction SilentlyContinue | Select-Object -First 1
  if (-not $exe) { throw "MYImageHelper.exe not found under publish folder: $PublishFolder" }
  $exePath = $exe.FullName
  Log "Found executable in publish folder: $exePath"

  if (-not $Force) {
    $msg = @"
Install will:
 - Back up existing install (if present) to: $ConfigBackupRoot
 - Copy contents from: $PublishFolder
 - To install path: $InstallFolder

Proceed? (Y/N)
"@
    $response = Read-Host -Prompt $msg
    if ($response -notmatch '^[Yy]') { Log "User cancelled install."; Remove-Item -Path $lockFile -Force -ErrorAction SilentlyContinue; exit 0 }
  }

  # Stop running processes
  $running = Get-Process -Name MYImageHelper -ErrorAction SilentlyContinue
  if ($running) {
    $ids = ($running | ForEach-Object { $_.Id }) -join ', '
    Log "Stopping running MYImageHelper processes: $ids"
    $running | ForEach-Object { Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue }
    Start-Sleep -Seconds 1
  } else {
    Log "No running MYImageHelper processes found."
  }

  # Backup existing install (Move-Item with Copy fallback)
  if (Test-Path $InstallFolder) {
    New-Item -Path $ConfigBackupRoot -ItemType Directory -Force | Out-Null
    $ts = (Get-Date).ToString('yyyyMMdd_HHmmss')
    $bak = Join-Path $ConfigBackupRoot ("MyImageHelper_install_backup_$ts")
    Log "Backing up existing install: $InstallFolder -> $bak"
    try {
      Move-Item -Path $InstallFolder -Destination $bak -Force -ErrorAction Stop
      Log "Backup complete."
    } catch {
      Log "Warning: Move-Item backup failed: $($_.Exception.Message). Attempting Copy-Item fallback."
      try {
        Copy-Item -Path $InstallFolder -Destination $bak -Recurse -Force -ErrorAction Stop
        try { Remove-Item -Path $InstallFolder -Recurse -Force -ErrorAction SilentlyContinue } catch { Log "Warning: could not remove original install after copy backup: $($_.Exception.Message)" }
        Log "Backup via Copy-Item succeeded."
      } catch {
        throw "Failed to back up existing install (Move-Item and Copy-Item both failed): $($_.Exception.Message)"
      }
    }
  } else {
    Log "No existing install at $InstallFolder"
  }

  # Create install folder
  Log "Creating install folder: $InstallFolder"
  New-Item -Path $InstallFolder -ItemType Directory -Force | Out-Null

  # Robust copy: try robocopy, fallback to Copy-Item
  $source = (Get-Item $PublishFolder).FullName
  $dest = (Get-Item $InstallFolder).FullName

  if ($source.TrimEnd('\') -ieq $dest.TrimEnd('\')) {
    Log "Source and destination are the same. Skipping copy."
  } else {
    $robocopyPath = (Get-Command robocopy.exe -ErrorAction SilentlyContinue).Path
    $rcLog = Join-Path $env:TEMP ("robocopy_install_log_{0}.txt" -f (Get-Date -Format 'yyyyMMdd_HHmmss'))
    New-Item -Path (Split-Path $rcLog) -ItemType Directory -Force | Out-Null

    if ($robocopyPath) {
      Log "Attempting robocopy from '$source' to '$dest'. Log: $rcLog"
      # Quote source and destination so robocopy handles spaces
      $srcQuoted  = '"' + $source + '"'
      $destQuoted = '"' + $dest + '"'
      $rcArgs = @($srcQuoted, $destQuoted, '/MIR', '/COPY:DAT', '/R:2', '/W:2', '/V', '/TEE', "/LOG:$rcLog")
      try {
        $proc = Start-Process -FilePath $robocopyPath -ArgumentList $rcArgs -NoNewWindow -Wait -PassThru -ErrorAction Stop
        $rc = $proc.ExitCode
      } catch {
        $rc = 16
        Log "robocopy invocation failed: $($_.Exception.Message)"
      }
      Log "robocopy exit code: $rc"

      if ($rc -ge 8) {
        Log "robocopy returned a serious error (rc $rc). Attempting fallback Copy-Item. See robocopy log: $rcLog"
        try {
          Copy-Item -Path (Join-Path $PublishFolder '*') -Destination $InstallFolder -Recurse -Force -ErrorAction Stop
          Log "Fallback Copy-Item completed successfully."
        } catch {
          $tail = try { Get-Content $rcLog -ErrorAction SilentlyContinue | Select-Object -Last 60 | Out-String } catch { "<no robocopy log available>" }
          throw "Both robocopy (rc $rc) and fallback Copy-Item failed: $($_.Exception.Message)`nRobocopy log tail:`n$tail"
        }
      } else {
        Log "robocopy completed successfully (rc $rc)."
      }
    } else {
      Log "robocopy not available. Using Copy-Item fallback."
      Copy-Item -Path (Join-Path $PublishFolder '*') -Destination $InstallFolder -Recurse -Force
      Log "Copy-Item completed."
    }
  }

  # Verify installed exe exists after copy
  $installedExe = Join-Path $InstallFolder 'MYImageHelper.exe'
  if (-not (Test-Path $installedExe)) {
    $found = Get-ChildItem -Path $InstallFolder -Filter 'MYImageHelper.exe' -Recurse -File | Select-Object -First 1
    if ($found) { $installedExe = $found.FullName } else { throw "Installed EXE not found after copy." }
  }

  Log "Using installed exe for registry: $installedExe"

  # Ensure Users have ReadAndExecute on the install folder (SetAccessRule to avoid duplicates)
  try {
    $acl = Get-Acl -Path $InstallFolder
    $rule = New-Object System.Security.AccessControl.FileSystemAccessRule('Users','ReadAndExecute','ContainerInherit,ObjectInherit','None','Allow')
    $acl.SetAccessRule($rule)
    Set-Acl -Path $InstallFolder -AclObject $acl
    Log "Set ReadAndExecute ACL for 'Users' on $InstallFolder"
  } catch {
    Log "Warning: Failed to set ACLs: $($_.Exception.Message)"
  }

  # Use direct-exe registry command (avoid cmd.exe start)
  $cmdValue = '"' + $installedExe + '" "%V"'

  $bgKey = 'Registry::HKEY_CLASSES_ROOT\Directory\Background\shell\MyImageHelper'
  $bgCmd = "$bgKey\command"
  New-Item -Path $bgKey -Force | Out-Null
  Set-ItemProperty -Path $bgKey -Name '(Default)' -Value 'Open with MyImageHelper' -Type String -Force
  Set-ItemProperty -Path $bgKey -Name 'Icon' -Value $installedExe -Type String -Force
  New-Item -Path $bgCmd -Force | Out-Null
  Set-ItemProperty -Path $bgCmd -Name '(Default)' -Value $cmdValue -Type String -Force

  $dirKey = 'Registry::HKEY_CLASSES_ROOT\Directory\shell\MyImageHelper'
  $dirCmd = "$dirKey\command"
  New-Item -Path $dirKey -Force | Out-Null
  Set-ItemProperty -Path $dirKey -Name '(Default)' -Value 'Open with MyImageHelper' -Type String -Force
  New-Item -Path $dirCmd -Force | Out-Null
  Set-ItemProperty -Path $dirCmd -Name '(Default)' -Value $cmdValue -Type String -Force

  try {
    Set-ItemProperty -Path 'Registry::HKEY_CLASSES_ROOT\SystemFileAssociations\image\shell\MyImageHelper\command' -Name '(Default)' -Value $cmdValue -Type String -Force -ErrorAction SilentlyContinue
    Set-ItemProperty -Path 'Registry::HKEY_CLASSES_ROOT\*\shell\MyImageHelper\command' -Name '(Default)' -Value $cmdValue -Type String -Force -ErrorAction SilentlyContinue
  } catch {
    Log "Warning: could not set some file-association registry keys: $($_.Exception.Message)"
  }

  Log "Registry context-menu entries created."

  # Create uninstall helper
  $uninstallPath = Join-Path $InstallFolder 'Uninstall-MyImageHelper.ps1'
  $uninstallText = @"
# Uninstall-MyImageHelper.ps1
# Run as Administrator to remove installation and registry entries created by Install-MyImageHelper.ps1

Stop-Process -Name MYImageHelper -ErrorAction SilentlyContinue

Remove-Item -Path 'Registry::HKEY_CLASSES_ROOT\Directory\Background\shell\MyImageHelper' -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -Path 'Registry::HKEY_CLASSES_ROOT\Directory\shell\MyImageHelper' -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -Path 'Registry::HKEY_CLASSES_ROOT\SystemFileAssociations\image\shell\MyImageHelper' -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -Path 'Registry::HKEY_CLASSES_ROOT\*\shell\MyImageHelper' -Recurse -Force -ErrorAction SilentlyContinue

Write-Output 'Registry entries removed. Now remove installed files manually or delete this folder as needed.'
"@
  $uninstallText | Out-File -FilePath $uninstallPath -Encoding UTF8 -Force
  Log "Wrote uninstall helper to: $uninstallPath"

  Log "Installation complete. Installed files are at: $InstallFolder"

  if ($TestRun) {
    Log "Launching installed exe for quick validation (via PowerShell wrapper): $installedExe"
    try {
      $cmd = "& '$installedExe' '$TestArgument'"
      $psArgs = @('-NoProfile','-ExecutionPolicy','Bypass','-WindowStyle','Normal','-Command',$cmd)
      Start-Process -FilePath 'powershell.exe' -ArgumentList $psArgs -WorkingDirectory (Split-Path $installedExe -Parent) -PassThru -ErrorAction Stop | Out-Null
      Log "TestRun launched via PowerShell wrapper."
    } catch {
      Log "TestRun failed to start: $($_.Exception.Message)"
    }
  }

  Log "Done. Please restart Explorer (log off/on) if context menu doesn't appear immediately."

} catch {
  $rcLog = Join-Path $env:TEMP 'robocopy_install_log.txt'
  $tail = try { Get-Content $rcLog -ErrorAction SilentlyContinue | Select-Object -Last 60 | Out-String } catch { "" }
  Write-Error "Error during install: $($_.Exception.Message)"
  if ($_.Exception.InnerException) { Write-Error ("Inner: " + $_.Exception.InnerException.Message) }
  if ($tail) { Write-Error "Robocopy log tail:`n$tail" }
  Remove-Item -Path $lockFile -Force -ErrorAction SilentlyContinue
  exit 1
} finally {
  Remove-Item -Path $lockFile -Force -ErrorAction SilentlyContinue
}