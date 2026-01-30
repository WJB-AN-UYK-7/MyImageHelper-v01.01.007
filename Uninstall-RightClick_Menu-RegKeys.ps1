# Uninstall-RightClick_Menu-RegKeys.ps1
# Run as Administrator to remove installation registry entries created by Install-MyImageHelper.ps1.
# This does not delete installed files automatically; review before removing.

Stop-Process -Name MYImageHelper -ErrorAction SilentlyContinue

# Remove context-menu keys (safe even if they don't exist)
Remove-Item -Path 'Registry::HKEY_CLASSES_ROOT\Directory\Background\shell\MyImageHelper' -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -Path 'Registry::HKEY_CLASSES_ROOT\Directory\shell\MyImageHelper' -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -Path 'Registry::HKEY_CLASSES_ROOT\SystemFileAssociations\image\shell\MyImageHelper' -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -Path 'Registry::HKEY_CLASSES_ROOT\*\shell\MyImageHelper' -Recurse -Force -ErrorAction SilentlyContinue

Write-Output 'Registry entries removed. Now remove installed files manually or delete this folder as needed.'