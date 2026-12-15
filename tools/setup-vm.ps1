<#
  WacUI - preparation de la VM Windows 11 (developpement directement dans la VM).
  Clic droit > "Executer avec PowerShell", ou depuis un terminal :
    powershell -ExecutionPolicy Bypass -File .\setup-vm.ps1
  Le script demande lui-meme les droits administrateur si besoin.
#>

# --- Auto-elevation : relance le script en administrateur si necessaire ---
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
           ).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Write-Host "Relance en administrateur..." -ForegroundColor Yellow
    Start-Process powershell.exe -Verb RunAs -ArgumentList @(
        '-NoProfile', '-ExecutionPolicy', 'Bypass', '-NoExit', '-File', "`"$PSCommandPath`""
    )
    exit
}

$ErrorActionPreference = 'Stop'
try {
    Write-Host "== Outils de developpement ==" -ForegroundColor Cyan
    $pkgs = @(
        @{ Id = 'Microsoft.VisualStudioCode'; Scope = 'machine' },
        @{ Id = 'Git.Git' },
        @{ Id = 'GitHub.cli' },
        @{ Id = 'Microsoft.DotNet.SDK.8' },
        @{ Id = 'JRSoftware.InnoSetup' }
    )
    foreach ($p in $pkgs) {
        Write-Host "-> $($p.Id)" -ForegroundColor Gray
        $wingetArgs = @('install', '--id', $p.Id, '-e', '--accept-source-agreements', '--accept-package-agreements')
        if ($p.Scope) { $wingetArgs += @('--scope', $p.Scope) }
        winget @wingetArgs
        # winget renvoie un code non nul si le paquet est deja installe : on continue quand meme
    }

    # Recharger le PATH pour trouver 'code' sans rouvrir le terminal
    $env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' +
                [Environment]::GetEnvironmentVariable('Path', 'User')

    Write-Host "== Extensions VS Code ==" -ForegroundColor Cyan
    $exts = 'anthropic.claude-code', 'ms-dotnettools.csdevkit', 'ms-dotnettools.csharp'
    foreach ($e in $exts) { code --install-extension $e --force }

    New-Item -ItemType Directory -Path 'C:\dev' -Force | Out-Null

    Write-Host ""
    Write-Host "Termine. Etapes suivantes :" -ForegroundColor Green
    Write-Host " 1. Dans un PowerShell NON admin : irm https://claude.ai/install.ps1 | iex"
    Write-Host " 2. Ouvrir VS Code, se connecter a Claude Code (icone Claude, 'Claude.ai subscription')."
    Write-Host " 3. gh auth login   puis   cd C:\dev; gh repo create Keidisos/WacUI --private --clone"
    Write-Host " 4. Prendre un snapshot de la VM avant le premier lancement de WacUI."
    Write-Host ""
    Write-Host "Note : les extensions VS Code sont installees pour le compte qui lance ce script." -ForegroundColor Yellow
}
catch {
    Write-Host ""
    Write-Host "ERREUR : $($_.Exception.Message)" -ForegroundColor Red
    Write-Host $_.ScriptStackTrace -ForegroundColor DarkGray
}
finally {
    Write-Host ""
    Read-Host "Appuie sur Entree pour fermer"
}
