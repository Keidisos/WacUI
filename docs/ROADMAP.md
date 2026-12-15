# WacUI — Roadmap

| Phase | Sujet | État |
|---|---|---|
| 0 | Squelette (solution, logs, scripts, CI) | ✅ terminée (PR #1) |
| 1 | TopBar de base | 🚧 en validation (`feat/phase-1`) |
| 2 | Indicateurs système | ⏳ |
| 3 | Dock | ⏳ |
| 4 | Launchpad et intégration | ⏳ |
| 5 | Réglages et finitions | ⏳ |
| 6 | Livraison (`WacUI-Setup.exe`) | ⏳ |

## Environnement de la VM (constaté au démarrage)
- .NET SDK 8.0.428, GitHub CLI connecté (scopes `repo`, `workflow`).
- Inno Setup 6.7.3 installé **en portée utilisateur** : `%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe`.
- Dépôt rendu **public** pour pouvoir protéger `main` : PR obligatoire et check CI « Build & test » requis sur une branche à jour, force-push interdit. Les commits utilisent l'adresse GitHub noreply (`git config user.email` local au dépôt).
- VirtualBox, adaptateur graphique « VirtualBox Graphics Adapter (WDDM) » : DWM n'y rend ni la transparence Acrylic ni les coins arrondis (la barre des tâches Windows y est elle-même opaque). Les effets translucides se vérifient sur le PC principal.
- Un seul écran 1920×1080 à 96 DPI, pas de batterie. Batterie, Wi-Fi, multi-écrans et DPI élevé ne sont testables qu'en partie dans la VM (fournisseurs factices, réglage de mise à l'échelle, puis tests sur le PC principal).

## Processus pour chaque phase
Branche `feat/phase-N` → commits Conventional Commits → `dotnet build` et `dotnet test` verts → `tools/run-dev.ps1` → relecture des logs → capture d'écran vérifiée → arrêt de WacUI → push et PR → résumé + liste des tests manuels → validation visuelle de l'utilisateur → merge. Mise à jour de `README.md` et de ce fichier.

---

