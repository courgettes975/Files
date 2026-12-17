# RLE.Explorer

Explorateur de fichiers pour Windows (WinUI 3 / .NET 10), fork de [Files](https://github.com/files-community/Files) par Files Community.

## Fonctions prevues en plus de Files

- Transfert de fichiers entre postes du meme reseau local.
- Chat entre postes du meme reseau local, avec notifications Windows.
- Version installee (MSIX) et version portable.
- Systeme de plugins.

## Structure

```
src/
  Files.*                    Projets d'origine de Files (renommes en phase 2)
  RLE.Explorer.<Module>/     Modules RLE (Navigation, Operations, Search, Preview, Archives,
                             Cloud, Network, Git, Automation, Plugins, Security, Settings, Localization)
tests/                       UnitTests, IntegrationTests, UITests, PerformanceTests
plugins/ resources/ docs/ scripts/ installers/
```

La correspondance entre le code de Files et les modules RLE est dans [docs/correspondance.md](docs/correspondance.md).

## Build

Windows 10/11, Visual Studio 2022 ou plus recent avec les charges de travail .NET desktop et WinUI, SDK .NET 10. Ouvrir `Files.slnx`.

## Licence

Code d'origine de Files : MIT ([LICENSE-MIT](LICENSE-MIT)) et MPL-2.0 ([LICENSE-MPL](LICENSE-MPL)) selon l'en-tete SPDX de chaque fichier. Voir [LICENSE](LICENSE) et [.github/NOTICE.md](.github/NOTICE.md).
