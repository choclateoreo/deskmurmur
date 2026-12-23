# Removes DeskMurmur. Python, FFmpeg and Claude Code stay, because other programs may use them.
$app = "$HOME\DeskMurmur"
$quit = $null
if ([Threading.EventWaitHandle]::TryOpenExisting('DeskMurmurQuit', [ref]$quit)) { [void]$quit.Set(); Start-Sleep 3 }
foreach ($folder in 'Programs', 'Startup') { Remove-Item "$([Environment]::GetFolderPath($folder))\DeskMurmur.lnk" -ErrorAction SilentlyContinue }
if (Test-Path "$app\DeskMurmur.exe") { Remove-Item $app -Recurse -Force }
Remove-Item "$HOME\deskmurmur-setup.txt" -ErrorAction SilentlyContinue
'DeskMurmur is removed.'
