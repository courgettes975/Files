# Correspondance Files -> NEXUS

Source : files-community/Files (branche main, 17/12/2026), WinUI 3 / .NET, environ 1 200 fichiers C#.

## 1. Projets actuels de Files

| Projet Files | Role |
|---|---|
| src/Files.App | Application WinUI 3 (monolithe : vues, viewmodels, actions, services, utils) |
| src/Files.App.Controls | Controles XAML (Omnibar, BreadcrumbBar, Sidebar, Toolbar, ThemedIcon...) |
| src/Files.App.Server | Serveur WinRT hors process (cloud, shell, cache, tags, tray) |
| src/Files.Storage | Interop Win32/COM/Shell (CsWin32), stockage |
| src/Files.Shared | Helpers, extensions, modeles communs |
| src/Files.SourceGenerators | Generateurs de code Roslyn |
| src/Files.App.BackgroundTasks | Taches de fond UWP |
| src/Files.App.Launcher / OpenDialog / SaveDialog | C++ natif (lanceur, remplacement des dialogues Windows) |
| tests/Files.App.UITests | Tests UI |
| tests/Files.InteractionTests | Tests d'interaction (WinAppDriver) |

## 2. Table de correspondance proposee

| Module NEXUS | Contenu repris de Files |
|---|---|
| Nexus.App | Files.App : App.xaml, MainWindow, Program, Package.appxmanifest, Assets + BackgroundTasks + Launcher |
| Nexus.Core | Files.Shared + Files.SourceGenerators + Files.App/Data (contrats, modeles, enums) + Helpers generiques |
| Nexus.UI | Files.App.Controls + Files.App/Views, UserControls, Dialogs, Styles, Converters, ViewModels |
| Nexus.Navigation | Files.App/Actions/Navigation, Actions/Sidebar, Views/Shells, historique (Utils/Storage/History) |
| Nexus.FileSystem | Files.Storage + Files.App/Utils/Storage (Enumerators, Items, Collection) + Services/Storage |
| Nexus.Operations | Files.App/Utils/Storage/Operations + Actions/FileSystem + Utils/StatusCenter |
| Nexus.Search | Files.App/Utils/Storage/Search |
| Nexus.Preview | Files.App/Services/PreviewPopupProviders + panneau de previsualisation |
| Nexus.Archives | StorageArchiveService, ArchiveEntryHelpers, 7z.dll (7z64, 7zArm64) |
| Nexus.Cloud | Files.App/Utils/Cloud + Files.App.Server/Cloud |
| Nexus.Network | StorageNetworkService (lecteurs reseau, FTP via FluentFTP) |
| Nexus.Git | Files.App/Utils/Git + Services/Git + Actions/Git |
| Nexus.Automation | Utils/CommandLine + Files.App.Server (Contracts, Services) + OpenDialog/SaveDialog |
| Nexus.Plugins | Rien d'equivalent dans Files : module neuf |
| Nexus.Security | StorageSecurityService + Utils/Signatures (signatures numeriques) |
| Nexus.Settings | Files.App/Services/Settings + ViewModels/Settings + Views/Settings + Files.App.Server/Settings |
| Nexus.Localization | Files.App/Strings (49 langues, .resw) + crowdin.yml |

