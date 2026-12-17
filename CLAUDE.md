# WacUI — instructions pour Claude Code

WacUI est un « shell » d'interface façon macOS pour Windows 11 : une **barre supérieure** (menu bar) et un **Dock**, qui remplacent visuellement la barre des tâches Windows.
Dépôt : https://github.com/Keidisos/WacUI — langue du code et des commits : anglais ; échanges avec l'utilisateur : français.

## Environnement
- Tu tournes **directement sur une VM Windows 11 de test**, dans VS Code, sur le même bureau que l'utilisateur. Shell : PowerShell (Git Bash disponible).
- WacUI s'affiche donc en direct sous les yeux de l'utilisateur, **par-dessus VS Code**. Lance l'application avec `tools/run-dev.ps1`, qui compile, arrête l'instance précédente puis démarre la nouvelle en arrière-plan sans bloquer ton terminal.
- Pour vérifier ton travail toi-même :
  - logs Serilog dans `%LOCALAPPDATA%\WacUI\logs`, à relire après chaque lancement ;
  - `tools/screenshot.ps1 [chemin]` capture l'écran en PNG (par défaut `.\artifacts\screen.png`), que tu peux ouvrir avec ton outil de lecture d'images pour contrôler le rendu. Le dossier `artifacts/` est dans `.gitignore`.
- Demande quand même une validation visuelle à l'utilisateur à la fin de chaque phase (animations, fluidité, interactions).
- Comme WacUI tourne sur l'environnement de dev de l'utilisateur, un bug peut gêner son travail : arrête WacUI (`tools/run-dev.ps1 -Stop`) dès que tu n'en as plus besoin pour un test.

## Stack (ne pas changer sans validation de l'utilisateur)
- C# / **.NET 10** (LTS), **WPF**, MVVM (CommunityToolkit.Mvvm), DI via Microsoft.Extensions.Hosting.
- Interop Win32 via **CsWin32** (P/Invoke générés) ; API WinRT via le TFM `net10.0-windows10.0.22621.0`.
- Audio : **NAudio** (Core Audio : volume, muet, périphérique de sortie).
- Tests : xUnit pour la logique (services, parsing des raccourcis, modèles).
- Packaging : `dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true`, puis **Inno Setup** (`installer/WacUI.iss`) → `WacUI-Setup.exe`.

## Structure cible
```
src/WacUI.App/          WPF : fenêtres TopBar, Dock, popups, App.xaml
src/WacUI.Core/         services (Audio, Power, Network, Bluetooth, Clock, Apps, Windows), modèles, interfaces
src/WacUI.Interop/      Win32/DWM/AppBar/Shell (CsWin32)
tests/WacUI.Core.Tests/
installer/WacUI.iss
tools/run-dev.ps1  tools/restore-taskbar.ps1  tools/screenshot.ps1
.github/workflows/build.yml  .github/workflows/release.yml
docs/
```

## Règles de sécurité système (impératives)
1. **La barre des tâches Windows doit toujours pouvoir être restaurée.** Restaure-la à la fermeture normale, sur `AppDomain.UnhandledException`, sur `Dispatcher.UnhandledException` et sur `SessionEnding`. Garde `tools/restore-taskbar.ps1` fonctionnel.
2. Ne modifie jamais le registre en dehors de `HKCU\Software\WacUI` et de la clé Run (démarrage auto, uniquement si l'utilisateur l'active).
3. Ne remplace pas `explorer.exe` comme shell. WacUI tourne **au-dessus** d'Explorer.
4. Pas de droits administrateur nécessaires à l'exécution.
5. Avant toute action destructive sur la VM (suppression de fichiers système, registre HKLM, redémarrage), demande d'abord à l'utilisateur.

## Points techniques clés
- **Réservation d'espace** : enregistre la TopBar comme AppBar (`SHAppBarMessage`, `ABE_TOP`) pour que les fenêtres maximisées ne passent pas dessous. Dock en bas : AppBar ou masquage automatique (réglable).
- **Barre des tâches Windows** : mode masqué automatique via `ABM_SETSTATE`, ou masquage de `Shell_TrayWnd` (et `Shell_SecondaryTrayWnd` sur les autres écrans) ; mémoriser l'état initial pour le restaurer.
- **Effet translucide** : `DwmSetWindowAttribute` → `DWMWA_SYSTEMBACKDROP_TYPE` (Acrylic), coins arrondis `DWMWA_WINDOW_CORNER_PREFERENCE` ; repli sur une couleur semi-opaque si indisponible.
- **DPI** : Per-Monitor V2. **Multi-écrans** : TopBar sur chaque écran (option), Dock sur l'écran principal.
- **Thème** : suivre le mode clair/sombre Windows (`AppsUseLightTheme`) et la couleur d'accent.
- Fenêtres de l'interface : `WS_EX_TOOLWINDOW` (pas d'entrée Alt+Tab), toujours au premier plan, aucune icône dans la barre des tâches.

