# Removes DeskMurmur. Python, FFmpeg and Claude Code stay, because other programs may use them.
$app = "$HOME\DeskMurmur"
$quit = $null
if ([Threading.EventWaitHandle]::TryOpenExisting('DeskMurmurQuit', [ref]$quit)) { [void]$quit.Set(); Start-Sleep 3 }
for ($i = 0; $i -lt 40 -and (Get-Process DeskMurmur, ClaudeLiveScreen -ErrorAction SilentlyContinue | Where-Object Path -like "$app\*"); $i++) { Start-Sleep -Milliseconds 250 }
foreach ($folder in 'Programs', 'Startup') { Remove-Item "$([Environment]::GetFolderPath($folder))\DeskMurmur.lnk" -ErrorAction SilentlyContinue }
$installed = (Test-Path "$app\DeskMurmur.exe", "$app\live-screen\ClaudeLiveScreen.exe", "$app\model.bin", "$app\base.bin") -contains $true  # not just any folder with this name
if ($installed) { Remove-Item $app -Recurse -Force -ErrorAction SilentlyContinue }
Remove-Item "$HOME\deskmurmur-setup.txt" -ErrorAction SilentlyContinue
if ($installed -and (Test-Path $app)) { "Some files in $app are still in use. Quit DeskMurmur, then run this again."; exit 1 }
'DeskMurmur is removed.'
