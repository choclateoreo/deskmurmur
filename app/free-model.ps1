# Guides you through getting a free AI that runs on this PC. The DeskMurmur box opens this.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$model = 'qwen3.5:4b'
$api = 'http://127.0.0.1:11434'
$folder = "$env:LOCALAPPDATA\Programs\Ollama"
$store = if ($env:OLLAMA_MODELS) { $env:OLLAMA_MODELS } else { "$HOME\.ollama" }

function Find-Ollama {
    $found = Get-Command ollama.exe -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($found) { return $found.Source }
    if (Test-Path "$folder\ollama.exe") { return "$folder\ollama.exe" }
}
function Test-Running { try { [void](Invoke-RestMethod "$api/api/version" -TimeoutSec 3); $true } catch { $false } }
function Start-Ollama($exe) {
    if (Test-Running) { return }
    $app = Join-Path (Split-Path $exe) 'ollama app.exe'  # the one with an icon by the clock, which also starts with Windows
    if (Test-Path $app) { Start-Process $app } else { Start-Process $exe serve -WindowStyle Hidden }
    for ($i = 0; $i -lt 30 -and -not (Test-Running); $i++) { Start-Sleep 1 }
    if (-not (Test-Running)) { throw "Ollama didn't start. Open Ollama from the Start menu, then try again." }
}
function Test-Model {  # any that the box can use, not the ones that run on the internet
    @((Invoke-RestMethod "$api/api/tags").models | Where-Object { $_ -and $_.name -notmatch 'cloud|^deskmurmur:' -and -not $_.remote_host -and (-not $_.capabilities -or $_.capabilities -contains 'tools') }).Count -gt 0
}
function Assert-Space($needs) {  # GB needed for each folder, added up when they are on the same drive
    $needs.GetEnumerator() | Group-Object { [IO.Path]::GetPathRoot($_.Key) } | ForEach-Object {
        $gb = ($_.Group | Measure-Object Value -Sum).Sum
        $free = [math]::Round(([IO.DriveInfo]$_.Name).AvailableFreeSpace / 1GB, 1)
        if ($free -lt $gb) { throw "Drive $($_.Name) has $free GB free, and this needs about $gb GB. Free up some space, then try again." }
    }
}

try {
    Write-Host "A free AI on this PC`n" -ForegroundColor Cyan
    $ollama = Find-Ollama
    if ($ollama) { Start-Ollama $ollama }
    if (-not $ollama -or -not (Test-Model)) {
        Write-Host "It answers when your Claude plan has run out. It's slower than Claude and makes more mistakes.`n"
        Write-Host 'This will get:'
        $needs = @{ $store = 4 }
        if (-not $ollama) { $needs[$folder] = 5; Write-Host '  - Ollama, the free program that runs it (from ollama.com, needs about 5 GB)' }
        Write-Host "  - $model, the AI itself (3.3 GB download)"
        Write-Host "`nIt works best with a graphics card with 6 GB of memory or more. Without one it can be very slow."
        if ((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory -lt 7GB) { Write-Host 'This PC has less than 8 GB of memory, so it will probably not run well here.' -ForegroundColor Yellow }
        Assert-Space $needs
        if ((Read-Host "`nGet it now? (y/n)") -notmatch '^y') { return }

        if (-not $ollama) {
            if (-not (Get-Command winget -ErrorAction SilentlyContinue)) {
                Start-Process 'https://ollama.com/download/windows'
                [void](Read-Host "`nDownload and open the Windows installer on the page that opened. When it is done, press Enter here")
            } else {
                Write-Host "`n1. Installing Ollama. This takes a few minutes..."
                winget install --id Ollama.Ollama --exact --source winget --accept-source-agreements --accept-package-agreements
            }
            $ollama = Find-Ollama
            if (-not $ollama) { throw "Ollama wasn't installed. Get it from https://ollama.com/download, then try again." }
            Start-Ollama $ollama
        }
        Write-Host "`n2. Downloading the AI. If this stops halfway, start it again and it goes on from there..."
        & $ollama pull $model
        if ($LASTEXITCODE) { throw "The download didn't finish. Check your internet, then try again." }
    }
    Write-Host "`nDone. Go back to the DeskMurmur box and say yes to switch to it." -ForegroundColor Green
} catch {
    Write-Host "`n$($_.Exception.Message)" -ForegroundColor Red
}
[void](Read-Host "`nPress Enter to close this window")