## Fonctionnalités
**TopBar** — à gauche : logo/menu WacUI (À propos, Réglages, Verrouiller, Veille, Redémarrer, Éteindre, Se déconnecter) et nom de l'application au premier plan. À droite, de gauche à droite :
- Wi-Fi/Ethernet : état, SSID, liste des réseaux, connexion (`Windows.Devices.WiFi`, `NetworkInformation`) ; Bluetooth on/off (`Windows.Devices.Radios`) ; lien vers les Paramètres.
- Son : curseur de volume, muet, choix de la sortie audio.
- Batterie/alimentation : pourcentage, en charge, temps restant, mode d'alimentation (Économie/Équilibré/Performances), lien Options d'alimentation. Masqué automatiquement s'il n'y a pas de batterie (cas de la VM).
- Horloge (format configurable) → au clic, popup calendrier du mois avec navigation et jour courant mis en évidence.
- Centre de contrôle (optionnel, phase tardive) regroupant ces réglages.

**Dock**
- Applications épinglées : importées au premier lancement depuis `%APPDATA%\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar\*.lnk`, puis gérées par WacUI (ajout, retrait, réordonnancement par glisser-déposer, persistance JSON dans `%LOCALAPPDATA%\WacUI`).
- Applications en cours : `EnumWindows` (fenêtres visibles, non outil, avec propriétaire valide), point indicateur sous l'icône, clic = activer, réduire ou restaurer ; menu clic droit (Fermer, Épingler/Désépingler, nouvelle fenêtre).
- Bouton « Launchpad » : grille plein écran des applications du menu Démarrer (`%ProgramData%\Microsoft\Windows\Start Menu\Programs` + `%APPDATA%\Microsoft\Windows\Start Menu\Programs`, plus les applications UWP via `shell:AppsFolder`), avec recherche.
- Corbeille à droite. Effet de grossissement au survol (activable), info-bulles, animation de rebond au lancement.
- Extraction d'icônes en haute résolution (`IShellItemImageFactory`), avec cache.

## Façon de travailler
- Avance **phase par phase** (voir `docs/ROADMAP.md`). À la fin de chaque phase : build OK, tests OK, lancement via `run-dev.ps1`, logs relus, capture d'écran vérifiée, puis demande à l'utilisateur de valider visuellement.
- Commits petits et fréquents au format Conventional Commits (`feat(dock): …`, `fix(topbar): …`). Branche `main` protégée par la CI ; une branche `feat/<sujet>` par phase, fusionnée après validation.
- Mets à jour `README.md` et `docs/ROADMAP.md` au fil de l'avancement.
- Commandes utiles :
  - Build : `dotnet build -c Debug`
  - Tests : `dotnet test`
  - Lancer : `powershell -ExecutionPolicy Bypass -File tools/run-dev.ps1` — arrêter : `powershell -ExecutionPolicy Bypass -File tools/run-dev.ps1 -Stop`
  - Capture d'écran : `powershell -ExecutionPolicy Bypass -File tools/screenshot.ps1`
  - Secours : `powershell -ExecutionPolicy Bypass -File tools/restore-taskbar.ps1`
  - Installeur : `dotnet publish …` puis `& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" installer\WacUI.iss` (installation utilisateur sur la VM ; sinon `C:\Program Files (x86)\Inno Setup 6\ISCC.exe`)
  - Menu sans risque (verrouiller, veille, redémarrer… seulement journalisés) : `powershell -ExecutionPolicy Bypass -File tools/run-dev.ps1 -AppArgs '--dry-run-session'`
  - Crash simulé (Debug uniquement) : `powershell -ExecutionPolicy Bypass -File tools/run-dev.ps1 -AppArgs '--simulate-crash=ui'` (ou `thread`)
  - Notifications de test : `powershell -ExecutionPolicy Bypass -File tools/send-test-notification.ps1 -Count 3`
  - Progression et icône de superposition de test (pastilles du Dock) : `powershell -ExecutionPolicy Bypass -File tools/send-test-progress.ps1`
