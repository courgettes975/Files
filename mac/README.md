# NEXUS pour macOS

Application SwiftUI native (Apple Silicon, macOS 14+) qui reutilise les modules portables de NEXUS
(Nexus.Core, Search, Sync, Security, Network, Cloud, Automation, et les dossiers Rename et Space de Nexus.Operations)
grace a un pont .NET compile en NativeAOT (`NexusBridge.dylib`). La version Windows n'est pas modifiee.

## Construire

```bash
mac/build.sh      # NEXUS.app signee avec le Developer ID du trousseau
mac/release.sh    # + DMG signe, notarise si le profil notarytool "NEXUS" existe
```

Il faut le SDK .NET 10 et les outils de developpement Xcode.
Profil de notarisation, a creer une fois : `xcrun notarytool store-credentials NEXUS --apple-id <Apple ID> --team-id ES4YP8B6LY`.

## Contenu

- `NexusBridge/` : pont C# (exports C `nexus_call`, `nexus_start`, `nexus_cancel`, evenements par callback, echanges en JSON).
- `NexusMac/` : appli SwiftUI (paquet Swift, depend de SwiftTerm pour le terminal).
- `Localization/` : francais (langue source) et anglais.

## Differences avec Windows

- Pas de pages Windows des proprietes (NTFS, compatibilite, raccourcis .lnk, bibliotheques, Authenticode), ni registre, ni PowerShell.
- Terminal : SwiftTerm et le shell de l'utilisateur au lieu de ConPTY.
- Archives : outils macOS (bsdtar, ditto, zip) au lieu de 7z.dll ; pas encore d'archives protegees par mot de passe.
- Git : commande `git` de macOS au lieu de LibGit2Sharp (bibliotheque native Windows seulement).
- Tags : tags Finder ; cloud : dossiers de ~/Library/CloudStorage et iCloud Drive.
