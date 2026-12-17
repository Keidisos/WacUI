# WacUI — Roadmap

| Phase | Sujet | État |
|---|---|---|
| 0 | Squelette (solution, logs, scripts, CI) | ✅ terminée (PR #1) |
| 1 | TopBar de base | ✅ terminée (PR #2) |
| 2 | Indicateurs système | ✅ terminée (PR #3) |
| 3 | Dock | ✅ terminée (PR #4) |
| 4 | Launchpad et intégration | ✅ terminée (PR #5) |
| 4b | Zone de notification dans la TopBar | ✅ terminée (PR #6) |
| 5 | Réglages et finitions | ✅ terminée (PR #7, #8) |
| 5b | Effet verre (Acrylic de Windows) | ✅ (PR #9) |
| 5c | Centre de notifications | ✅ (PR #10) |
| 5d | Disposition de la TopBar (3 zones, glisser-déposer) | ✅ (PR #11) |
| 5e | Menu Alimentation séparé du menu W | ✅ (PR #12) |
| 5f | Centre de contrôle | ✅ (PR #13) |
| 5g | Dock : aperçu des fenêtres au survol | ✅ (PR #14) |
| 5h | Dock : badges (notifications, progression) | ✅ (PR #15) |
| 5i | Launchpad : menu contextuel (clic droit) | ✅ (PR #16) |
| 5j | Dock : piles (Téléchargements) | ✅ (PR #17, #18) |
| 5k | Réglages : intensité du flou et opacité du fond | ✅ (PR #19) |
| 6 | Livraison (`WacUI-Setup.exe`) | ✅ (PR #20, v1.0.0) |
| 6a | Retours sur le PC principal (multi-écrans, luminosité, son, Wi-Fi, Bluetooth) | ✅ (PR #21, v1.0.1) |
| 7 | Audit de sécurité et de performance ([docs/AUDIT.md](AUDIT.md)) | ✅ (PR #22, v1.1.0) |
| 8 | Migration vers .NET 10 LTS | ✅ (PR #23, v1.1.0) |
| 9 | Dock : « Fin de tâche » dans le menu clic droit | ✅ (PR #24, v1.1.1) |

## Environnement de la VM (constaté au démarrage)
- .NET SDK 8.0.428, GitHub CLI connecté (scopes `repo`, `workflow`). Depuis la phase 8 : SDK .NET 10.0.405 installé au niveau système (winget), à côté du SDK 8.
- Inno Setup 6.7.3 installé **en portée utilisateur** : `%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe`.
- Dépôt rendu **public** pour pouvoir protéger `main` : PR obligatoire et check CI « Build & test » requis sur une branche à jour, force-push interdit. Les commits utilisent l'adresse GitHub noreply (`git config user.email` local au dépôt).
- VirtualBox, adaptateur graphique « VirtualBox Graphics Adapter (WDDM) » : sans accélération 3D, DWM n'y rend ni la transparence Acrylic ni les coins arrondis. Depuis l'effet verre, la VM tourne en **VBoxSVGA avec accélération 3D** (256 Mo) : Direct3D 11.1, coins arrondis et Acrylic flouté rendus par DWM. WPF dessine alors avec la carte graphique : ~63 Mo privés au repos au lieu de ~40 (mesuré à l'identique sur `main`, sans l'effet verre).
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
- Décisions prises avec l'utilisateur au début de la phase :
  1. *Mode d'alimentation* : API **non documentée** `PowerGetEffectiveOverlayScheme` / `PowerSetActiveOverlayScheme` (powrprof.dll), celle du sélecteur des Paramètres. Les changements sont suivis par l'API documentée `PowerRegisterForEffectivePowerModeNotifications`. Si l'API manque, ou si le plan actif n'est pas « Utilisation normale » (Windows ignore alors le mode), le sélecteur est masqué et seul le lien vers les Paramètres reste.
  2. *Scan Wi-Fi* : l'état et le réseau connecté sont toujours affichés ; l'autorisation « Localisation » n'est demandée qu'à l'ouverture de la liste des réseaux. En cas de refus, le panneau l'explique et propose un lien vers `ms-settings:privacy-location`.
  3. *Changement de sortie audio* : interface COM **non documentée** `IPolicyConfig` (comme EarTrumpet ou SoundSwitch). En cas d'échec, un message renvoie vers les réglages du son.

**Réalisé**
- Ordre à droite : Bluetooth, réseau, son, batterie, horloge (Bluetooth séparé du réseau à la demande de l'utilisateur). Un seul panneau ouvert à la fois ; Échap ferme le panneau.
- **Son** : icône selon le niveau (muet, 0 à 3 ondes), molette sur l'icône = ±2 %, panneau avec bouton muet, curseur de volume, liste des sorties (coche sur la sortie active), lien « Réglages du son… ». Synchronisation dans les deux sens par notifications Core Audio (`IAudioEndpointVolumeCallback`, `IMMNotificationClient`), sans polling.
- **Réseau** : icône Ethernet, Wi-Fi (4 niveaux sur un éventail estompé) ou hors ligne ; panneau Wi-Fi (interrupteur, liste triée et dédoublonnée, cadenas, saisie du mot de passe en ligne, message « Mot de passe incorrect »), Ethernet (nom et état), liens vers les Paramètres. Le mot de passe ne passe ni par un binding ni par les logs.
- **Bluetooth** : icône à part (estompée quand la radio est coupée), panneau avec interrupteur, état et lien « Réglages Bluetooth… ». Masqué sans adaptateur Bluetooth.
- **Batterie** : pourcentage et batterie dessinée en XAML (rouge ≤ 20 % sur batterie, verte et éclair en charge), panneau avec état, temps restant, source, mode d'alimentation, lien « Options d'alimentation… ». Masquée sans batterie.
- `--fake-providers` simule batterie, Wi-Fi (mot de passe des réseaux protégés : `wacui1234`) et Bluetooth ; le son et le mode d'alimentation restent réels.
- Vérifié dans la VM : volume, muet et synchro inverse (contrôlés avec Core Audio) ; les trois modes d'alimentation appliqués (clé `ActiveOverlayAcPowerScheme`), puis retour à Équilibré ; `IPolicyConfig` accepte un vrai périphérique et refuse proprement un identifiant invalide. La VM n'ayant ni Wi-Fi, ni Bluetooth, ni batterie, ni seconde sortie audio, ces parties réelles restent à tester sur le PC principal.

## Phase 3 — Dock
- Applications épinglées : import au premier lancement depuis `User Pinned\TaskBar\*.lnk`, puis persistance dans `%LOCALAPPDATA%\WacUI\dock.json` ; ajout, retrait, réordonnancement par glisser-déposer.
- Applications en cours : `EnumWindows` au démarrage, puis mises à jour par événements (`SetWinEventHook`) ; regroupement par AppUserModelID (applications UWP hébergées par `ApplicationFrameHost`) ; point indicateur ; clic = activer, réduire ou restaurer ; menu clic droit (Fermer, Épingler/Désépingler, Nouvelle fenêtre).
- Icônes haute résolution (`IShellItemImageFactory`) avec cache.
- Grossissement au survol (activable), info-bulles, rebond au lancement.
- Corbeille : état vide/plein (`SHQueryRecycleBin`), ouverture, Vider, dépôt de fichiers.
- Dock flottant en bas, centré.
- Tests : import des `.lnk`, persistance JSON, règles de filtrage des fenêtres.
**Réalisé**
- Fenêtre transparente (« layered »), non activable et toujours au premier plan, centrée en bas de l'écran principal. Seule la bande de l'étagère est réservée comme AppBar (`ABE_BOTTOM`), donc les fenêtres maximisées s'arrêtent au-dessus ; les icônes grossies et les étiquettes débordent au-dessus sans gêner, car les pixels transparents laissent passer les clics. Tant que la barre des tâches Windows est visible (jusqu'à la Phase 4), le Dock se place au-dessus d'elle.
- Épingles importées une seule fois depuis la barre des tâches (raccourcis `.lnk` lus avec `IShellLinkW`, AppUserModelID compris), puis gérées dans `%LOCALAPPDATA%\WacUI\dock.json` (écriture atomique, copie `.invalid` si le fichier est abîmé).
- Applications ouvertes : `EnumWindows` avec les règles d'Alt+Tab plus `DWMWA_CLOAKED`, mis à jour par `SetWinEventHook` (création, destruction, affichage, titre, cloak, réduction ; les déplacements ne sont suivis que pour le mode chevauchement), regroupées par AppUserModelID (fenêtre, sinon processus empaqueté comme Windows Terminal), sinon par exécutable. `RegisterShellHookWindow` (« not intended for general use ») n'est pas utilisé.
- Clic : lancer si l'application n'est pas ouverte ; sinon l'activer (et la restaurer si réduite) ; si elle est déjà au premier plan, passer à sa fenêtre suivante, ou la réduire s'il n'y en a qu'une. Rebond pendant le lancement.
- Clic droit : Nouvelle fenêtre / Ouvrir, Garder dans le Dock / Retirer du Dock, Fermer la ou les fenêtres (`WM_CLOSE`, l'application peut demander d'enregistrer).
- Glisser-déposer : réordonner les épingles (en direct, Échap annule), sortir une icône du Dock pour la retirer, déposer un `.exe` ou un `.lnk` pour l'épingler, déposer des fichiers sur la corbeille pour les y envoyer (annulable dans l'Explorateur).
- Corbeille : icône vide/pleine de Windows, surveillance des dossiers `$Recycle.Bin` de l'utilisateur (sans polling), ouverture, « Vider la corbeille… » avec la confirmation de Windows.
- Icônes via `IShellItemImageFactory` sur un thread STA dédié, cache mémoire. Grossissement en cosinus autour du pointeur, mesuré sur la disposition au repos pour que les icônes ne « fuient » pas ; activable dans `settings.json` (`Dock.IconSize`, `Dock.Magnification`, `Dock.MagnifiedSize`).
- `tools/screenshot.ps1` capture désormais avec `CAPTUREBLT` : sans ce drapeau, une fenêtre « layered » comme le Dock apparaissait dans un état ancien (icônes non grossies).
- Mesures (Debug) : ~16 ms de CPU sur 15 s au repos, ~150 Mo de working set (à réduire en Phase 5).

**Reprise après les premiers retours**
- Dock plus petit par défaut (icônes 40 DIP, grossies à 64).
- Fluidité : la fenêtre du Dock ne fait plus toute la largeur de l'écran. Elle est juste assez large pour la rangée grossie au maximum (`DockGeometry`, calculée dans Core et partagée avec le panneau) et redimensionnée quand des icônes arrivent ou partent. Les icônes sont demandées à leur taille grossie (64 px à 100 %) plutôt qu'en 256 px, ce qui allège la mise à l'échelle à chaque image.
- Glisser-déposer : les applications ouvertes non épinglées se déplacent aussi (les déposer dans le Dock les y garde). La souris est capturée dès l'appui, pour qu'un geste rapide qui quitte l'icône ne soit plus perdu. Le retrait est décidé d'après la position du pointeur au moment du dépôt, et non plus d'après `DragLeave`. Une icône épinglée est atténuée quand la lâcher la retirerait.
- **Mode chevauchement** (par défaut, `TopBar.AutoHide` et `Dock.AutoHide`) :
  - chaque barre reste affichée tant qu'aucune fenêtre ne la recouvre et glisse hors de l'écran dès qu'une fenêtre la chevauche ;
  - elle revient quand le pointeur reste ~200 ms sur son bord d'écran, et repart ~350 ms après que le pointeur l'a quittée ;
  - les deux barres sont indépendantes ;
  - aucune réservation d'espace : l'AppBar reste enregistrée uniquement pour les notifications du shell (applications plein écran) ;
  - la logique est dans une machine à états pure et testée (`AutoHidePolicy`) ;
  - la position des fenêtres (`DWMWA_EXTENDED_FRAME_BOUNDS`) est relue sur `EVENT_OBJECT_LOCATIONCHANGE`, la réduction et la restauration, au plus toutes les 80 ms ; le pointeur est suivi par les événements curseur du même hook, sans polling ni hook souris bas niveau ;
  - mesure : 0 ms de CPU sur 15 s au repos.
- Reporté en Phase 4, à la demande de l'utilisateur : animation de réduction vers l'icône du Dock (`RegisterShellHookWindow` + `HSHELL_GETMINRECT`, API « not intended for general use »), dans un module isolé et désactivable.
- À faire plus tard : fond Acrylic du Dock (impossible sur une fenêtre layered ; il faudrait une seconde fenêtre derrière l'étagère).


## Phase 4 — Launchpad et intégration
- Launchpad : grille plein écran (Start Menu ProgramData + AppData, applications UWP via `shell:AppsFolder`), recherche, Échap pour fermer.
- Masquage de la barre des tâches Windows : état initial sauvegardé dans `HKCU\Software\WacUI`, `ABM_SETSTATE` (auto-hide), masquage de `Shell_TrayWnd` / `Shell_SecondaryTrayWnd`, ré-application après un redémarrage d'Explorer (`TaskbarCreated`), restauration garantie.
- Multi-écrans (une TopBar par écran, en option ; Dock sur l'écran principal), changements de DPI et d'écran à chaud (`WM_DPICHANGED`, `WM_DISPLAYCHANGE`).
- `WacUI.exe --restore-taskbar` (réutilisé par l'installeur).

**Réalisé**
- 📸 Snapshot de la VM pris avant de commencer.
- **Barre des tâches Windows** (méthode validée avec l'utilisateur : auto-hide + `ShowWindow(SW_HIDE)`, approche répandue mais non officielle) :
  - le réglage « masquer automatiquement » d'origine est lu (`ABM_GETSTATE`) et sauvegardé dans `HKCU\Software\WacUI\TaskbarInitialAutoHide` avant tout changement ; une valeur déjà présente (WacUI tué au lancement précédent) n'est pas écrasée ;
  - auto-hide activé (`ABM_SETSTATE`), puis `Shell_TrayWnd` et chaque `Shell_SecondaryTrayWnd` masqués ;
  - restauration (réglage d'origine, fenêtres réaffichées, valeur effacée) à la fermeture, sur exception non gérée, à la fin de session, et par `WacUI.exe --restore-taskbar` ou `tools/restore-taskbar.ps1` ;
  - si Windows réaffiche la barre, le hook WinEvent existant la remasque (regroupement sur 300 ms, au plus 10 fois en 30 s pour ne jamais boucler) ; après un redémarrage d'Explorer (`TaskbarCreated`), la barre est remasquée et les AppBars réenregistrées ;
  - réglage `Taskbar.HideWindowsTaskbar` (true par défaut) ; logique dans `TaskbarGuard` (Core), testée avec des doubles.
- **Launchpad** : bouton à gauche du Dock, panneau ancré au-dessus du Dock qui l'a ouvert, comme le menu Démarrer de Windows 11 (demande de l'utilisateur ; d'abord en plein écran), avec la grille des applications de `shell:AppsFolder` (raccourcis du menu Démarrer et applications Store, ~80 applications en ~300 ms sur la VM). Désinstalleurs, liens web et documents filtrés. Recherche insensible aux accents (début du nom, puis début d'un mot, puis contenu) ; Entrée lance le premier résultat ; Échap efface puis ferme ; un clic ailleurs (perte du focus) ferme. La touche Windows n'est pas détournée : l'utilisateur passe par Flow Launcher.
- **Animation de réduction vers le Dock : abandonnée.** WacUI recevait bien `HSHELL_GETMINRECT` (`RegisterShellHookWindow`) et y répondait, mais Windows utilise la réponse de la « fenêtre gestionnaire des tâches », celle de la barre des tâches d'Explorer. L'essai validé par l'utilisateur de prendre ce rôle (`SetTaskmanWindow`, non documentée) a été refusé par Windows (réservé au processus shell). Le module a été retiré ; Windows garde son animation par défaut.
- **Multi-écrans** (demande de l'utilisateur : barres partout) : `ShellBarsManager` ouvre une TopBar et un Dock sur chaque écran (`TopBar.AllMonitors` et `Dock.AllMonitors`, vrais par défaut), chacun dans sa propre portée DI, et suit le branchement et le débranchement des écrans. Les Docks partagent le même modèle de vue (épingles, applications ouvertes) ; les icônes sont chargées à la plus grande taille demandée. Non testable sur la VM (un seul écran) : à vérifier sur le PC principal.
- **DPI à chaud** : chaque barre prend sa taille selon le DPI de son écran. Après un changement d'échelle à chaud, le grossissement du Dock ne réagissait plus (fenêtre WPF transparente) : la barre concernée est désormais reconstruite.
- **Apparence** : la TopBar et le Launchpad reprennent le fond translucide du Dock (fenêtres « layered ») au lieu de l'Acrylic de DWM, gris uni sans accélération 3D. Les icônes n'ont plus de liseré clair : Windows les fournit en alpha non prémultiplié, alors qu'elles étaient lues comme prémultipliées.
- `WacUI.exe --restore-taskbar` : demande l'arrêt de WacUI (8 s, puis arrêt forcé) et restaure la barre des tâches ; prévu pour l'installeur.
- Vérifié sur la VM : arrêt normal, `--restore-taskbar`, crash simulé, arrêt forcé suivi de `restore-taskbar.ps1`. Dans tous les cas, la barre des tâches revient avec son réglage d'origine.

## Ajout 4b — Zone de notification (icônes des applications en arrière-plan)
Demande de l'utilisateur après la phase 4 : la petite flèche de la barre des tâches. Méthode choisie avec lui : une vraie zone de notification, comme RetroBar / ManagedShell (non documentée).

**Réalisé**
- `NotifyAreaHost` (Interop) : fenêtre cachée de classe `Shell_TrayWnd`, sur son propre thread, placée au-dessus de celle d'Explorer. `Shell_NotifyIcon` envoie ses données (`WM_COPYDATA`, `dwData = 1`) à la première `Shell_TrayWnd` trouvée : WacUI les reçoit, puis **transmet chaque message à Explorer**, qui garde donc toutes ses icônes. Si WacUI s'arrête ou plante, sa fenêtre disparaît et Explorer reçoit à nouveau tout directement : rien à restaurer.
- Les autres messages destinés à la barre des tâches (AppBar, y compris ceux des barres de WacUI, `WM_COMMAND`, messages privés `WM_USER`) sont transmis à Explorer. `Shell_NotifyIconGetRect` reçoit la position du chevron, pour que les applications placent leur fenêtre près de la TopBar.
- Au démarrage, `TaskbarCreated` est envoyé aux fenêtres des autres applications, qui ajoutent à nouveau leurs icônes. Si Explorer repasse au-dessus (masquage de la barre, redémarrage d'Explorer), WacUI reprend sa place (contrôle toutes les 2 s) et redemande les icônes, au plus une fois toutes les 10 s.
- Le code de la barre des tâches (`TaskbarWindows`) et une seconde instance ne confondent jamais cette fenêtre avec celle d'Explorer (propriété de fenêtre `WacUI.NotifyAreaHost`).
- Lecture de `SHELLTRAYDATA` et liste des icônes (`TrayMessage`, `TrayIconStore`, Core, testés) : identité par GUID ou (fenêtre, id), `NIM_ADD/MODIFY/DELETE/SETVERSION`, état masqué. Icônes des applications fermées retirées. Icônes système d'Explorer (volume, réseau…) masquées : la TopBar a les siennes.
- TopBar : chevron à gauche des indicateurs, affiché s'il y a des icônes ; liste en grille (5 par ligne) avec info-bulles. Les clics sont transmis comme le fait Explorer (`NOTIFYICON_VERSION_4` : point d'ancrage, `NIN_SELECT`, `WM_CONTEXTMENU`, double-clic), avec `AllowSetForegroundWindow` pour que l'application puisse afficher son menu. La liste se ferme quand une application passe au premier plan.
- Réglage `TopBar.NotificationArea` (vrai par défaut). Vérifié sur la VM : VBoxTray et OneDrive affichés ; à l'arrêt, la barre des tâches d'Explorer revient avec ses icônes.

## Phase 5 — Réglages et finitions
- Fenêtre Réglages : position et taille du Dock, grossissement, masquage automatique, format de l'heure, TopBar sur tous les écrans, démarrage avec Windows (clé `HKCU\...\Run`, seulement si l'utilisateur l'active). Persistance dans `%LOCALAPPDATA%\WacUI\settings.json`.
- Animations ; performances : RAM < 150 Mo, CPU au repos ≈ 0 % (pas de polling, cache d'icônes borné). Mesure avec `tools/perf.ps1`.

**Réalisé**
- **Menu WacUI** (logo W) : une icône Segoe Fluent devant chaque entrée (propriété attachée `MenuIcon.Glyph` sur le style `MenuEntry`), « Réglages… » activé, nouvelle entrée « Redémarrer WacUI ».
- **Fenêtre Réglages**, à la manière des Réglages système de macOS : sections à gauche (Général, Barre de menus, Horloge, Dock, WacUI), fond opaque pour la lecture, Échap ou × pour fermer, déplaçable. Fenêtre normale (Alt+Tab), pas au premier plan ; le menu la ramène devant.
  - Général : ouverture à la session (clé `HKCU\...\Run`, écrite seulement quand l'option est activée, supprimée quand elle est désactivée), masquage de la barre des tâches Windows.
  - Barre de menus : masquage sous les fenêtres, tous les écrans, zone de notification.
  - Horloge : 24 h, secondes, jour, date, format personnalisé avec aperçu et message si le format est invalide.
  - Dock : taille des icônes, agrandissement et sa taille, masquage sous les fenêtres, tous les écrans.
  - WacUI : version, Redémarrer / Quitter WacUI, afficher le fichier de réglages, ouvrir les journaux, rétablir les réglages par défaut.
- **Application à chaud**, 400 ms après la dernière modification : `SettingsService` enregistre `settings.json`, recopie les valeurs dans les objets de réglages existants (les services gardent leur référence), puis n'applique que ce qui a changé (`SettingsChanges.Compare`, testé) : horloge redessinée, barres concernées reconstruites (`ShellBarsManager.Rebuild`), suivi des déplacements de fenêtres activé ou non (`WindowEventsHook.SetTrackLayout`), barre des tâches masquée ou rendue (`TaskbarHider.Apply`), zone de notification démarrée ou rendue à Explorer.
- **Redémarrer WacUI** : lance une nouvelle instance avec `--restarted`, qui attend la fin de l'ancienne (verrou d'instance unique, 20 s au plus), puis l'ancienne se ferme normalement (barre des tâches restaurée puis remasquée).
- Vérifié sur la VM (UI Automation, sans souris) : bascules de la barre de menus et du Dock appliquées à chaud et enregistrées, redémarrage en ~2 s. En Debug, `--open-settings=<page>` et `--open-menu` ouvrent la fenêtre ou le menu au démarrage.
- **Performances** (`tools/perf.ps1`, VM 4 cœurs, 1920×1080 à 100 %) :
  - au repos : 0,02 à 0,04 % de CPU en moyenne, ~130 Mo de working set, ~40 Mo d'octets privés, 24 à 26 threads, 750 handles, aucune fuite (en Debug, contrôle des barres refermées par `WeakReference` après chaque reconstruction, et tas managé stable) ;
  - **processus d'aide du Launchpad** (validé avec l'utilisateur) : extraire les icônes des applications du Store chargeait dans WacUI une partie de la pile XAML de Windows (~45 DLL, ~+60 Mo), jamais libérée. `WacUI.exe --catalog=<px>` liste maintenant les applications, écrit les icônes manquantes ou vieilles de plus de 7 jours en PNG et `catalog.json` dans `%LOCALAPPDATA%\WacUI\cache\launchpad`, puis se ferme (2,5 s pour 78 icônes, 0,6 s quand elles sont en cache ; ~50 Mo au plus, rendus à la fin). Le Launchpad s'ouvre depuis le cache et relance l'aide en arrière-plan (au plus toutes les 30 s), sans curseur d'attente (`STARTF_FORCEOFFFEEDBACK`) et en priorité basse. Le cache est aussi préparé 15 s après le démarrage s'il manque, s'il a plus de 12 h ou s'il a été fait pour une autre échelle ;
  - après une ouverture du Launchpad : ~175 Mo / ~75 Mo privés, contre ~215 / ~99 avant, et 198 modules chargés au lieu de 232. Le reste (+35 Mo privés) est le coût unique de WPF pour cette fenêtre (rendu, saisie clavier TSF, accessibilité) : détruire la fenêtre ne rend que 2 Mo ;
  - lancer une application du Store depuis WacUI charge encore ~30 modules (~+10 Mo) une fois. Passer par `explorer.exe` les éviterait mais ajoute ~400 ms à chaque lancement : non retenu. Les icônes du Dock pour les applications du Store épinglées ou ouvertes sont toujours extraites dans WacUI.
- **Animations** : les menus de la barre s'ouvrent en fondu avec un glissement de 8 px (170 ms), les menus du Dock montent depuis le Dock, les barres apparaissent en fondu, la fenêtre Réglages en fondu avec un léger zoom. Tout est désactivé si les animations de Windows le sont.

## Phase 5b — Effet verre
Demande de l'utilisateur : un vrai effet « verre » façon Apple sur le Dock, le Launchpad, la TopBar et ses menus. Choix validé : le flou de Windows (API documentée), pas un flou fait maison.

**Réalisé**
- Constat : les surfaces de WacUI sont des fenêtres WPF « layered », qui ne peuvent pas porter de backdrop DWM. Tests sur fenêtres Win32 brutes : DWM ne dessine l'Acrylic (`DWMWA_SYSTEMBACKDROP_TYPE` = `DWMSBT_TRANSIENTWINDOW`) que pour une fenêtre avec cadre, à l'état actif ; inactive, elle passe à sa couleur de repli. Une fenêtre `WS_POPUP` sans cadre n'a que le repli ; avec `WS_THICKFRAME` l'ombre est lourde ; avec `WS_BORDER`, flou et ombre légère. Les régions (`SetWindowRgn`) sont ignorées : les coins sont ceux de DWM (8 px).
- `GlassBackdrop` (Interop) : fenêtre Win32 `WS_POPUP | WS_BORDER`, outil, non activable, transparente aux clics (`HTTRANSPARENT`), zone non cliente supprimée (`WM_NCCALCSIZE`), toujours dessinée active (`WM_NCACTIVATE`), Acrylic + mode sombre + coins DWM.
- `GlassSurface` (App) : garde ce matériau exactement sous un élément d'une fenêtre WacUI ; suit la fenêtre (`WM_WINDOWPOSCHANGED` : déplacements, glissement du masquage automatique, ordre Z, affichage), la mise en page de l'élément, et chaque image pendant les animations d'ouverture.
- Surfaces : TopBar (coins carrés), ses menus déroulants, l'étagère du Dock, ses menus contextuels, le panneau du Launchpad (masqué dès le début de sa fermeture). La fenêtre Réglages reste opaque pour la lecture.
- Thème : avec le matériau, voile léger (dégradé « reflet » vers le haut) et liseré lumineux en dégradé (`Glass.Rim`), ombre dessinée par Windows ; sans (effets de transparence désactivés ou matériau indisponible, testé une fois au démarrage), les fonds quasi opaques d'avant et l'ombre WPF. Rayon des cartes aligné sur DWM (8). Les étiquettes du Dock gardent un fond opaque (`Label.Background`).
- Mesures : CPU au repos ~0,03 %, mémoire identique à `main` dans les mêmes conditions. Vérifié dans la VM : flou sous la TopBar, le menu WacUI, le Dock et le Launchpad ; le verre du Dock suit son glissement hors de l'écran et retour ; fenêtres de verre masquées à la fermeture du Launchpad.
- Non testé dans la VM (registre hors `HKCU\Software\WacUI`, donc pas modifié) : thème clair et effets de transparence désactivés. → Validé ensuite par l'utilisateur (16/12/2026) : thème clair et transparence désactivée fonctionnent.

**Ajustements après le premier retour**
- Plus de transparence : voile et reflet réduits environ de moitié. La teinte de l'Acrylic elle-même est fixée par Windows ; une fenêtre de verre rendue « layered » avec une opacité globale perd son flou (testé), donc pas de réglage possible de ce côté.
- Fermeture du Launchpad saccadée (mesuré : 2 à 6 images en 250 ms, 50 à 135 ms par image) : une grande fenêtre WPF transparente rendue par le GPU est relue en mémoire à chaque image, ce qui est très lent sur le GPU virtuel. Le Launchpad est désormais rendu par le CPU (`RenderMode.SoftwareOnly`) : 16 à 34 ms par image. L'ouverture attend la première image (mise en page de la grille) avant de lancer l'animation. Un fondu par `UpdateLayeredWindow` a été écarté : WPF réinitialise l'opacité à chaque rendu.
- Nouvelle icône du Launchpad (tuile de verre sombre, grille 3×3 en dégradé), confirmation Éteindre/Redémarrer/Se déconnecter en carte de verre avec l'icône de l'action et des boutons arrondis (l'Acrylic posé directement sur la fenêtre WPF la rendait noire), zone de notification avec un titre et des cases plus grandes.

## Phase 5c — Centre de notifications
Demande de l'utilisateur : un accès aux notifications Windows depuis la TopBar. Choix validé : un panneau WacUI (cloche à droite de l'heure) avec un point pour les nouvelles notifications.

**Réalisé**
- Lecture des notifications avec `UserNotificationListener` (API documentée). Une application de bureau non empaquetée y a accès (réglage Paramètres › Confidentialité › Notifications) ; en revanche l'événement `NotificationChanged` exige une identité de package (testé : « Élément introuvable »). La liste est donc relue toutes les 15 s (un appel, seules les nouvelles notifications sont décodées) et à chaque ouverture du panneau. CPU au repos mesuré : 0,01 %.
- `NotificationText` (Core, testé) : titre et texte, regroupement par application (la plus récente en premier), heures relatives (« À l'instant », « Il y a 5 min », l'heure, « Hier », le jour, la date), détection des nouvelles.
- Panneau : notifications groupées par application (icône, nom), cartes avec titre, texte (3 lignes), heure ; clic = ouvre l'application et retire la notification (comme Windows) ; croix au survol, croix par application, « Tout effacer », lien vers les paramètres de notification ; état vide et accès refusé. Point (couleur d'accent) sur la cloche pour les notifications arrivées depuis la dernière ouverture.
- Limite : les boutons d'action propres à une notification (Répondre, Archiver…) ne sont pas accessibles par cette API.
- Activer ou désactiver : aucune API documentée (« Ne pas déranger » passe par `FocusSessionManager`, réservé aux apps autorisées par Microsoft). Testé avec l'accord de l'utilisateur : la valeur `HKCU\…\PushNotifications\ToastEnabled` à 0 n'a aucun effet immédiat (la bannière apparaît quand même ; l'app Paramètres prévient Windows par un mécanisme interne non documenté, WNF), valeur supprimée ensuite. Choix : une ligne en haut du panneau ouvre Paramètres › Notifications.
- Bannières : Windows affiche lui-même la bannière d'une nouvelle notification (en bas à droite, même barre des tâches masquée) ; WacUI n'en ajoute pas. Sa position n'est pas réglable (aucun paramètre dans Windows 11) et, sur cette version de Windows, la bannière n'est pas une fenêtre séparée qu'on pourrait déplacer (dessinée par le processus ShellHost) : elle reste en bas à droite, choix validé. « Tout effacer » supprime une à une (`ClearNotifications` échoue sans identité de package).
- Debug : `--open-notifications` ; `tools/send-test-notification.ps1 [-Count 3]` envoie des notifications de test (au nom de Windows PowerShell).

## Phase 5d — Disposition de la TopBar
Demande de l'utilisateur : réorganiser les éléments de la TopBar par glisser-déposer, en trois zones (gauche, centre, droite), et pouvoir sortir une icône de la liste « En arrière-plan » (chevron) pour la poser dans la barre.

**Réalisé**
- `TopBarLayout` (Core, testé) : trois listes d'identifiants (menu W, nom de l'application, chevron, Bluetooth, réseau, son, batterie, horloge, cloche, et icônes épinglées `tray:<GUID ou exe/id>`). Normalisation : doublons et inconnus retirés, élément intégré manquant remis près de son voisin par défaut. Enregistrée à part dans `%LOCALAPPDATA%\WacUI\topbar.json` (écriture atomique), même disposition sur tous les écrans.
- Glisser-déposer direct, comme dans le Dock : appui puis déplacement de 5 px ; un simple clic ouvre toujours le menu. Pendant le glissement, les trois zones s'éclairent et un trait de la couleur d'accent montre l'emplacement ; la zone centrale est centrée sur l'écran.
- Icônes d'arrière-plan : glisser une icône de la liste du chevron vers la barre l'y épingle (mêmes clics que dans la liste) ; la tirer vers le bas hors de la barre la remet dans la liste. Une icône épinglée est masquée tant que son application ne tourne pas (sa place est gardée). Le chevron disparaît quand la liste est vide.
- Réglages › Barre de menus : bouton « Rétablir » pour revenir à la disposition par défaut.

## Phase 5e — Menu Alimentation
Demande de l'utilisateur : sortir la gestion de l'alimentation du menu W pour pouvoir la placer où il veut.

**Réalisé**
- Nouveau bouton « Alimentation » (icône marche/arrêt), tout à droite par défaut. Comme tout élément de la barre, il se déplace par glisser-déposer. Une disposition enregistrée avant cette version le reçoit automatiquement en fin de zone droite (normalisation).
- Son menu : Suspendre l'activité, Redémarrer…, Éteindre… (avec confirmation), Verrouiller l'écran, Se déconnecter…. Le menu W garde À propos, Réglages, Redémarrer WacUI et Quitter WacUI.
- Correctif : `topbar.json` n'enregistre plus la propriété calculée `All`.
- Debug : `--open-power`.

## Phase 5f — Centre de contrôle
Demande de l'utilisateur : un centre de contrôle façon macOS, qui **remplace** les icônes Wi-Fi, Bluetooth et son dans la barre (choix validé).

**Réalisé**
- Nouvel élément « Centre de contrôle » (icône à deux interrupteurs), déplaçable. Panneau : tuile réseau (bouton rond Wi-Fi s'il y a une carte, état Ethernet sinon) et Bluetooth (masqué sans adaptateur), tuile « Ne pas déranger », tuile « Mode » (mode d'alimentation), luminosité, son (curseur, muet), « À l'écoute » (pochette, titre, artiste, précédent/lecture/suivant).
- Les tuiles ouvrent les panneaux complets existants comme pages (réseaux Wi-Fi, Bluetooth, sortie audio, mode d'alimentation), avec retour. Le mode d'alimentation est enfin accessible sans batterie (PC fixe, VM).
- Masquer un élément : le tirer vers le bas hors de la barre (sauf le menu W) ; Réglages › Barre de menus › « Éléments affichés dans la barre » pour le réafficher. `topbar.json` passe en version 2 (zone `Hidden`) ; une disposition plus ancienne est migrée : Wi-Fi, Bluetooth et son masqués, centre de contrôle ajouté.
- APIs documentées : luminosité par WMI (`WmiMonitorBrightness`, écran intégré d'un portable, suivi des touches de luminosité) et DDC/CI (Monitor Configuration API, écrans externes compatibles), en arrière-plan ; absente dans la VM (curseur masqué), **à tester sur le PC principal**. Média en cours : `GlobalSystemMediaTransportControlsSessionManager` (sans polling ; testé avec le Lecteur multimédia). Nouveau paquet : `System.Management` (Microsoft) pour WMI.
- « Ne pas déranger » : l'API documentée `SHQueryUserNotificationState` ne voit pas ce mode (testé : « accepte les notifications » même actif). Choix de l'utilisateur : lecture seule de l'état WNF non documenté `WNF_SHEL_QUIETHOURS_ACTIVE_PROFILE_CHANGED` (ntdll, 0 = désactivé, 1 = actif, vérifié dans les deux sens) avec abonnement aux changements ; la tuile passe en couleur d'accent en direct, le clic ouvre toujours Paramètres › Notifications pour basculer. En cas d'échec (format changé), la tuile reste « Désactivé ». Ouvrir une page des Paramètres depuis un panneau ferme désormais les menus de la barre.
- Curseurs (son, luminosité, tailles du Dock) : appuyer n'importe où puis glisser fait suivre le curseur (`SliderDrag`), plus seulement un saut au point cliqué.
- Debug : `--open-control` ; `--fake-providers` simule aussi la luminosité et un lecteur « À l'écoute » (3 morceaux avec pochette, lecture/pause, précédent/suivant), en plus de la batterie, du Wi-Fi et du Bluetooth.

## Phase 5g — Dock : aperçu des fenêtres au survol
Choix de l'utilisateur : aperçu « au survol ».

**Réalisé**
- Laisser le pointeur 450 ms sur une app ouverte affiche, au-dessus de son icône, une carte en verre avec une miniature en direct de chacune de ses fenêtres (titre, icône, bouton ×). API documentée : miniatures DWM (`DwmRegisterThumbnail`, celles de la barre des tâches) ; une fenêtre réduite montre sa dernière image (vérifié dans la VM).
- Passer sur une autre app ouverte change l'aperçu aussitôt ; il se ferme 350 ms après avoir quitté l'icône et la carte. Clic sur une miniature : la fenêtre passe au premier plan ; × : demande de fermeture (l'app peut proposer d'enregistrer). Fenêtres ouvertes ou fermées pendant l'aperçu : la carte suit.
- Un clic, un glisser ou le menu clic droit ferment l'aperçu ; le Dock ne se masque pas tant qu'il est ouvert.
- Réglages › Dock › « Aperçu des fenêtres au survol » (activé par défaut), appliqué sans reconstruire le Dock.
- Debug : `--open-preview[=nom]`.

## Phase 5h — Dock : pastilles (notifications, progression)
Choix de l'utilisateur : « Notifications + progression », en acceptant la voie non documentée pour la progression.

**Réalisé**
- Pastille rouge en haut à droite de l'icône : nombre de notifications de l'app dans le centre de notifications (`UserNotificationListener`, documenté ; relu toutes les 15 s et à l'ouverture du panneau). Rattachement par AUMID, ou par exécutable pour les apps de bureau connues par le chemin de leur raccourci (`{FOLDERID}\…\app.exe`, résolu par `SHGetKnownFolderPath`).
- Barre de progression en bas de l'icône (téléchargements, copies…), jaune en pause, rouge en erreur, balayage si indéterminée ; icône de superposition en bas à droite (état, non-lus…).
- Progression et superposition : non documenté, comme RetroBar/ManagedShell. `ITaskbarList3` envoie ses appels (`WM_USER+64` valeur sur 0..65535, `+65` état, `+79` icône) à la fenêtre nommée par la propriété `TaskbandHWND` du premier `Shell_TrayWnd`. La fenêtre `Shell_TrayWnd` de WacUI (zone de notification) nomme une petite fenêtre de WacUI, qui lit ces appels et les transmet tous à la barre des tâches d'Explorer. Les fenêtres d'Explorer ne sont jamais modifiées ; si WacUI s'arrête ou plante, les apps retrouvent Explorer. Nécessite donc la zone de notification.
- Les pastilles valent pour toutes les apps du Dock, épinglées ou simplement ouvertes.
- À l'arrivée d'une notification, l'icône de l'app rebondit et le Dock s'affiche le temps du rebond, même s'il est masqué (sauf en mode « Ne pas déranger » ou si les pastilles sont désactivées). La progression, elle, n'affiche pas le Dock. Le toast est repéré tout de suite : la fenêtre « Nouvelle notification » de `ShellExperienceHost.exe` est démasquée (`EVENT_OBJECT_UNCLOAKED`, WinEvent documenté), et WacUI relit alors la liste 400 ms plus tard au lieu d'attendre le relevé des 15 s.
- Réglages › Dock › « Pastilles sur les icônes » (activé par défaut), appliqué sans reconstruire le Dock.
- En plus, à la demande de l'utilisateur : clic droit sur un espace vide de la TopBar → menu « Gestionnaire des tâches » (`taskmgr.exe` lancé par ShellExecute ; Windows l'élève lui-même si besoin, WacUI reste sans droits admin).
- Outil de test : `tools/send-test-progress.ps1` (fenêtre avec progression normale, en pause, en erreur, indéterminée et icône de superposition). Vérifié dans la VM, ainsi que la pastille « 3 » avec `send-test-notification.ps1 -Count 3` et une fenêtre PowerShell ouverte.

## Phase 5i — Launchpad : menu contextuel
Demande de l'utilisateur : retrouver le clic droit du menu Démarrer sur les icônes du Launchpad. Choix : un menu WacUI (style verre, comme le Dock) plutôt que le menu natif du Shell ; « Désinstaller » se comporte comme dans le menu Démarrer.

**Réalisé**
- Clic droit sur une app : Ouvrir, Garder dans le Dock / Retirer du Dock, Exécuter en tant qu'administrateur, Ouvrir l'emplacement du fichier, Désinstaller… Chaque entrée n'apparaît que si elle s'applique à l'app.
- Garder dans le Dock : lancement par `shell:AppsFolder` comme le menu Démarrer, reconnaissance des fenêtres par l'AUMID, ou par l'exécutable quand l'identifiant est inventé par le Shell (`{FOLDERID}\…`, `Microsoft.AutoGenerated.{…}`).
- Exécuter en tant qu'administrateur : verbe `runas` de ShellExecute sur le raccourci (ses arguments sont gardés), invite de consentement de Windows ; WacUI reste sans droits admin. Pas pour les apps du Store.
- Ouvrir l'emplacement du fichier : l'Explorateur s'ouvre sur le raccourci du menu Démarrer, sélectionné (`SHOpenFolderAndSelectItems`).
- Désinstaller : app du Store → confirmation WacUI puis `PackageManager.RemovePackageAsync` (documenté, pour l'utilisateur courant, sans droits admin) ; en cas de refus, le message de Windows est affiché. App classique → Paramètres › Applications installées. Masqué pour les composants de Windows (paquets signés « System », programmes du dossier Windows).
- Le processus d'aide du catalogue enregistre ces détails (cible et arguments via `System.Link.*`, raccourci du menu Démarrer retrouvé par AUMID ou par cible, famille de paquet, désinstallable). Catalogue en version 2 : les icônes sont ré-extraites une fois.
- Non retenu : « Paramètres de l'app » (`ms-settings:appsfeatures-app?<PFN>`, documenté) ouvre seulement la liste des applications sur ce Windows. Limite : quelques apps du Store protégées par Windows (Sécurité Windows) ne sont repérables par aucune API documentée ; « Désinstaller » y aboutit au message de refus de Windows.

## Phase 5j — Dock : piles
Demande de l'utilisateur : des piles comme sur macOS, en commençant par Téléchargements. Les choix de détail suivent macOS.

**Réalisé**
- Pile « Téléchargements » ajoutée une fois par défaut, entre le séparateur et la Corbeille (dossier connu `FOLDERID_Downloads`). Persistance dans `dock.json` (clé `Stacks` : chemin, tri, affichage, présentation).
- Icône : les trois éléments les plus récents empilés (vignettes du Shell), ou l'icône du dossier (« Afficher comme › Dossier », ou dossier vide).
- Clic : éventail (jusqu'à 10 éléments, en arc vers la droite, avec « Ouvrir dans l'Explorateur » en haut), grille ou liste (carte en verre). « Automatique » choisit l'éventail jusqu'à 10 éléments, la grille au-delà. Dans la grille et la liste, un sous-dossier s'ouvre sur place (bouton retour) ; dans l'éventail, il s'ouvre dans l'Explorateur. Au plus 120 éléments affichés, puis « N autres éléments dans l'Explorateur ».
- Glisser un élément hors de la pile : copie ou déplacement comme depuis l'Explorateur.
- Clic droit (menu à plat avec sections, comme macOS) : Trier par (date d'ajout, date de modification, nom, type), Afficher comme (pile, dossier), Présentation (automatique, éventail, grille, liste), Ouvrir « … », Retirer du Dock.
- Déposer un dossier sur le Dock → nouvelle pile. Déposer des fichiers sur une pile → déplacés (même lecteur) ou copiés (autre lecteur) dans son dossier ; Ctrl copie, Maj déplace. Les boîtes de dialogue de Windows gèrent la progression, les conflits et les erreurs.
- Suivi du dossier (`FileSystemWatcher`, noms seulement, regroupé sur 400 ms) : quand un fichier arrive (téléchargement terminé, hors `.crdownload`, `.part`, fichiers cachés…), la pile rebondit, sans faire apparaître un Dock masqué.
- Debug : `--open-stack[=fan|grid|list|menu|itemsN]`, et `--open-stack=trash…` (mêmes options) pour la Corbeille.
- Ajouts demandés après la validation : sélection multiple dans la pile (Ctrl+clic, Maj+clic, Ctrl+A ; glisser la sélection) et clic droit sur les éléments. Le menu WacUI (Ouvrir, Ouvrir avec…, Afficher dans l'Explorateur, Copier, Couper, Renommer sur place, Supprimer vers la Corbeille, Propriétés) se termine par « Plus d'options », qui ouvre le menu de l'Explorateur (`IContextMenu` obtenu du dossier par `SHBindToParent` + `GetUIObjectOf`, sous-menus remplis via `IContextMenu3::HandleMenuMsg2`). Ouvrir avec : `SHOpenWithDialog`. Propriétés : verbe `properties`, une seule fenêtre pour toute la sélection. Raccourcis : Entrée, F2, Suppr. Toute erreur d'une extension du Shell est interceptée, elle ne peut plus arrêter WacUI.
- La Corbeille devient une pile : un clic l'ouvre au-dessus du Dock (éventail, grille ou liste, éléments supprimés les plus récents d'abord). Un clic sélectionne ; clic droit : Restaurer, Supprimer définitivement…, Propriétés, Plus d'options ; Suppr supprime définitivement ; glisser un élément vers un dossier le restaure. En-tête : Vider la corbeille… et Ouvrir la Corbeille. Clic droit sur la Corbeille : Trier par (date de suppression, nom, type), Afficher comme (Pile ou Icône) et Présentation, enregistrés dans dock.json. L'icône vide/pleine est choisie par WacUI selon le contenu réel de la corbeille (l'Explorateur ne la change pas quand on restaure le dernier élément en le glissant dehors). Verre : le matériau Acrylic est renouvelé quand le fond d'écran, le thème ou les couleurs changent. La TopBar ne devient plus grise à l'ouverture de ses menus : DWM ne le fait qu'aux fonds Acrylic à coins carrés (`DWMWCP_DONOTROUND`) ; celui de la barre a désormais de petits coins arrondis, rejetés hors de la barre (fond un peu plus large, recoupé par une région de fenêtre). Correctif : un clic ailleurs après le menu d'un élément ferme aussi la pile.

## Phase 5k — Apparence : intensité du flou et opacité du fond
Demande de l'utilisateur : régler l'intensité et l'opacité du flou des interfaces avec un curseur.

**Réalisé**
- Nouvelle page « Apparence » des Réglages : deux curseurs de 0 à 100 % (pas de 5), appliqués en direct pendant le glissement et enregistrés dans `settings.json` (section `Appearance` : `BlurIntensity`, 100 par défaut ; `TintOpacity`, 0 par défaut ; valeurs ramenées entre 0 et 100 à la lecture).
- Intensité du flou : l'Acrylic de Windows n'a pas de rayon réglable. La fenêtre Win32 qui porte le matériau est rendue « layered » avec une opacité globale (`SetLayeredWindowAttributes`, `LWA_ALPHA`, API documentée). DWM garde le flou, et le bureau net transparaît d'autant plus que la valeur baisse. La courbe est en racine carrée (50 % donne une opacité de 180/255), pour que le flou reste dominant sur la moitié haute du curseur. À 100 %, le style `WS_EX_LAYERED` est retiré et le rendu est identique à avant. Le constat de la phase 5b portait sur la fenêtre WPF elle-même, pas sur cette fenêtre de matériau.
- Opacité du fond : les voiles de la TopBar, du Dock, des menus et du Launchpad sont mélangés (couleurs prémultipliées) vers un fond presque opaque aux couleurs du thème (`#F2262626` en sombre, `#F2F4F4F4` en clair).
- Quand les effets de transparence de Windows sont coupés, la page est désactivée et une explication s'affiche (WacUI utilise alors ses fonds opaques).
- Vérifié dans la VM sur la TopBar, le Dock et le centre de contrôle : flou à 100, 50 et 0 %, opacité à 0 et 100 %. À 50 %, la TopBar ne devient pas grise et ne clignote pas, que ce soit à l'ouverture des six menus ou pendant 16 ouvertures/fermetures rapides.

## Phase 6 — Livraison
**Réalisé**
- Icône de l'application : le « W » de la barre de menus sur une tuile arrondie en dégradé bleu-violet. Elle est dessinée avec WPF par `tools/make-icon.ps1`, qui produit `src/WacUI.App/Assets/WacUI.ico` (de 16 à 256 px) et un aperçu PNG.
- Publication : un seul `WacUI.exe` autonome pour win-x64, d'environ 72 Mo. Les bibliothèques natives sont incluses dans le fichier et compressées, les symboles sont embarqués, et seules les ressources françaises sont conservées (`SatelliteResourceLanguages=fr`). L'assistant du Launchpad (`--catalog`) fonctionne avec ce fichier unique.
- `installer/WacUI.iss` (Inno Setup 6, en français) :
  - installation par utilisateur **sans droits admin** (`PrivilegesRequired=lowest`) dans `%LOCALAPPDATA%\Programs\WacUI`, Windows 11 x64 uniquement ;
  - raccourci dans le menu Démarrer ;
  - tâche « Ouvrir WacUI à l'ouverture de session », décochée par défaut, qui écrit la même valeur `Run` que le réglage de WacUI ;
  - « Lancer WacUI maintenant » à la fin de l'installation.
- Si WacUI tourne, d'où qu'il ait été lancé, l'installeur le détecte grâce à son mutex et l'arrête avec la copie qu'il installe (`--restore-taskbar`), qui rétablit la barre des tâches. Le gestionnaire de redémarrage de Windows n'intervient donc pas.
- La désinstallation lance `WacUI.exe --restore-taskbar` avant de supprimer les fichiers. Elle supprime la valeur `Run` si elle pointe vers cette copie, puis demande s'il faut supprimer les réglages (`%LOCALAPPDATA%\WacUI`, et `HKCU\Software\WacUI`) ; « Non » est la réponse par défaut, et en mode silencieux les réglages sont gardés.
- `tools/build-installer.ps1 [-Version x.y.z]` : publication, contrôle qu'aucun autre fichier n'accompagne `WacUI.exe`, puis ISCC (installation par utilisateur ou pour tous les utilisateurs), avec en sortie `publish\WacUI-Setup.exe` (environ 67 Mo).
- CI :
  - `build.yml` construit aussi l'installeur à chaque PR (artefact `WacUI-Setup`) ;
  - `release.yml`, sur un tag `v1.2.3`, compile, teste, construit l'installeur à cette version et publie une GitHub Release (notes générées automatiquement) ;
  - Inno Setup est installé avec Chocolatey s'il est absent de l'image.
- Vérifié dans la VM :
  - installation silencieuse (fichiers, raccourci, entrée « Applications installées » en 0.2.0) ;
  - lancement de la version installée, sans erreur dans les logs ;
  - réinstallation par-dessus WacUI lancé : arrêt propre et barre des tâches rétablie ;
  - désinstallation avec WacUI lancé : arrêt, fichiers, raccourci et entrée supprimés, barre des tâches visible, réglages gardés.
- Sans signature de code, SmartScreen affiche un avertissement au premier lancement.

## 6a — Retours sur le PC principal
Six retours de l'utilisateur après l'installation de la v1.0.0 sur son PC (plusieurs écrans, Wi-Fi et Bluetooth réels).

**Réalisé**
- TopBar en multi-écrans : le fond Acrylic de la barre dépassait de 8 px de chaque côté, pour sortir ses petits coins arrondis de l'écran. DWM ignore les régions de fenêtre pour ce matériau, donc ce débord se voyait sur l'écran voisin. Le débord n'est plus appliqué que du côté où aucun écran ne suit (`MonitorFromRect`). Du côté d'un écran voisin, les coins arrondis (4 px) restent, à la jonction des deux écrans.
- Luminosité écran par écran : un curseur par écran réglable, avec le nom Windows de l'écran (EDID, via `QueryDisplayConfig`/`DisplayConfigGetDeviceInfo`, API documentée). Les écrans sont triés de gauche à droite, l'écran intégré d'un portable en premier, et deux écrans du même modèle sont numérotés. Avec un seul écran, il reste un curseur sans nom.
- Son : changer de sortie bloquait la mise à jour de WacUI, qui ne suivait alors plus Windows. Core Audio attend la fin d'un rappel de volume avant de libérer une sortie, alors que ce rappel attendait le verrou tenu par la mise à jour : c'était un interblocage. Désormais, le rappel n'attend jamais le verrou (il planifie une mise à jour), et l'ancienne sortie est libérée hors du verrou.
- Wi-Fi :
  - pour un réseau sécurisé que Windows ne connaît pas, le mot de passe est demandé d'emblée. Avant, une première tentative sans mot de passe pouvait échouer sans dire « mot de passe invalide », et WacUI affichait « Connexion impossible » ;
  - les échecs sont détaillés (hors de portée, délai dépassé, sécurité non gérée, refus) et journalisés avec le type de sécurité du réseau ;
  - un bouton « … » sur chaque réseau ouvre un menu en verre : Se connecter ou Se déconnecter, Oublier ce réseau (si Windows le connaît), Réglages Wi-Fi. L'oubli passe par `ConnectionProfile.TryDeleteAsync`, avec repli sur `WlanDeleteProfile` (API Wi-Fi native) ;
  - le panneau reste ouvert pendant que ce menu est affiché.
- Bluetooth : liste des appareils appairés, Bluetooth classique et Low Energy, suivie par un `DeviceWatcher` (notifications, sans interrogation périodique) :
  - les appareils connectés sont affichés en premier, avec une icône selon le type (audio, clavier, souris, téléphone, ordinateur) ;
  - un appareil double mode n'apparaît qu'une fois ;
  - l'état indique l'appareil connecté ou leur nombre ;
  - un clic sur un appareil ouvre les paramètres Bluetooth, car Windows n'offre pas d'API documentée pour connecter un casque.
- Centre de contrôle : la tuile « Mode d'alimentation » est retirée, et « Ne pas déranger » occupe la colonne de droite.
- `--fake-providers` : deux écrans à luminosité séparée, quatre appareils Bluetooth, des réseaux Wi-Fi connus et oubliables.
- Vérifié dans la VM (avec les faux fournisseurs pour le matériel absent) : centre de contrôle, page Bluetooth, menu « … » du Wi-Fi, oubli d'un réseau, demande directe du mot de passe. Le débord de la TopBar est toujours présent des deux côtés sur un seul écran, et la barre ne devient pas grise (0 sur 256 échantillons). Le multi-écrans, la luminosité DDC/CI, le changement de sortie audio, le Wi-Fi et le Bluetooth réels sont à vérifier sur le PC principal.

**Second retour** (luminosité, multi-écrans et Bluetooth validés sur le PC principal)
- Son : après un changement de sortie, le centre de contrôle affichait « Aucun périphérique de sortie actif », sans aucune sortie dans la liste. Windows échoue parfois à donner les sorties pendant la bascule, et une seule erreur suffisait à laisser cet état jusqu'au changement suivant. Désormais, WacUI libère la sortie suivie, garde l'état connu et relit les sorties jusqu'à 8 fois, avec un délai croissant. Une sortie illisible est ignorée sans faire échouer la liste. Si l'erreur persiste, la liste des sorties reste affichée pour pouvoir en choisir une autre.
- Centre de contrôle impossible à refermer : si le menu « … » d'un réseau se fermait en même temps que le panneau (clic sur un autre élément de la barre, « Réglages Wi-Fi… »), le panneau restait en mode `StaysOpen`. Une fois rouvert, ni son bouton ni un clic ailleurs ne le fermaient. Le mode est maintenant rétabli dans tous les cas, et chaque panneau de la barre le rétablit aussi à sa fermeture.
- Wi-Fi rejoint invisible : l'état ne venait que de la connexion Internet principale. Avec l'Ethernet branché, la connexion Wi-Fi n'apparaissait donc nulle part. `NetworkState` porte maintenant le réseau Wi-Fi rejoint, lu sur les profils de connexion actifs, et la tuile du centre de contrôle l'affiche. La liste est relue quand ce réseau change, et le réseau tout juste rejoint est marqué connecté en attendant que Windows le signale (20 s au plus).
- Les messages d'erreur Wi-Fi de la PR étaient enregistrés en double encodage (« rÃ©seau ») : corrigé.

## 7 — Audit de sécurité et de performance
Rapport complet : [docs/AUDIT.md](AUDIT.md).

**Réalisé**
- Workflow de publication : le nom du tag passe par une variable d'environnement et est validé, au lieu d'être inséré dans le script. Les actions GitHub sont épinglées par hash de commit, et Dependabot propose leurs mises à jour.
- Lancements durcis : les Paramètres n'acceptent que `ms-settings:`, le lien « À propos » que `https`, et `explorer.exe` et le Gestionnaire des tâches sont lancés par leur chemin complet.
- Exe publié non compressé : 70 Mo de mémoire privée au lieu de 132, et un installeur de 51 Mo au lieu de 70.
- Changements de titre des fenêtres limités à une relecture toutes les 500 ms, et informations des processus réutilisées d'une énumération à l'autre.

**À décider** : la migration vers .NET 10 LTS, puisque .NET 8 n'est plus maintenu depuis le 10 novembre 2026. Décidée et faite en phase 8.

## 8 — Migration vers .NET 10 LTS
.NET 8 n'est plus maintenu depuis le 10 novembre 2026 (constat S1 de l'audit). .NET 10 est maintenu jusqu'en novembre 2028.

**Réalisé**
- TFM `net10.0-windows10.0.22621.0`, C# 14, `global.json` sur le SDK 10.0.
- Paquets Microsoft.Extensions (Hosting, Logging), System.Management, Serilog.Extensions.Hosting et TimeProvider.Testing en 10.0. CommunityToolkit.Mvvm, NAudio, CsWin32 et Serilog.Sinks.File restent à leur version, compatible.
- CI (`build.yml`, `release.yml`), `run-dev.ps1`, README et CLAUDE.md passés à .NET 10.
- Aucune modification du code n'a été nécessaire : la compilation passe sans avertissement et les 355 tests passent.
- Version publiée mesurée dans la VM :

| Mesure | .NET 8 | .NET 10 |
|---|---|---|
| Mémoire privée | 70 Mo | 70 Mo |
| Working set | 162 Mo | 157 Mo |
| `WacUI-Setup.exe` | 51 Mo | 47 Mo |
| `WacUI.exe` | 169 Mo | 155 Mo |
| CPU au repos | 0,14 % | 0,12 % |

## 9 — Dock : « Fin de tâche »
Windows 11 propose « Fin de tâche » dans le menu clic droit de la barre des tâches (Paramètres › Système › Avancé, ou Espace développeurs sur les versions plus anciennes › Fin de tâche). Le Dock reprend cette entrée.

**Réalisé**
- Entrée « Fin de tâche » sous « Fermer la fenêtre », affichée seulement quand le réglage de Windows est activé (valeur `TaskbarEndTask` de `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\TaskbarDeveloperSettings`, lue seulement).
- Elle arrête immédiatement, sans demander d'enregistrer, les processus qui possèdent les fenêtres de l'application. Pour une application du Store, le processus de l'application est retrouvé derrière `ApplicationFrameHost.exe`.
- Jamais proposée pour WacUI lui-même, les processus système (pid ≤ 4), ni les processus du shell : `explorer.exe`, `ApplicationFrameHost.exe`, `ShellExperienceHost.exe`, `StartMenuExperienceHost.exe`, `SearchHost.exe`, `TextInputHost.exe`, `sihost.exe`, `dwm.exe`, etc.
- Aucun droit administrateur : un processus élevé que WacUI ne peut pas arrêter est simplement journalisé.
- Tests : choix des processus (doublons, processus protégés, WacUI, pid système).
