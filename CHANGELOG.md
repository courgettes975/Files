# Changelog

## [Non publie]

### Ajoute
- Fork de Files (files-community/Files, commit 856cf8f) sous le nom Nexus.
- Arborescence NEXUS : 13 projets de modules vides dans src/Nexus.*, dossiers tests/, plugins/, resources/, docs/, scripts/, installers/.
- docs/correspondance.md : table de correspondance Files -> modules NEXUS et plan.
- Nom du produit : NEXUS (nom affiche dans le manifeste, modules renommes en Nexus.*).
- Logo NEXUS : icone de l'exe (Logo.ico) et tuiles MSIX (Dev, Preview, Release) regenerees ; sources dans resources/logo/.
- Phase 2a : projets d'origine renommes (Files.App -> Nexus.App, Files.App.Controls -> Nexus.UI, Files.Shared -> Nexus.Core, Files.Storage -> Nexus.FileSystem, etc.), tests deplaces dans tests/UITests et tests/IntegrationTests. Noms d'assemblies et namespaces conserves.
