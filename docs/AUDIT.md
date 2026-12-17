# Audit de sécurité et de performance

Audit du code de WacUI 1.0.1 (17 décembre 2026, environ 27 000 lignes : C#, XAML, scripts, installeur, workflows). Les correctifs sont dans la PR « Audit de sécurité et de performance ».

## Synthèse

| # | Constat | Gravité | Statut |
|---|---|---|---|
| S1 | .NET 8 n'est plus maintenu depuis le 10 novembre 2026 : le runtime embarqué ne reçoit plus de correctifs de sécurité | **Élevée** | Corrigé : migration vers .NET 10 LTS (phase 8) |
| S2 | Workflow de publication : le nom du tag était inséré tel quel dans un script PowerShell qui détient un jeton en écriture | Moyenne | Corrigé |
| S3 | Actions GitHub référencées par une étiquette modifiable (`@v7`) | Faible | Corrigé (hash de commit + Dependabot) |
| S4 | `SettingsLauncher.Open` et le lien « À propos » ouvraient n'importe quelle URI | Faible | Corrigé |
| S5 | `explorer.exe` et `taskmgr.exe` lancés par leur nom, sans chemin complet | Faible | Corrigé |
| P1 | Exe publié compressé : 132 Mo de mémoire privée au lieu de 70 | **Élevée** | Corrigé (−47 %) |
| P2 | Chaque changement de titre d'une fenêtre relançait l'énumération complète des fenêtres et ouvrait chaque processus | Faible | Corrigé |

## Sécurité

### Surface d'attaque
WacUI tourne sans droits administrateur, sous le compte de l'utilisateur, et **ne fait aucun accès réseau** (aucun `HttpClient`, aucune mise à jour automatique). Les seules entrées venant d'autres programmes sont :
- les messages de la zone de notification (`WM_COPYDATA` vers la fenêtre `Shell_TrayWnd` de WacUI, autorisés depuis les processus à intégrité basse, comme pour Explorer) ;
- les notifications Windows (lues par `UserNotificationListener`) ;
- les fenêtres des autres applications (titres, icônes, identifiants d'application).

Un programme qui tourne déjà sous le compte de l'utilisateur peut tout faire sans passer par WacUI : le modèle de menace utile est donc celui d'une **donnée malformée** (plantage, débordement) et d'un **processus à intégrité basse** (navigateur en bac à sable).

### Points vérifiés, conformes
- **Zone de notification** (`TrayMessage.TryParse`, `NotifyAreaHost`) : taille vérifiée avant toute lecture, lecture par `BinaryPrimitives` sur des `Span` bornés, commande inconnue rejetée, aucune exception ne remonte vers le code natif (l'application émettrice attend la réponse).
- **Notifications** : le texte n'est jamais journalisé ; les images des toasts ne sont pas chargées. Les pochettes de média sont décodées avec une largeur bornée (`DecodePixelWidth = 96`), ce qui évite les images piégées géantes.
- **Cache du Launchpad** : les noms d'icônes lus dans le fichier de cache sont vérifiés (`IsPlainFileName`), donc aucun chemin hors du dossier de cache.
- **Registre** : écritures limitées à `HKCU\Software\WacUI` et à la valeur `WacUI` de la clé Run, chemin entre guillemets. Les lectures ailleurs (thème, localisation, corbeille) sont sans effet de bord.
- **Objets nommés** (`Local\WacUI.SingleInstance`, `Local\WacUI.Shutdown`) : créés en intégrité moyenne, donc inaccessibles en modification aux processus à intégrité basse.
- **Lancement de programmes** : toujours par `ShellExecute` sur une cible venant de l'utilisateur (épingle, Launchpad, pile), jamais d'une donnée externe. « Exécuter en tant qu'administrateur » passe par l'invite UAC de Windows ; WacUI reste non élevé.
- **Mot de passe Wi-Fi** : passé de la `PasswordBox` à l'appel système sans liaison ni propriété, effacé aussitôt, jamais journalisé.
- **Journaux** : dans `%LOCALAPPDATA%\WacUI\logs`, 7 jours, 10 Mo par fichier. Ils contiennent des noms d'applications et des chemins de fichiers (corbeille, piles), mais rien n'est envoyé ailleurs.
- **Installeur** : par utilisateur, sans élévation. L'exe extrait pour restaurer la barre des tâches va dans le dossier temporaire propre à l'installation (`{tmp}`). La valeur Run n'est supprimée que si elle pointe vers le dossier installé.
- **Dépendances NuGet** : aucune vulnérabilité connue (`dotnet list package --vulnerable --include-transitive`).

### S1 — Fin de support de .NET 8 (corrigé)
.NET 8 (LTS) n'est plus maintenu depuis le 10 novembre 2026. WacUI est publié en *self-contained* : chaque installation embarquait ce runtime, qui ne recevra plus de correctif de sécurité. WacUI passe à **.NET 10 (LTS, maintenu jusqu'en novembre 2028)**, avec l'accord de l'utilisateur (phase 8 de la ROADMAP) : TFM `net10.0-windows10.0.22621.0`, C# 14, paquets Microsoft.Extensions en 10.0. CsWin32, NAudio, l'interop WinRT et WPF fonctionnent sans modification du code.

### S2 — Injection dans le workflow de publication (corrigé)
`release.yml` insérait `${{ github.ref_name }}` directement dans le texte du script PowerShell. Un nom de tag peut contenir `'` ou `;`. Seule une personne ayant le droit de pousser des tags pouvait l'exploiter, mais ce job détient un jeton capable d'écrire des releases. Le tag passe désormais par une variable d'environnement et est validé par `^v(\d+\.\d+\.\d+)$` avant tout usage.

### S3 — Actions épinglées (corrigé)
`actions/checkout`, `actions/setup-dotnet` et `actions/upload-artifact` sont référencées par hash de commit (version en commentaire). `.github/dependabot.yml` propose leurs mises à jour chaque mois. Inno Setup est installé par Chocolatey sans version figée, mais seulement si l'image GitHub ne le fournit pas : risque accepté.

### S4, S5 — Lancements durcis (corrigé)
- `SettingsLauncher.Open` refuse toute URI qui ne commence pas par `ms-settings:`.
- Le lien de la fenêtre « À propos » n'ouvre que du `https`.
- `explorer.exe` (réglages : ouvrir le dossier des journaux) et le Gestionnaire des tâches sont lancés par leur chemin complet dans le dossier Windows.

### Risques acceptés
- **Identifiant d'application d'une notification** ouvert par `shell:AppsFolder\{id}` au clic : l'identifiant vient de l'application émettrice. Une validation stricte casserait les applications non empaquetées, dont l'identifiant a la forme d'un chemin. L'application émettrice tourne déjà sous le compte de l'utilisateur : aucun gain de privilège possible.
- **Exe non signé** : SmartScreen avertit au premier lancement. Un certificat de signature de code est payant.

## Performance

### Mesures (VM, 4 processeurs logiques, `tools/perf.ps1`)

| Mesure | Avant | Après |
|---|---|---|
| CPU au repos (moyenne sur 40 s) | 0,14 % | 0,14 % |
| Mémoire privée, version installée | 132 Mo | **70 Mo** |
| Working set, version installée | 283 Mo | **162 Mo** |
| Taille de `WacUI-Setup.exe` | 70 Mo | **51 Mo** |
| Taille de `WacUI.exe` installé | 72 Mo | 169 Mo |

Au repos, WacUI consomme environ 1 ms de CPU par seconde : tout est piloté par des événements. Il reste deux interrogations périodiques, légères : les notifications toutes les 15 s, car Windows n'offre pas leur événement aux applications non empaquetées, et le contrôle de la zone de notification toutes les 2 s.

### P1 — Compression de l'exe (corrigé)
`EnableCompressionInSingleFile` obligeait .NET à décompresser les bibliothèques en mémoire privée à chaque démarrage, au lieu de les lire directement depuis l'exe. Sans compression, la version installée consomme autant que la version de développement. L'installeur compresse de toute façon l'exe, et mieux (LZMA2 sur des données non compressées), d'où un installeur plus petit. Seule la place sur le disque augmente.

### P2 — Changements de titre (corrigé)
Les terminaux et navigateurs animent leur titre plusieurs fois par seconde. Chaque changement relançait l'énumération de toutes les fenêtres, et chaque processus était ouvert deux fois à chaque énumération. Désormais :
- les titres sont relus au plus toutes les 500 ms (limitation, jamais repoussés indéfiniment) ;
- un changement de titre d'une fenêtre cachée est ignoré ;
- le chemin et l'identifiant d'application de chaque processus sont repris de l'énumération précédente. Un processus disparu sort du cache à l'énumération suivante, donc un identifiant de processus réutilisé est relu.

Le gain mesuré reste faible (l'énumération coûte environ 1 ms), mais ce travail est supprimé sur les postes où un terminal anime son titre en permanence.

### Pistes mesurées et écartées
- **ReadyToRun** (précompilation) : +14 Mo de mémoire privée, sans démarrage plus rapide mesurable (environ 1 à 2 s dans la VM, sans écart net).
- **Ramasse-miettes non concurrent** : aucune différence de mémoire.