| Dossier NEXUS | Contenu |
|---|---|
| tests/UITests | tests/Files.App.UITests |
| tests/IntegrationTests | tests/Files.InteractionTests |
| tests/UnitTests, tests/PerformanceTests | Neufs (Files n'en a pas) |
| resources/ | Files.App/Assets |
| scripts/ | .github/scripts, builds |
| installers/ | Packaging MSIX (Package.appxmanifest, .wapproj) |
| docs/ | AGENTS.md, CONTRIBUTING, NOTICE |

## 3. Points d'attention

- Licence : Files n'est plus 100 % MIT. Environ 900 fichiers sont MIT et environ 290 fichiers (les plus recents) portent l'en-tete SPDX MPL-2.0. La MPL impose de garder ces fichiers sous MPL et leur source publique s'ils sont modifies et distribues. Il faut conserver LICENSE-MIT, LICENSE-MPL, NOTICE et les en-tetes.
- Files.App est un monolithe tres couple (namespace global, injection de dependances centrale). Le decouper en 17 assemblies est un gros chantier : a faire par etapes.
- Les projets C++ (Launcher, OpenDialog, SaveDialog) et le serveur WinRT doivent rester des projets separes.
- Le build exige Windows + Visual Studio (WinUI 3, MSIX) : il se fait sur votre PC, pas dans le cloud.

## 4. Plan recommande

1. Fork renomme NEXUS, solution renommee Nexus.slnx, aucun code deplace.
2. Renommer les projets existants selon la table (App, UI, Core, FileSystem...) et creer les projets vides pour les autres modules.
3. Extraire module par module depuis Files.App, en verifiant le build a chaque etape (dans l'ordre : Localization, Settings, Git, Archives, Search, puis le reste).

## 5. Ajouts demandes (17/12/2026)

### Transfert de fichiers et chat sur le reseau local (Nexus.Network)

Fonctions neuves, Files n'a rien d'equivalent.

- Decouverte des postes : annonce UDP multicast/broadcast sur le LAN (nom du poste, utilisateur, port), liste des postes visibles dans la barre laterale.
- Transfert : envoi par TCP (glisser-deposer sur un poste ou clic droit "Envoyer a"), acceptation/refus cote destinataire, barre de progression dans le StatusCenter existant, verification par hash SHA-256.
- Chat : messages texte entre postes, historique local, notification Windows (toast) a la reception, meme si la fenetre est reduite (icone de la zone de notification, deja presente dans Files.App.Server/Tray).
- Securite (Nexus.Security) : chiffrement TLS entre postes, appairage par code ou liste de postes approuves, regle du pare-feu Windows a ouvrir a l'installation.
- Sous-modules proposes : Nexus.Network/Discovery, /Transfer, /Chat ; l'UI (panneau de chat, liste des postes) dans Nexus.UI.

### Version installee et version portable

- Files est aujourd'hui uniquement empaquete en MSIX (EnableMsixTooling) et 19 fichiers utilisent Package.Current (identite de paquet).
- Installee : MSIX (actuel) ou installateur classique (Inno Setup / WiX) dans installers/.
- Portable : build non empaquete (WindowsPackageType=None, WindowsAppSDKSelfContained=true) dans un .zip, reglages stockes a cote de l'exe (dossier Data) au lieu du profil Windows.
- Travail a prevoir : remplacer les appels a Package.Current par un service qui marche dans les deux modes (version, chemins, notifications), et un mode de stockage des reglages au choix dans Nexus.Settings.
- Limites du mode portable : pas d'integration "Explorateur par defaut", pas de remplacement des dialogues Ouvrir/Enregistrer, regle de pare-feu a accepter au premier lancement.

## 6. Nom du produit : NEXUS (17/12/2026)

- Modules et namespaces : Nexus.<Module> (src/Nexus.*).
- Nom affiche : "NEXUS - Dev" dans Package.appxmanifest.
- Inchange en phase 1 : identite de paquet (FilesDev, utilisee par Constants.Distributions et la recherche IA), projets Files.* et chaine "Files" des 49 fichiers de langue. A renommer en phase 2.
- Depot GitHub : renomme en courgettes975/NEXUS (17/12/2026).

## 7. Feuille de route des fonctions (17/12/2026)

Validees par Richard. A coder apres la phase 2 (extraction des modules).

| # | Fonction | Module(s) | Base existante dans Files |
|---|---|---|---|
| 1 | Recherche instantanee (index local, recherche dans le contenu) | Nexus.Search | Recherche Windows Search (Utils/Storage/Search) |
| 2 | Renommage en masse (motifs, numerotation, dates EXIF, apercu) | Nexus.Operations, UI | Renommage simple |
| 3 | Doublons et analyse d'espace (carte des gros dossiers) | Nexus.Operations, Nexus.Preview | SizeProvider (taille des dossiers) |
| 4 | Dossiers partages LAN avec synchronisation | Nexus.Network, Nexus.Security | Aucune (s'appuie sur decouverte/transfert LAN) |
| 5 | Presse-papiers reseau entre postes NEXUS | Nexus.Network, Nexus.Security | Aucune |
| 6 | Automatisations (regles sur dossiers surveilles) | Nexus.Automation | Surveillance de dossiers (watchers) |
| 7 | Coffre chiffre protege par mot de passe | Nexus.Security | Aucune |
| 8 | Historique et corbeille avancee (annuler toute operation, versions) | Nexus.Operations | Utils/Storage/History (annuler/retablir) |
| 9 | Terminal integre dans le dossier courant | Nexus.Automation, UI | Action "Ouvrir dans le terminal" (externe) |
| 10 | Connexions distantes FTP, SFTP, WebDAV | Nexus.Network, Nexus.Cloud | FTP via FluentFTP |

Ordre propose : 10, 1, 2, 8, 3, 6, 9, puis les fonctions reseau 4 et 5 (apres transfert/chat LAN), et 7.

## 8. Phase 2a : renommage des projets (17/12/2026)

| Ancien | Nouveau |
|---|---|
| src/Files.App | src/Nexus.App |
| src/Files.App.Controls | src/Nexus.UI |
| src/Files.Shared | src/Nexus.Core |
| src/Files.Storage | src/Nexus.FileSystem |
| src/Files.SourceGenerators | src/Nexus.SourceGenerators |
| src/Files.App.Server | src/Nexus.App.Server |
| src/Files.App.BackgroundTasks | src/Nexus.App.BackgroundTasks |
| src/Files.App.Launcher / OpenDialog / SaveDialog | src/Nexus.App.Launcher / OpenDialog / SaveDialog |
| tests/Files.App.UITests | tests/UITests/Nexus.UITests |
| tests/Files.InteractionTests | tests/IntegrationTests/Nexus.IntegrationTests |

Les noms d'assemblies, namespaces (Files.*), identites WinRT et noms des exe/dll restent ceux de Files : les changer touche plus de 1 200 fichiers et le contrat du serveur WinRT, a faire plus tard si besoin. Prochaine etape (2b) : extraire les modules de Nexus.App un par un, avec un build apres chaque module.

## 9. Phase 2b : extraction des modules (suivi)

| Etape | Code deplace | Module | Build x64 |
|---|---|---|---|
| 2b-1 | Utils/CommandLine + ParsedCommandType (analyse de la ligne de commande) | Nexus.Automation (Nexus.Automation.CommandLine) | OK |
| 2b-2 | Services/SizeProvider sauf UserSizeProvider (calcul de taille des dossiers) | Nexus.Operations (Nexus.Operations.SizeProvider) | OK |
| 2b-3 | QuickLook, Seer Pro, PowerToys Peek + IPreviewPopupProvider (apercu en fenetre) ; PreviewPopupService reste dans l'application | Nexus.Preview (Nexus.Preview.PopupProviders) | OK |
| 2b-4 | Requetes Git en lecture seule (depot valide, branches, tete, nom d'origine) + BranchItem ; LibGit2Service garde dialogues et operations | Nexus.Git (Nexus.Git) | OK |
| 2b-5 | TagTerm, TagQueryExpression (requetes par etiquettes) | Nexus.Search (Nexus.Search.Tags) | OK |

Methode : on deplace d'abord le code sans dependance vers l'application (services, interfaces, modeles purs), puis on remplace les dependances restantes par des interfaces definies dans le module.

## 10. Module reseau : noyau (17/12/2026)

Code neuf dans src/Nexus.Network, sans dependance a l'application, teste par tests/UnitTests/Nexus.Network.Tests.

| Partie | Role |
|---|---|
| Discovery/PeerDiscovery | Annonce UDP en broadcast (port 47800, toutes les 3 s), liste des postes, poste perdu apres 10 s sans annonce |
| Protocol/FrameCodec, Messages | Trames TCP : longueur sur 4 octets + en-tete JSON (generation de source, compatible AOT), contenu brut des fichiers ensuite |
| Transfer/LanNode | Ecoute TCP (port 47801). Une connexion = un message de chat ou un transfert. Offre, acceptation par l'utilisateur (5 min max), envoi des fichiers, SHA-256 par fichier, confirmation finale |
| Transfer/TransferPaths | Dossiers envoyes avec leur nom, chemins recus verifies (pas de "..", pas de chemin absolu), fichier existant jamais ecrase ("nom (2).ext") |
| Security/TlsConnectionSecurity, NodeCertificate | TLS mutuel avec un certificat auto-signe par poste (ECDSA P-256, garde par l'app) |
| Security/PairingCode, ITrustStore | Appairage (choix de Richard) : le poste appele affiche un code a 6 chiffres, l'appelant le saisit. Code calcule a partir des deux certificats et de nonces avec engagement (protection contre l'interception). Postes appaires memorises par identifiant + empreinte du certificat ; chat et transfert refuses sinon |

Integration dans l'app : service `LanNetworkService` (demarre au lancement si le reseau est active), fenetre "Reseau local" (postes, appairage, discussion, envoi avec progression), entrees "Envoyer a un poste du reseau" et "Reseau local" dans le clic droit, notifications Windows. Profil dans LocalFolder\Network, fichiers recus dans Telechargements\NEXUS.

Reste a faire : historique de discussion sur disque, regle de pare-feu a l'installation, glisser-deposer vers un poste.

## 11. Fonction 10 : connexions distantes FTP, SFTP, WebDAV (17/12/2026)

| Element | Role |
|---|---|
| Nexus.Cloud/Remote/IRemoteFileSystem | Interface commune : lister, telecharger, envoyer, creer un dossier, renommer, supprimer |
| FtpRemoteFileSystem | FTP et FTPS (TLS explicite) via FluentFTP |
| SftpRemoteFileSystem | SFTP via SSH.NET (licence MIT), mot de passe ou saisie interactive |
| WebDavRemoteFileSystem | WebDAV HTTP/HTTPS (PROPFIND, GET, PUT, MKCOL, MOVE, DELETE), authentification Basic ou Digest |
| RemoteTrustGate | Cle SSH ou certificat non garanti par une autorite : empreinte SHA-256 montree a l'utilisateur, memorisee s'il l'accepte, alerte si elle change |
| RemoteTransfer | Copie de fichiers et dossiers dans les deux sens, avec progression ; ne remplace jamais un fichier existant ("nom (2).ext") |
| RemoteConnectionStore | connections.json dans LocalFolder\Remote, sans mot de passe |

Dans l'app : fenetre "Connexions distantes" (clic droit dans un dossier) et "Envoyer vers une connexion distante" (clic droit sur des fichiers). Mots de passe dans le coffre d'identifiants Windows (PasswordVault). Glisser-deposer de fichiers vers la fenetre pour les envoyer, double-clic pour ouvrir un dossier ou un fichier.

Tests : tests/UnitTests/Nexus.Cloud.Tests (serveur WebDAV de test en memoire). FTP, FTPS et SFTP verifies a la main contre de vrais serveurs (pyftpdlib, OpenSSH).

Reste a faire : cles SSH privees, ouverture des connexions SFTP/WebDAV dans un onglet de l'explorateur.

## 12. Fonction 1 : recherche instantanee (17/12/2026)

| Element | Role |
|---|---|
| Nexus.Search/Index/FileIndex | Index en memoire des noms de fichiers et dossiers sous des dossiers racines ; sauve dans LocalFolder\Search\index.bin (relu au demarrage, la recherche marche tout de suite) ; tenu a jour par FileSystemWatcher ; reconstruit en arriere-plan au lancement et toutes les 6 h |
| SearchQuery | Mots (tous presents, sans tenir compte des majuscules ni des accents) + filtres ext:pdf / *.pdf, type:dossier / type:fichier, partie\d'un\chemin |
| ContentSearch | Recherche d'une phrase dans les fichiers texte (code, md, csv, json...) et documents Office / OpenDocument (docx, xlsx, pptx, odt...), fichiers de 20 Mo au plus, en parallele |

Mesure (Linux, 115 000 fichiers) : indexation 1,9 s, 21 Mo de memoire, recherche par nom 1 a 45 ms, index sauve 4 Mo.

Dans l'app : fenetre "Recherche instantanee" (Ctrl+Alt+F, ou clic droit dans un dossier). Dossiers indexes par defaut : Bureau, Documents, Telechargements, Images, Musique, Videos, OneDrive ; modifiables dans la fenetre.

Reste a faire : integrer les resultats a la barre de recherche de l'explorateur, index du contenu (aujourd'hui lu a la demande).

## 13. Renommage en masse (17/12/2026)

Fonction 2 de la feuille de route.

- Moteur : `src/Nexus.Operations/Rename/` (RenamePlanner, RenameExecutor, ExifDate). Aucune dependance a l'app.
- Modele de nom : `{name}`, `{n:3}` (compteur), `{date:format}` (date de modification), `{exif:format}` (date de prise de vue JPEG), `{parent}`.
- Rechercher-remplacer en texte ou en expression reguliere, casse, extension en minuscules, compteur (debut et pas), ordre par nom ou par date.
- Apercu en direct avec les conflits (nom invalide, doublon, element deja present). Le renommage se fait en deux temps par noms temporaires, avec retour arriere en cas d'echec, et il peut etre annule.
- App : fenetre "Renommage avance" (`Views/BulkRename`), commande `OpenBulkRename` (Ctrl+Maj+F2 et clic droit). Le renommage simple (F2) et l'ancienne boite de dialogue restent inchanges.
- Tests : `tests/UnitTests/Nexus.Operations.Tests` (12 tests).

## 14. Historique avance et versions (17/12/2026)

Fonction 8 de la feuille de route.

| Element | Role |
|---|---|
| Nexus.Operations/History/OperationJournal | Journal de toutes les operations faites dans NEXUS (creation, renommage, copie, deplacement, corbeille, restauration, suppression definitive), une ligne JSON par operation dans LocalFolder\History\journal.jsonl ; 2000 operations et 180 jours au plus |
| JournalUndo | Dit si une operation peut encore etre annulee en regardant le disque (elements disparus, nom d'origine pris, deja annulee) |
| VersionStore | Copies de fichiers dans LocalFolder\Versions ; 20 par fichier, 90 jours, 2 Go au total ; une restauration garde d'abord le contenu actuel |

Dans l'app : fenetre "Historique" (Ctrl+Maj+H, ou clic droit dans un dossier) avec deux onglets. Operations : recherche, filtre, annuler n'importe quelle operation (pas seulement la derniere), ouvrir le dossier. Versions : restaurer, ouvrir une copie, supprimer. Clic droit sur des fichiers : "Enregistrer une version". Option (desactivee par defaut) pour garder une copie des fichiers supprimes definitivement, 50 Mo maximum chacun.

Le journal est alimente depuis StorageHistoryWrapper.AddHistory (meme source que Ctrl+Z) ; Ctrl+Z et Ctrl+Y mettent a jour l'etat "annulee".

Tests : 7 tests de plus dans tests/UnitTests/Nexus.Operations.Tests.

## 15. Espace disque et doublons (17/12/2026)

Fonction 3 de la feuille de route.

| Element | Role |
|---|---|
| Nexus.Operations/Space/SpaceScanner | Mesure la taille de chaque dossier et fichier sous un dossier, sans suivre les liens ni les jonctions ; liste des plus gros fichiers |
| Treemap | Carte des dossiers (treemap "squarified") : rectangles proportionnels aux tailles |
| DuplicateFinder | Doublons par contenu : meme taille, puis meme debut et fin (2 x 64 Ko), puis meme SHA-256 ; choix des copies a enlever (garder la plus recente ou la plus ancienne) |

Dans l'app : fenetre "Espace disque" (clic droit dans un dossier) avec trois onglets : Dossiers (carte et liste, double-clic pour descendre, fil d'Ariane pour remonter), Plus gros fichiers, Doublons. Les doublons coches vont a la corbeille par les operations normales de l'app (confirmation, Ctrl+Z, historique) ; une copie de chaque groupe est toujours gardee.

Tests : 4 tests de plus dans tests/UnitTests/Nexus.Operations.Tests.

## 16. Automatisations (17/12/2026)

Fonction 6 de la feuille de route.

| Element | Role |
|---|---|
| Nexus.Automation/Rules/AutomationRule | Regle : dossier surveille (et sous-dossiers), modeles de noms, taille minimale, age minimal ; action : deplacer, copier, renommer, ranger par date, ranger par type, corbeille |
| RuleMatcher | Conditions, dossier cible, nouveau nom ; ignore les fichiers en cours de telechargement, caches et verrous Office ; ne retraite jamais un fichier deja range ou renomme |
| AutomationEngine | Un FileSystemWatcher par dossier ; un fichier est traite quand il ne change plus depuis 2 s et n'est plus verrouille ; "appliquer maintenant" pour les fichiers deja presents ; ne remplace jamais un fichier ("nom (2).ext") |
| RuleStore | rules.json dans LocalFolder\Automation |

Dans l'app : fenetre "Automatisations" (clic droit dans un dossier) : liste des regles, editeur, journal d'activite. Les regles tournent des le lancement de NEXUS. La corbeille passe par FileOperationsHelpers.

Tests : tests/UnitTests/Nexus.Automation.Tests (6 tests, net10.0, tournent aussi sous Linux).

## 17. Terminal integre (17/12/2026)

Fonction 9 de la feuille de route.

| Element | Role |
|---|---|
| Nexus.App/Utils/Terminal/PseudoConsoleSession | Lance un interpreteur dans une pseudo-console Windows (ConPTY, CsWin32), dans le dossier choisi ; entree, sortie UTF-8, redimensionnement, fin du processus |
| TerminalShell | Interpreteurs detectes : PowerShell 7, Windows PowerShell, invite de commandes, WSL, Git Bash |
| Assets/Terminal | xterm.js 6.0.0 et addon-fit 0.11.0 (MIT, xterm-LICENSE.txt), page index.html et pont terminal.js |
| Views/Terminal | Fenetre "Terminal integre" : WebView2 (hote virtuel terminal.nexus), choix de l'interpreteur (memorise), relancer, nouvelle fenetre |

Ouverture : Alt+Maj+T ou clic droit dans un dossier (ou sur un dossier). Ctrl+C copie quand du texte est selectionne, Ctrl+V colle. Quand l'interpreteur se termine, Entree le relance. Le terminal externe (Ctrl+`) reste disponible.

Tests : tests/UnitTests/Nexus.Terminal.Tests (4 tests, Windows : sortie, dossier de depart, saisie, arret).

## 18. Dossiers partages LAN et synchronisation (17/12/2026)

Fonction 4 de la feuille de route. S'appuie sur le module reseau : seuls les postes appaires (TLS + code) y ont acces.

| Element | Role |
|---|---|
| Nexus.Network/Shares/SharedFolder | Dossier partage en lecture seule, pour tous les postes appaires ou une liste de postes |
| ShareAccess | Resout un chemin dans un partage sans jamais en sortir (refuse "..", chemins absolus et liens) ; liste un dossier |
| LanNode.Shares | Messages ShareList, ShareBrowse (listes par paquets de 1000), ShareFileRequest ; fichier verifie par SHA-256, date de modification conservee |
| ShareSync | Synchronisation a sens unique vers un dossier local : copie les fichiers nouveaux ou modifies, ne supprime jamais rien ; si le fichier local a aussi change, il est garde et la version distante est enregistree a cote ("nom (poste).ext") |
| ShareStore | shares.json dans LocalFolder\Network : partages et copies synchronisees |

Dans l'app : fenetre "Dossiers partages" (clic droit dans un dossier) avec trois onglets : mes dossiers partages, sur le reseau (parcourir le partage d'un poste, copier dans Telechargements\NEXUS), copies synchronisees (automatique toutes les 15 min quand le poste est en ligne, ou a la demande). Clic droit sur un dossier : "Partager sur le reseau local".

Tests : tests/UnitTests/Nexus.Network.Tests/ShareTests.cs (7 tests, tournent aussi sous Linux).

## 19. Presse-papiers reseau (17/12/2026)

Fonction 5 de la feuille de route. Reservee aux postes appaires (TLS + code).

| Element | Role |
|---|---|
| LanNode.Clipboard | Messages ClipboardPush / ClipboardAck : texte (256 Ko max) et image PNG (32 Mo max) ; refuse si le destinataire n'accepte pas le presse-papiers |
| LanNetworkService.Clipboard | Envoi du presse-papiers courant (fichiers copies : envoyes comme un transfert normal) ; reception : contenu place dans le presse-papiers local, ligne dans le chat et notification |

Dans la fenetre "Reseau local" : bouton presse-papiers a cote du chat (envoi vers le poste choisi), cases "Recevoir le presse-papiers des autres postes" (active par defaut) et "Partager automatiquement mon presse-papiers" (desactive par defaut, envoie chaque copie aux postes appaires en ligne).

Tests : tests/UnitTests/Nexus.Network.Tests/ClipboardTests.cs (4 tests, tournent aussi sous Linux).

## 20. Coffre chiffre (17/12/2026)

Fonction 7 de la feuille de route. Code dans Nexus.Security/Vault (net10.0, sans dependance a l'app).

| Element | Role |
|---|---|
| VaultCrypto | Mot de passe > cle par PBKDF2-SHA256 (600 000 iterations) ; cle maitre aleatoire enveloppee par AES-256-GCM ; une cle par fichier (HKDF) ; fichiers chiffres par blocs de 64 Ko, chaque bloc authentifie avec son numero et un drapeau "dernier" (modification, troncature ou echange de fichiers detectes) |
| EncryptedVault | Dossier du coffre : vault.json (sans secret), index.nxv (noms, tailles, dates, chiffre), data/<id>.nxv. Ajout de fichiers ou dossiers, extraction (date conservee), renommage, suppression, changement de mot de passe sans rechiffrer les fichiers |

Dans l'app : fenetre "Coffre chiffre" (clic droit dans un dossier) : creer ou deverrouiller un coffre, ajouter des fichiers (bouton ou glisser-deposer), ouvrir (copie temporaire supprimee au verrouillage), extraire, renommer, supprimer, changer le mot de passe. Verrouillage automatique apres 10 minutes sans activite et a la fermeture. Clic droit sur des elements : "Ajouter au coffre chiffre" (les originaux ne sont pas modifies).

Tests : tests/UnitTests/Nexus.Security.Tests (16 tests, tournent aussi sous Linux).

## 21. Version portable, etape 1 : donnees et reglages (17/12/2026)

Files.Storage.AppStorage remplace les appels directs a ApplicationData.Current et Package.Current :

| Version installee (MSIX) | Version portable (sans identite de paquet) |
|---|---|
| ApplicationData.Current.LocalFolder, LocalCacheFolder, RoamingFolder | Data\Local, Data\Cache, Data\Roaming a cote de l'exe |
| LocalSettings | Data\settings.json (PortableSettings : types conserves, partage entre processus par un mutex nomme) |
| Package.Current.Id (nom, famille, version), InstalledPath | "NEXUS.Portable", version de l'assembly, dossier de l'exe |

La detection est automatique (Package.Current leve une exception sans identite de paquet). Limites connues a ce stade : etiquettes et dispositions restent dans HKCU\Software\Files Community\NEXUS.Portable ; la recherche en langage naturel (fonction a acces limite) est desactivee en portable. Etapes suivantes : serveur interne sans manifeste, puis build autonome signe.

## 22. Destruction securisee (17/12/2026)

Fonction 7 de la feuille de route 2. Code dans Nexus.Security/Shred (net10.0, sans dependance a l'app).

| Element | Role |
|---|---|
| SecureEraser | Ecrase chaque fichier avec des donnees aleatoires (1 passe par defaut, ecriture directe sur le disque), le vide, le renomme au hasard puis le supprime ; dossiers traites recursivement ; un lien est supprime sans toucher a sa cible ; les erreurs sont listees sans arreter le reste |

Dans l'app : clic droit sur des elements, "Destruction securisee", avec confirmation (pas de Corbeille). Progression et annulation dans le centre d'etat. Limite : sur SSD et dossiers cloud synchronises, le disque peut garder d'anciens blocs.

Tests : tests/UnitTests/Nexus.Security.Tests/ShredTests.cs (5 tests, tournent aussi sous Linux).

## 23. Comparaison de dossiers et de fichiers (17/12/2026)

Fonction 2 de la feuille de route 2. Nouveau module Nexus.Sync (net10.0, sans dependance a l'app), qui servira aussi a la synchronisation.

| Element | Role |
|---|---|
| Compare/FolderComparer | Compare deux arborescences par chemin relatif : identique, seulement a gauche ou a droite, plus recent d'un cote, contenu different (SHA-256, en option), fichier contre dossier ; tolerance de 2 s sur les dates ; liens ignores |
| Compare/TextDiff | Differences ligne a ligne (algorithme de Myers), option "ignorer les espaces", mise en vis-a-vis pour l'affichage cote a cote |

Dans l'app : clic droit sur un ou deux elements, "Comparer". Fenetre a deux chemins (saisie ou Parcourir), inversion des cotes. Dossiers : liste des differences, double-clic sur un fichier present des deux cotes pour le comparer. Fichiers texte (10 Mo max) : cote a cote avec lignes colorees. Images : cote a cote. Autres fichiers : identiques ou differents.

Tests : tests/UnitTests/Nexus.Sync.Tests/CompareTests.cs (9 tests, tournent aussi sous Linux).

## 24. Synchronisation de dossiers (17/12/2026)

Fonction 1 de la feuille de route 2. Code dans Nexus.Sync/Sync (net10.0), sur la base de la comparaison (section 23).

| Element | Role |
|---|---|
| FolderSync | Trois modes : miroir (la destination devient identique a la source, les elements en trop vont dans .nexus-sync-trash a la racine de la destination, jamais effaces), mise a jour (copie les fichiers nouveaux ou plus recents, ne supprime rien), deux sens (le plus recent gagne, ne supprime rien) ; copie par fichier temporaire puis remplacement, date conservee ; conflits signales sans rien ecraser |
| SyncJobStore | jobs.json dans LocalFolder\Sync : nom, dossiers, mode, intervalle, dernier resultat |

Dans l'app : clic droit dans un dossier ou sur un dossier, "Synchroniser des dossiers". Fenetre avec la liste des synchronisations, l'editeur, l'apercu des changements et la progression. Synchronisation automatique toutes les 15 min a 24 h, tant que NEXUS est ouvert (FolderSyncService). Entre deux PC : chemin reseau \\PC\partage (partage Windows).

Tests : tests/UnitTests/Nexus.Sync.Tests/SyncTests.cs (5 tests, tournent aussi sous Linux).

## 25. Sauvegarde versionnee (17/12/2026)

Fonction 5 de la feuille de route 2. Code dans Nexus.Sync/Versioning (net10.0).

| Element | Role |
|---|---|
| VersionedBackup | Chaque sauvegarde cree un dossier date (aaaa-mm-jj_hh-mm-ss) avec la liste complete des fichiers (manifest.json) et seulement les fichiers modifies (data\) ; dossier ecrit en ".partial" puis renomme, donc une sauvegarde interrompue ne compte pas ; pas de nouvelle version sans changement ; au-dela du nombre de versions gardees, la plus ancienne est fusionnee dans la suivante ; restauration d'une version entiere, d'un dossier ou d'un fichier |
| BackupJobStore | backups.json dans LocalFolder\Sync |

Destination : disque externe, pCloud Drive (lecteur P:) ou chemin reseau ; refusee si elle est dans le dossier sauvegarde.

Dans l'app : clic droit dans un dossier ou sur un dossier, "Sauvegarde versionnee" (fenetre : liste des sauvegardes, versions, "Restaurer la version dans..."). Clic droit sur un fichier, "Versions precedentes" : versions trouvees dans les sauvegardes NEXUS, restauration en copie a cote du fichier. Sauvegardes automatiques par FolderSyncService (meme planificateur que la synchronisation).

Tests : tests/UnitTests/Nexus.Sync.Tests/BackupTests.cs (4 tests, tournent aussi sous Linux).

## 26. Etiquettes de couleur et notes (17/12/2026)

Fonction 4 de la feuille de route 2. Les etiquettes de couleur existent deja dans Files (FileTagsManager, flux NTFS ":files"). NEXUS ajoute les notes et une fenetre de filtres.

| Element | Role |
|---|---|
| Nexus.Search/Notes/NoteIndex | Index des notes (notes.json dans LocalFolder\Notes), suit les renommages, retire les notes d'elements disparus ; Filter fusionne elements etiquetes et notes, filtre par etiquettes (toutes requises), texte (nom ou note, sans casse ni accents) et dossier |
| FileNotesService (app) | Note ecrite aussi dans le flux NTFS ":nexus.note" de l'element (suit les deplacements sur le meme disque), date et lecture seule conservees ; sur FAT ou cloud, index seul |

Dans l'app : clic droit sur un element, "Note..." ; clic droit dans un dossier, "Etiquettes et notes" (filtres par etiquette, recherche, limite au dossier courant ; double-clic ouvre le dossier dans un nouvel onglet).

Tests : tests/UnitTests/Nexus.Search.Tests/NoteIndexTests.cs (3 tests, tournent aussi sous Linux).

## 27. Outils images en lot (17/12/2026)

Fonction 6 de la feuille de route 2. Code dans Nexus.Operations/Images (codecs Windows : Windows.Graphics.Imaging).

| Element | Role |
|---|---|
| ImageBatch | Redimensionne (grand cote maximal, jamais d'agrandissement), convertit (JPEG, PNG, TIFF, BMP, GIF ou format d'origine) et compresse (qualite JPEG) ; lit aussi HEIC, WebP, JPEG XR si le codec est installe ; photos remises droites selon l'EXIF ; metadonnees (position, appareil) non copiees ; originaux jamais modifies, nom libre "nom (2).ext" en cas de doublon |

Dans l'app : selectionner des images, clic droit, "Redimensionner et convertir les images". Sortie par defaut : sous-dossier "Images converties", ouvert dans un nouvel onglet a la fin. Progression et annulation dans le centre d'etat.

Tests : tests/UnitTests/Nexus.Operations.Tests/ImageBatchTests.cs (3 tests, Windows seulement).

## 28. Recherche dans le contenu PDF et Office (17/12/2026)

Fonction 9 de la feuille de route 2. Etend le mode Contenu de la recherche instantanee (Ctrl+Alt+F), code dans Nexus.Search/Index.

| Element | Role |
|---|---|
| PdfText | Extraction du texte des PDF sans dependance : flux bruts ou FlateDecode, tables ToUnicode (bfchar, bfrange), operateurs Tj, TJ, ' et " ; PDF chiffres ou scannes (images) non lus |
| LegacyText | Anciens formats Office (.doc, .xls, .ppt : sequences de texte UTF-16 et 8 bits) et RTF (groupes de mise en forme ignores, accents \'hh et \uN) |
| ContentSearch | .pdf, .doc, .xls, .ppt et .rtf ajoutes aux formats deja lus (texte, .docx, .xlsx, .pptx, .odt) ; un fichier illisible est ignore sans arreter la recherche |

Tests : tests/UnitTests/Nexus.Search.Tests/ExtractedTextTests.cs (3 tests, Linux OK).

## 29. Tableau de bord (17/12/2026)

Fonction 10 de la feuille de route 2. Fenetre "Tableau de bord" (Ctrl+Alt+D ou clic droit sur le fond d'un dossier), rafraichie toutes les 2 secondes.

| Element | Role |
|---|---|
| Nexus.Network/Status/SystemStatus | Cartes reseau actives (adresses, vitesse, octets recus et envoyes, debit entre deux mesures) et disques prets (taille, espace libre, pourcentage utilise) |
| DashboardViewModel | Reseau local NEXUS (etat, postes en ligne et appaires, demandes en attente), cartes reseau et debit, operations du centre d'etat (copies, transferts, images, destruction), taches de synchro et de sauvegarde avec derniere execution, disques (barre rouge au-dela de 90 %) |
| DashboardPage / DashboardWindow | Quatre cartes ; boutons vers "Reseau local", "Synchroniser des dossiers" et "Espace disque" |

Tests : tests/UnitTests/Nexus.Network.Tests/SystemStatusTests.cs (3 tests, Linux OK).

## 30. Double panneau facon Total Commander (17/12/2026)

Fonction 8 de la feuille de route 2. Files a deja deux volets (Ctrl+Maj+V ou Ctrl+Maj+H, passage de l'un a l'autre Ctrl+Maj+Fleche, reglage "toujours ouvrir en double volet"). NEXUS ajoute les commandes de Total Commander, dans Actions/DualPane :

| Commande | Raccourci | Role |
|---|---|---|
| Copier vers l'autre volet | Maj+F5 | Copie la selection dans le dossier de l'autre volet (dialogue de confirmation et conflits habituels, annulable par Ctrl+Z) |
| Deplacer vers l'autre volet | Maj+F6 | Meme chose en deplacement |
| Inverser les volets | Ctrl+U | Echange les dossiers des deux volets |
| Comparer les volets | - | Ouvre la comparaison de dossiers (section 23) sur les deux volets |

Aussi dans le clic droit quand deux volets sont ouverts. F5 reste "Actualiser" comme dans Files.

## 31. Visionneuse etendue (17/12/2026)

Fonction 3 de la feuille de route 2, dans le volet d'apercu (Alt+P).

| Format | Apercu |
|---|---|
| STL, OBJ, PLY, glTF, GLB, 3MF | Modele 3D interactif (rotation, zoom, dimensions et nombre de triangles) : three.js 0.187 dans WebView2, Assets/Viewer3D (viewer.js = viewer.src.js regroupe par esbuild, licence MIT dans three-LICENSE.txt) |
| IFC (2x3, 4) | Resume lu sans geometrie : schema, projet, site, batiment, logiciel, auteur, niveaux avec altitude, nombre d'elements par type (IfcWall, IfcDoor...) ; Nexus.Preview/Cad/IfcSummary |
| DWG | Version AutoCAD et vignette integree au fichier (PNG ou BMP) ; si DWG TrueView est installe, son gestionnaire d'apercu est utilise ; Nexus.Preview/Cad/DwgInfo |
| PDF | Pages rendues par Windows.Data.Pdf quand aucun gestionnaire d'apercu PDF (Edge, Acrobat) n'est installe |
| Video, audio | Lecteur deja present dans Files (MediaPreview) |

Tests : tests/UnitTests/Nexus.Preview.Tests/CadTests.cs (2 tests ; le projet compile les sources de Nexus.Preview/Cad, Linux OK).

Pour regenerer viewer.js : npm i three@0.187.0 esbuild, puis esbuild viewer.src.js --bundle --minify --format=iife --target=es2020 --outfile=viewer.js.
