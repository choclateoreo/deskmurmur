# Installs DeskMurmur for the current Windows user. No admin needed. Run it again to update or repair.
param([string]$App = "$HOME\DeskMurmur", [switch]$NoShortcuts)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'  # Windows PowerShell downloads very slowly while drawing a progress bar
$result = "$HOME\deskmurmur-setup.txt"  # tells Claude how it went, when Claude started this
$modelUrl = 'https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/ggml-tiny.en.bin'
$modelHash = '921e4cf8686fdd993dcd081a5da5b6c365bfde1162e72b08d75ac75289920b1f'

function Quietly([scriptblock]$command) {  # Windows PowerShell treats anything a program writes to stderr as a failure
    $ErrorActionPreference = 'Continue'
    & $command 2>$null
}
function Find-Python {
    $check = "import sys,os,tkinter,winsound; d=sys.base_prefix; n='python%d%d.dll'%sys.version_info[:2]; ok=sys.version_info>=(3,9) and sys.maxsize>2**32 and 'WindowsApps' not in d and os.path.exists(os.path.join(d,n)); print(d+'|'+n if ok else '')"
    $places = @(Get-Command python -All -ErrorAction SilentlyContinue | Where-Object Source -notlike '*WindowsApps*' | ForEach-Object Source) +
        @(Get-ChildItem "$env:LOCALAPPDATA\Programs\Python\Python3*\python.exe", "$env:ProgramFiles\Python3*\python.exe" -ErrorAction SilentlyContinue | ForEach-Object FullName)
    foreach ($exe in $places) {
        $found = Quietly { & $exe -c $check }
        if ($found) { return $found }
    }
}
function Find-FFmpeg {  # needs version 8 or newer, built with Whisper
    $places = @(Get-Command ffmpeg -All -ErrorAction SilentlyContinue | ForEach-Object Source) +
        @(Get-ChildItem "$env:LOCALAPPDATA\Microsoft\WinGet\Packages\Gyan.FFmpeg_*\*\bin\ffmpeg.exe" -ErrorAction SilentlyContinue | ForEach-Object FullName)
    foreach ($exe in $places) {
        if ((Quietly { & $exe -hide_banner -filters }) -match '\swhisper\s') { return $exe }
    }
}
function Find-Claude {
    $found = Get-Command claude.exe -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($found) { return $found.Source }
    if (Test-Path "$HOME\.local\bin\claude.exe") { return "$HOME\.local\bin\claude.exe" }
}
function Get-SignedIn { [bool]((Quietly { & $claude auth status } | Out-String) -match '"loggedIn":\s*true') }
function Build([string[]]$options) {
    & $csc /nologo /optimize+ $options
    if ($LASTEXITCODE) { throw 'Windows could not build the app. The lines above say why.' }
}
function Find-Reference([string]$file) {
    $name = [IO.Path]::GetFileNameWithoutExtension($file)
    $match = @("$net\$file", "$net\WPF\$file") + @(Get-ChildItem "$env:windir\Microsoft.NET\assembly\GAC_MSIL\$name\*\$file" -ErrorAction SilentlyContinue | ForEach-Object FullName) |
        Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $match) { throw "$file is missing. Turn on .NET Framework 4.8 in 'Turn Windows features on or off'." }
    "/r:$match"
}

