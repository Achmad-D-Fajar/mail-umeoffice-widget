param(
    [switch]$SkipStartMenu
)

$repoRoot = Split-Path -Parent $PSScriptRoot
$exePath = Join-Path $repoRoot "src\RetroInboxWidget\bin\Release\net8.0-windows10.0.19041.0\RetroInboxWidget.exe"

if (-not (Test-Path $exePath)) {
    throw "Could not find built executable at $exePath. Run 'dotnet build RetroInboxWidget.sln --configuration Release' first."
}

$shell = New-Object -ComObject WScript.Shell
$workingDir = Split-Path -Parent $exePath

$desktopPath = [Environment]::GetFolderPath("Desktop")
$desktopShortcutPath = Join-Path $desktopPath "Retro Inbox.lnk"
$desktopShortcut = $shell.CreateShortcut($desktopShortcutPath)
$desktopShortcut.TargetPath = $exePath
$desktopShortcut.WorkingDirectory = $workingDir
$desktopShortcut.IconLocation = "$exePath,0"
$desktopShortcut.Description = "Retro Inbox Widget (Gmail + UM E-Office)"
$desktopShortcut.Save()
Write-Output "Created Desktop shortcut: $desktopShortcutPath"

if (-not $SkipStartMenu) {
    $programsPath = [Environment]::GetFolderPath("Programs")
    $startShortcutPath = Join-Path $programsPath "Retro Inbox.lnk"
    $startShortcut = $shell.CreateShortcut($startShortcutPath)
    $startShortcut.TargetPath = $exePath
    $startShortcut.WorkingDirectory = $workingDir
    $startShortcut.IconLocation = "$exePath,0"
    $startShortcut.Description = "Retro Inbox Widget (Gmail + UM E-Office)"
    $startShortcut.Save()
    Write-Output "Created Start Menu shortcut: $startShortcutPath"
}
