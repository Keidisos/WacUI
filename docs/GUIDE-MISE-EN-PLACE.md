# WacUI — Guide de mise en place (tout dans la VM)

Objectif : développer WacUI directement dans une VM Windows 11, avec VS Code et Claude Code installés dessus. Le code est versionné sur GitHub (`Keidisos/WacUI`) et la livraison finale est un installeur `WacUI-Setup.exe`, à installer sur le PC principal.

```
VM Windows 11
 ├─ VS Code + extension Claude Code (+ CLI claude)
 ├─ .NET 8 SDK, Git, GitHub CLI, Inno Setup
 └─ WacUI lancé directement sur le bureau → tests en conditions réelles
        │ git push
        ▼
GitHub : Keidisos/WacUI ── GitHub Actions ──► WacUI-Setup.exe (Releases)
        │ téléchargement
        ▼
PC principal : installation finale
```

---

## 1. Créer la VM Windows 11

- Hyper-V, VMware ou VirtualBox. Prévois au moins 4 vCPU, 8 Go de RAM (12 à 16 Go, c'est plus confortable avec VS Code) et 80 Go de disque. Active le TPM virtuel et le Secure Boot (exigés par Windows 11).
- **Confort d'affichage** :
  - Hyper-V : active la **session avancée** (Paramètres Hyper-V → Stratégie de session avancée). Tu as alors le presse-papiers partagé et la résolution adaptée à ta fenêtre.
  - VMware : installe les **VMware Tools**. VirtualBox : installe les **Additions invité**.
- Si possible, mets la VM en plein écran sur un écran dédié. WacUI doit être testé à une résolution réaliste.
- Crée ton compte utilisateur (administrateur), puis fais les mises à jour Windows.
- **Prends un snapshot « clean »** avant le premier lancement de WacUI. Le projet masque la barre des tâches Windows, et revenir au snapshot reste le moyen le plus sûr de réparer en cas de souci.

## 2. Installer les outils

Copie `setup-vm.ps1` dans la VM, puis lance-le dans un **PowerShell administrateur** :

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\setup-vm.ps1
```

Il installe VS Code, Git for Windows, GitHub CLI, le SDK .NET 8, Inno Setup et l'extension Claude Code pour VS Code.

Ensuite, dans un **PowerShell normal (non administrateur)**, installe la CLI Claude Code :

```powershell
irm https://claude.ai/install.ps1 | iex
# rouvrir le terminal, puis :
claude --version
claude doctor
```

Avec Git for Windows installé, Claude Code peut utiliser Git Bash en plus de PowerShell.

## 3. Se connecter à Claude Code

Ouvre VS Code, clique sur l'icône Claude (l'étoile orange en haut à droite d'un fichier ouvert), puis **Claude.ai subscription** (il faut un abonnement Pro, Max, Team…). Termine la connexion dans le navigateur. L'extension et la CLI partagent la même connexion.

## 4. GitHub : créer et lier le dépôt WacUI

Ton compte GitHub **Keidisos** est bien connecté et a les droits en écriture, mais **le dépôt WacUI n'existe pas encore**. Dans un terminal de la VM :

```powershell
git config --global user.name  "Keidisos"
git config --global user.email "<ton email GitHub>"
gh auth login            # GitHub.com → HTTPS → Login with a web browser
New-Item -ItemType Directory C:\dev -Force | Out-Null
cd C:\dev
gh repo create Keidisos/WacUI --private --clone --description "macOS-style top bar & dock for Windows 11"
cd WacUI
code .
```

Copie ensuite dans le dépôt :
- `CLAUDE.md` → à la racine ;
- `GUIDE-MISE-EN-PLACE.md` → dans `docs/` ;
- `setup-vm.ps1` → dans `tools/`.

Puis fais un premier commit et pousse-le : `git add . ; git commit -m "chore: project bootstrap" ; git push`.
Si tu préfères un dépôt public, remplace `--private` par `--public`.

## 5. Lancer Claude Code sur le projet

Dans VS Code (dossier `C:\dev\WacUI`), ouvre le panneau Claude Code, passe en **mode Plan** et colle le contenu de `PROMPT-INITIAL.md`. Valide ou ajuste le plan proposé, puis laisse Claude Code avancer phase par phase. Tu vois WacUI tourner en direct sur le bureau de la VM : valide chaque phase avant de passer à la suivante.

## 6. Filet de sécurité

WacUI tourne sur le même bureau que ton environnement de développement. Si quelque chose se passe mal (barre des tâches disparue, Dock figé) :
1. `Ctrl + Maj + Échap` → Gestionnaire des tâches → **Exécuter une nouvelle tâche** ;
2. tape `powershell -ExecutionPolicy Bypass -File C:\dev\WacUI\tools\restore-taskbar.ps1` (le script est créé par Claude Code dès la phase 0) ;
3. en dernier recours, relance `explorer.exe` depuis le même menu, ou restaure le snapshot.

Bonne pratique : prends un snapshot à la fin de chaque phase validée.

## 7. Livraison sur le PC principal

- Un tag `v1.0.0` poussé sur GitHub déclenche la CI, qui produit **`WacUI-Setup.exe`** (installeur Inno Setup, application .NET autonome, sans dépendance à installer) et l'attache à une **Release**.
- Teste d'abord l'installeur dans la VM à partir du snapshot « clean ».
- Puis télécharge-le depuis la page Releases du dépôt et installe-le sur ton PC principal. L'installeur propose « Lancer au démarrage de Windows », et la désinstallation restaure la barre des tâches.