## Phase 0 — Squelette
- Solution `WacUI.sln` : `src/WacUI.App` (WPF, exécutable `WacUI.exe`), `src/WacUI.Core`, `src/WacUI.Interop` (CsWin32), `tests/WacUI.Core.Tests` (xUnit). TFM `net8.0-windows10.0.22621.0`.
- `Directory.Build.props` (Nullable, warnings traités comme des erreurs en CI) et `Directory.Packages.props` (versions NuGet centralisées).
- Generic Host + DI, CommunityToolkit.Mvvm, Serilog → `%LOCALAPPDATA%\WacUI\logs\wacui-AAAAMMJJ.log` (rotation quotidienne, 7 jours).
- Fondations de sécurité : instance unique (mutex), handlers `Dispatcher`/`AppDomain`/`SessionEnding` qui appellent `ITaskbarGuard.Restore()` (sans effet jusqu'à la Phase 4), arrêt propre via l'événement nommé `Local\WacUI.Shutdown`. Les exceptions de tâches non observées sont seulement journalisées (elles ne sont pas fatales en .NET). En Debug, `--simulate-crash=ui|thread` permet de vérifier ce filet de sécurité.
- `app.manifest` : DPI Per-Monitor V2.
- Fenêtre témoin : pastille « WacUI · Phase 0 » en haut au centre (`WS_EX_TOOLWINDOW`, toujours au premier plan, clic droit → Quitter).
- Scripts : `tools/run-dev.ps1 [-Stop]`, `tools/restore-taskbar.ps1 [-RestartExplorer]`, `tools/screenshot.ps1 [chemin]`.
- `.gitignore`, `README.md`, `.github/workflows/build.yml` (build + tests sur `windows-latest`).

## Phase 1 — TopBar de base
- Fenêtre TopBar enregistrée comme AppBar (`SHAppBarMessage` ABM_NEW/QUERYPOS/SETPOS, `ABE_TOP`), gestion de `ABN_POSCHANGED` et `ABN_FULLSCREENAPP` (se masquer quand une application passe en plein écran).
- Backdrop Acrylic (`DWMWA_SYSTEMBACKDROP_TYPE`), repli sur une couleur semi-opaque ; thème clair/sombre + couleur d'accent, avec suivi en direct.
- À gauche : menu WacUI (À propos, Réglages (désactivé jusqu'à la Phase 5), Verrouiller, Veille, Redémarrer, Éteindre, Se déconnecter, Quitter WacUI), avec confirmation pour Redémarrer, Éteindre et Se déconnecter ; nom de l'application au premier plan via `SetWinEventHook(EVENT_SYSTEM_FOREGROUND)`, piloté par événements.
- À droite : horloge (format configurable, minuteur aligné sur la minute) → popup calendrier (navigation entre les mois, jour courant mis en évidence).
- Tests : format de l'horloge, génération de la grille du calendrier.

**Réalisé**
- AppBar en haut de l'écran principal (28 px × DPI), ré-ancrage sur `ABN_POSCHANGED`, `WM_DISPLAYCHANGE` et `WM_DPICHANGED`, masquage pendant les applications plein écran (le bureau, signalé à tort comme plein écran, est ignoré). Explorer libère l'espace réservé immédiatement, même si WacUI est tué.
- Acrylic via l'API documentée `DWMWA_SYSTEMBACKDROP_TYPE` ; la barre reçoit `WM_NCACTIVATE(TRUE)` pour garder l'apparence active. Repli opaque si « Effets de transparence » est désactivé. ⚠ À vérifier sur le PC principal : si la barre reste opaque (fenêtre jamais active), il faudra choisir entre garder ce rendu et utiliser `SetWindowCompositionAttribute`, une API **non documentée**.
- Thème clair/sombre et accent suivis en direct (`UISettings.ColorValuesChanged` + `WM_SETTINGCHANGE`).
- Menu WacUI (À propos, Réglages désactivé, Suspendre l'activité, Redémarrer…, Éteindre…, Verrouiller l'écran, Se déconnecter…, Quitter WacUI) ; confirmation pour Redémarrer/Éteindre/Se déconnecter. Actions via `LockWorkStation`, `SetSuspendState`, `ExitWindowsEx` (privilège `SeShutdownPrivilege` du compte standard, sans droits admin). `--dry-run-session` les journalise sans les exécuter.
- Nom de l'application au premier plan : description du fichier (`FileVersionInfo`), titre de la fenêtre pour les applications Store.
- Horloge configurable dans `%LOCALAPPDATA%\WacUI\settings.json` (`Use24Hour`, `ShowSeconds`, `ShowWeekday`, `ShowDate`, `CustomFormat`), relue au démarrage ; recalée après un changement d'heure ou une sortie de veille.
- Popup calendrier (date du jour, navigation, retour au mois courant), Échap ferme les popups (à valider à la main).
- Mesures : 0 % CPU au repos, ~107 Mo de working set en Debug.

## Phase 2 — Indicateurs système (un popup chacun)
- **Son** (NAudio CoreAudio) : volume, muet, choix de la sortie ; notifications de changement, sans polling.
- **Réseau** : `NetworkInformation.NetworkStatusChanged`, Wi-Fi via `Windows.Devices.WiFi` (scan, liste, connexion), Ethernet ; Bluetooth via `Windows.Devices.Radios` ; liens vers `ms-settings:`.
- **Batterie / alimentation** : `PowerManager` (pourcentage, charge, temps restant), masqué sans batterie ; mode d'alimentation.
- Option de dev `--fake-providers` : fournisseurs factices (batterie, Wi-Fi) pour contrôler le rendu dans la VM.
- ⚠ Décisions à prendre avec l'utilisateur au début de la phase :
  1. *Mode d'alimentation* : le sélecteur Économie / Équilibré / Performances de Windows 11 repose sur `PowerGetEffectiveOverlayScheme` / `PowerSetActiveOverlayScheme` (powrprof.dll), qui ne sont **pas documentées**. Alternatives documentées : les plans d'alimentation (`PowerSetActiveScheme`) ou un simple lien vers les Paramètres.
  2. *Scan Wi-Fi* : depuis Windows 11 24H2, une application de bureau a besoin de l'autorisation « Localisation » pour lister les réseaux. Repli : afficher l'état seulement et ouvrir `ms-settings:network-wifi`.

## Phase 3 — Dock
- Applications épinglées : import au premier lancement depuis `User Pinned\TaskBar\*.lnk`, puis persistance dans `%LOCALAPPDATA%\WacUI\dock.json` ; ajout, retrait, réordonnancement par glisser-déposer.
- Applications en cours : `EnumWindows` au démarrage, puis mises à jour par événements (`SetWinEventHook` / `RegisterShellHookWindow`) ; regroupement par AppUserModelID (applications UWP hébergées par `ApplicationFrameHost`) ; point indicateur ; clic = activer, réduire ou restaurer ; menu clic droit (Fermer, Épingler/Désépingler, Nouvelle fenêtre).
- Icônes haute résolution (`IShellItemImageFactory`) avec cache.
- Grossissement au survol (activable), info-bulles, rebond au lancement.
- Corbeille : état vide/plein (`SHQueryRecycleBin`), ouverture, Vider, dépôt de fichiers.
- Dock flottant en bas, centré.
- Tests : import des `.lnk`, persistance JSON, règles de filtrage des fenêtres.

## Phase 4 — Launchpad et intégration
- 📸 **Prendre un snapshot de la VM avant de commencer.**
- Launchpad : grille plein écran (Start Menu ProgramData + AppData, applications UWP via `shell:AppsFolder`), recherche, Échap pour fermer.
- Masquage de la barre des tâches Windows : état initial sauvegardé dans `HKCU\Software\WacUI`, `ABM_SETSTATE` (auto-hide), masquage de `Shell_TrayWnd` / `Shell_SecondaryTrayWnd`, ré-application après un redémarrage d'Explorer (`TaskbarCreated`), restauration garantie. ⚠ À confirmer avec l'utilisateur : combinaison auto-hide et `ShowWindow(SW_HIDE)`, une approche répandue mais non officielle.
- Multi-écrans (une TopBar par écran, en option ; Dock sur l'écran principal), changements de DPI et d'écran à chaud (`WM_DPICHANGED`, `WM_DISPLAYCHANGE`).
- `WacUI.exe --restore-taskbar` (réutilisé par l'installeur).

## Phase 5 — Réglages et finitions
- Fenêtre Réglages : position et taille du Dock, grossissement, masquage automatique, format de l'heure, TopBar sur tous les écrans, démarrage avec Windows (clé `HKCU\...\Run`, seulement si l'utilisateur l'active). Persistance dans `%LOCALAPPDATA%\WacUI\settings.json`.
- Animations ; performances : RAM < 150 Mo, CPU au repos ≈ 0 % (pas de polling, cache d'icônes borné). Mesure avec `tools/perf.ps1`.

## Phase 6 — Livraison
- `dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true`.
- `installer/WacUI.iss` : installation par utilisateur **sans droits admin** (`PrivilegesRequired=lowest`, `{localappdata}\Programs\WacUI`), raccourci dans le menu Démarrer, tâche optionnelle « Lancer au démarrage de Windows », désinstallation qui ferme WacUI, lance `--restore-taskbar` et supprime la clé Run.
- `.github/workflows/release.yml` : sur un tag `v*` → version tirée du tag, publication, ISCC, puis GitHub Release avec `WacUI-Setup.exe` attaché.
- Sans signature de code, SmartScreen affichera un avertissement au premier lancement.