try {
    Set-Content $result 'RUNNING'
    Write-Host "DeskMurmur setup`n" -ForegroundColor Cyan

    # 1. Programs it needs
    $needed = [ordered]@{}
    if (-not (Find-Python)) { $needed['Python.Python.3.12'] = 'Python 3.12' }
    if (-not (Find-FFmpeg)) { $needed['Gyan.FFmpeg'] = 'FFmpeg (turns your voice into text on your PC)' }
    if (-not (Find-Claude)) { $needed['Anthropic.ClaudeCode'] = "Claude Code (Anthropic's own program, which signs in to your account)" }
    if ($needed.Count) {
        Write-Host 'These free programs are needed and will be installed with winget, from Microsoft''s package list:'
        $needed.Values | ForEach-Object { Write-Host "  - $_" }
        if ((Read-Host 'Install them now? (y/n)') -notmatch '^y') { throw 'Setup was cancelled. Nothing was installed.' }
        if (-not (Get-Command winget -ErrorAction SilentlyContinue)) { throw 'winget is missing. Install "App Installer" from the Microsoft Store, then run this again.' }
        foreach ($id in $needed.Keys) { winget install --id $id --exact --source winget --accept-source-agreements --accept-package-agreements }
        $env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')
    }
    $python = Find-Python; $ffmpeg = Find-FFmpeg; $claude = Find-Claude
    foreach ($item in @(@($python, 'Python 3.9 or newer from python.org'), @($ffmpeg, 'FFmpeg 8 or newer with Whisper'), @($claude, 'Claude Code'))) {
        if (-not $item[0]) { throw "$($item[1]) could not be found. Install it, then run this again." }
    }
    $pythonFolder, $pythonDll = $python -split '\|'

    # 2. Your Claude account. Claude Code does the sign-in itself, this never sees your password.
    if (-not (Get-SignedIn)) {
        Write-Host "`nSign in to your Claude account in the browser window that opens." -ForegroundColor Cyan
        & $claude auth login
        if (-not (Get-SignedIn)) { throw 'You are not signed in to Claude yet. Run this again to retry.' }
    }

    # 3. Close a running copy so its files can be replaced
    function Get-Running { Get-Process DeskMurmur, ClaudeLiveScreen -ErrorAction SilentlyContinue | Where-Object Path -like "$App\*" }
    $quit = $null
    if ((Get-Running) -and [Threading.EventWaitHandle]::TryOpenExisting('DeskMurmurQuit', [ref]$quit)) { [void]$quit.Set() }
    for ($i = 0; $i -lt 40 -and (Get-Running); $i++) { Start-Sleep -Milliseconds 250 }

    # 4. Files, built on this PC from the source in this folder
    Write-Host "`nBuilding the app..."
    New-Item -ItemType Directory -Force "$App\live-screen" | Out-Null
    Copy-Item "$PSScriptRoot\app\*" $App -Force
    Copy-Item "$PSScriptRoot\live-screen\ocr\ocr.ps1" "$App\live-screen" -Force
    $net = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
    $csc = "$net\csc.exe"
    if (-not (Test-Path $csc)) { throw "Turn on .NET Framework 4.8 in 'Turn Windows features on or off', then run this again." }
    $references = 'System.Drawing.dll', 'UIAutomationClient.dll', 'UIAutomationTypes.dll', 'WindowsBase.dll' | ForEach-Object { Find-Reference $_ }
    Build (@('/target:exe', "/out:$App\live-screen\ClaudeLiveScreen.exe") + $references + "$PSScriptRoot\live-screen\src\*.cs")
    $source = (Get-Content "$App\DeskMurmur.cs" -Raw).Replace('PYTHON_FOLDER', $pythonFolder).Replace('PYTHON_DLL', $pythonDll)
    Set-Content "$App\DeskMurmur.cs" $source -Encoding utf8
    Build @('/target:winexe', '/platform:x64', "/win32icon:$App\icon.ico", "/out:$App\DeskMurmur.exe", "$App\DeskMurmur.cs")
    try {  # faster text recognition; without it ocr.ps1 does the same job more slowly
        $references = @('System.Runtime.WindowsRuntime.dll', 'System.Runtime.dll', 'System.Runtime.InteropServices.WindowsRuntime.dll' | ForEach-Object { Find-Reference $_ }) +
            @(Get-ChildItem "$env:windir\System32\WinMetadata\*.winmd" | ForEach-Object { "/r:$($_.FullName)" })
        Build (@('/target:library', "/out:$App\live-screen\ClaudeLiveScreen.Ocr.dll") + $references + "$PSScriptRoot\live-screen\ocr\OcrWinRT.cs") | Out-Null
    } catch { Write-Host 'Using the slower text recognition.' }

    # 5. The speech model, checked against its known fingerprint
    $model = "$App\model.bin"
    if (-not (Test-Path $model) -or (Get-FileHash $model).Hash -ne $modelHash) {
        Write-Host 'Downloading the speech model (78 MB)...'
        Invoke-WebRequest $modelUrl -OutFile $model -UseBasicParsing
        if ((Get-FileHash $model).Hash -ne $modelHash) { Remove-Item $model; throw 'The speech model did not download correctly. Run this again.' }
    }

    # 6. Settings, keeping any you already have
    $settings = if (Test-Path "$App\settings.json") { Get-Content "$App\settings.json" -Raw -Encoding utf8 | ConvertFrom-Json } else { [pscustomobject]@{ wake = $true } }
    $settings | Add-Member ffmpeg $ffmpeg -Force
    $settings | ConvertTo-Json | Set-Content "$App\settings.json" -Encoding utf8

    # 7. Shortcuts
    if (-not $NoShortcuts) {
        $folders = @([Environment]::GetFolderPath('Programs'))
        $startup = [Environment]::GetFolderPath('Startup')
        if ((Test-Path "$startup\DeskMurmur.lnk") -or (Read-Host "`nStart it with Windows, listening for `"Hey Claude`"? (y/n)") -match '^y') { $folders += $startup }
        foreach ($folder in $folders) {
            $link = (New-Object -ComObject WScript.Shell).CreateShortcut("$folder\DeskMurmur.lnk")
            $link.TargetPath = "$App\DeskMurmur.exe"
            if ($folder -eq $startup) { $link.Arguments = '--background' }
            $link.WorkingDirectory = $App
            $link.Save()
        }
        Start-Process "$App\DeskMurmur.exe"
    }
    Set-Content $result 'DONE'
    Write-Host "`nDone. Say `"Hey Claude`" and what you want, or press Ctrl+Alt+T." -ForegroundColor Green
} catch {
    Set-Content $result "FAILED: $($_.Exception.Message)"
    Write-Host "`n$($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
