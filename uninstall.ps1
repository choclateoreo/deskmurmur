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
# Claude Code keeps its chats in a folder named after the one it ran in, with a - for every other sign.
$base = if ($env:CLAUDE_CONFIG_DIR) { $env:CLAUDE_CONFIG_DIR } else { "$HOME\.claude" }
$chats = "$base\projects\$($app -replace '[^a-zA-Z0-9]', '-')"
if (Test-Path -LiteralPath $chats) {
    "`nClaude Code still has the chats from DeskMurmur: what it heard, and the text it read from your screen. They are in`n$chats"
    $answer = try { Read-Host 'Delete those too? (y/n)' } catch { 'n' }  # no window to ask in
    if ($answer -match '^y') { Remove-Item -LiteralPath $chats -Recurse -Force; 'The chats are deleted.' } else { 'The chats stay there.' }
}
