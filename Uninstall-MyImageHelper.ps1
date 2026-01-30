# Uninstall-MyImageHelper.ps1
# Run as Administrator to remove installation and registry entries created by Install-MyImageHelper.ps1

# Stop the app if running
Stop-Process -Name MYImageHelper -ErrorAction SilentlyContinue

# Remove context-menu / association registry keys (no error if missing)
Remove-Item -Path 'Registry::HKEY_CLASSES_ROOT\Directory\Background\shell\MyImageHelper' -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -Path 'Registry::HKEY_CLASSES_ROOT\Directory\shell\MyImageHelper' -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -Path 'Registry::HKEY_CLASSES_ROOT\SystemFileAssociations\image\shell\MyImageHelper' -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -Path 'Registry::HKEY_CLASSES_ROOT\*\shell\MyImageHelper' -Recurse -Force -ErrorAction SilentlyContinue

Write-Output 'Registry entries removed. Now remove installed files manually or delete this folder as needed.'