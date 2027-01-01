# Installs DeskMurmur for the current Windows user. No admin needed. Run it again to update or repair.
param([string]$App = "$HOME\DeskMurmur", [switch]$NoShortcuts)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'  # Windows PowerShell downloads very slowly while drawing a progress bar
$result = "$HOME\deskmurmur-setup.txt"  # tells Claude how it went, when Claude started this
$page = 'https://github.com/choclateoreo/deskmurmur#what-you-need'
$modelUrl = 'https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1'
# DeskMurmur runs on a Claude plan. With one of these set, Claude Code would say you're signed in and use (and bill) that instead.
Remove-Item Env:ANTHROPIC_API_KEY, Env:ANTHROPIC_AUTH_TOKEN, Env:ANTHROPIC_BASE_URL -ErrorAction SilentlyContinue  # for this window only
$models = @(  # the quick one listens for "Hey Claude", the better one hears requests
    @{ File = 'model.bin'; Name = 'ggml-tiny.en.bin'; MB = 78; Hash = '921e4cf8686fdd993dcd081a5da5b6c365bfde1162e72b08d75ac75289920b1f' }
    @{ File = 'base.bin'; Name = 'ggml-base.en.bin'; MB = 148; Hash = 'a03779c86df3323075f5e796cb2ce5029f00ec8869eee3fdfb897afe36c6d002' }
)

function Quietly([scriptblock]$command) {  # Windows PowerShell treats anything a program writes to stderr as a failure
    $ErrorActionPreference = 'Continue'
    try { & $command 2>$null } catch { }  # a broken program found on this PC must not stop the search for a good one
}
function Find-Python {  # the one for Intel and AMD, which also runs on an ARM PC: the app is built for it
    $check = "import sys,os,sysconfig,tkinter,winsound; d=sys.base_prefix; n='python%d%d.dll'%sys.version_info[:2]; ok=sys.version_info>=(3,9) and sysconfig.get_platform()=='win-amd64' and 'WindowsApps' not in d and os.path.exists(os.path.join(d,n)); print(ascii(d)[1:-1]+'|'+n if ok else '')"
    $places = @(Get-Command python -All -ErrorAction SilentlyContinue | Where-Object Source -notlike '*WindowsApps*' | ForEach-Object Source) +
        @(Get-ChildItem "$env:LOCALAPPDATA\Programs\Python\Python3*\python.exe", "$env:LOCALAPPDATA\Python\pythoncore-3*\python.exe", "$env:ProgramFiles\Python3*\python.exe" -ErrorAction SilentlyContinue | ForEach-Object FullName)
    foreach ($exe in $places) {
        $found = Quietly { & $exe -c $check }
        if ($found) { return [regex]::Unescape($found) }  # sent as plain ASCII, or an accented user name arrives garbled
    }
}
function Find-FFmpeg {  # needs version 8 or newer, built with Whisper
    $places = @(Get-Command ffmpeg -All -ErrorAction SilentlyContinue | ForEach-Object Source) +
        @(Get-Item -LiteralPath "$PSScriptRoot\ffmpeg.exe" -ErrorAction SilentlyContinue | ForEach-Object FullName) +
        @(Get-ChildItem "$App\ffmpeg.exe", "$env:LOCALAPPDATA\Microsoft\WinGet\Packages\Gyan.FFmpeg_*\*\bin\ffmpeg.exe" -ErrorAction SilentlyContinue | ForEach-Object FullName)
    foreach ($exe in $places) {
        if ((Quietly { & $exe -hide_banner -filters }) -match '\swhisper\s') { return $exe }
    }
}
function Find-Claude {
    $found = Get-Command claude.exe -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($found) { return $found.Source }
    if (Test-Path "$HOME\.local\bin\claude.exe") { return "$HOME\.local\bin\claude.exe" }
}
function Get-Missing {
    if (-not (Find-Python)) { 'Python 3.12' }
    if (-not (Find-FFmpeg)) { 'FFmpeg 8 or newer, full version' }
    if (-not (Find-Claude)) { 'Claude Code' }
}
function Stop-Missing {  # says what is missing, with a link to the downloads
    $names = @(Get-Missing)
    $text = "This PC is missing:`n`n- $($names -join "`n- ")`n`nGet it here, then open Install.cmd again:`n$page`n`nOpen that page now?"
    if ((New-Object -ComObject WScript.Shell).Popup($text, 0, 'DeskMurmur setup', 0x40014) -eq 6) { Start-Process $page }  # Yes/No, error icon, on top
    throw "Missing: $($names -join ', '). Get it at $page and open Install.cmd again."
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
    $needed = @(Get-Missing)
    if ($needed) {
        Write-Host 'These free programs are missing:'
        $needed | ForEach-Object { Write-Host "  - $_" }
        Write-Host "`ny = install them for me with winget, Microsoft's installer`nn = show me the download page"
        if ((Read-Host 'Install them now? (y/n)') -notmatch '^y' -or -not (Get-Command winget -ErrorAction SilentlyContinue)) { Stop-Missing }
        $ids = @{ Python = 'Python.Python.3.12'; FFmpeg = 'Gyan.FFmpeg'; Claude = 'Anthropic.ClaudeCode' }
        foreach ($name in $needed) {
            $kind = if ($name -like 'Python*') { '--architecture', 'x64' } else { @() }
            winget install --id $ids[($name -split ' ')[0]] --exact --source winget --accept-source-agreements --accept-package-agreements $kind
        }
        $env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')
        if (Get-Missing) { Stop-Missing }
    }
    $python = Find-Python; $ffmpeg = Find-FFmpeg; $claude = Find-Claude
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
    Get-ChildItem -LiteralPath "$PSScriptRoot\app" | Copy-Item -Destination $App -Force  # literal, the folder may have [1] in its name
    Copy-Item -LiteralPath "$PSScriptRoot\.claude-plugin\plugin.json" $App -Force  # its version is how the app knows when it is out of date
    Copy-Item -LiteralPath "$PSScriptRoot\live-screen\ocr\ocr.ps1" "$App\live-screen" -Force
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

    # 5. The speech models, checked against their known fingerprints
    foreach ($model in $models) {
        $file = "$App\$($model.File)"
        if (-not (Test-Path $file) -or (Get-FileHash $file).Hash -ne $model.Hash) {
            Write-Host "Downloading a speech model ($($model.MB) MB)..."
            Invoke-WebRequest "$modelUrl/$($model.Name)" -OutFile $file -UseBasicParsing
            if ((Get-FileHash $file).Hash -ne $model.Hash) { Remove-Item $file; throw 'A speech model did not download correctly. Run this again.' }
        }
    }

    # 6. Settings, keeping any you already have
    $settings = try { Get-Content "$App\settings.json" -Raw -Encoding utf8 | ConvertFrom-Json } catch { }
    if (-not $settings) { $settings = [pscustomobject]@{ wake = $true } }  # first install, or a damaged file
    if ($ffmpeg -eq "$PSScriptRoot\ffmpeg.exe") {  # keep it with the app, this folder may be deleted later
        Copy-Item -LiteralPath $ffmpeg $App -Force
        $ffmpeg = "$App\ffmpeg.exe"
    }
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
