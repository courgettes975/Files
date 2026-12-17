# Installateurs

- msix/ : version installee (paquet MSIX, comme Files aujourd'hui).
- portable/ : version portable (build non empaquete, autonome, reglages a cote de l'exe).

Voir docs/correspondance.md, section 5.

## Paquet MSIX signe

installers/msix/Build-SignedMsix.ps1 construit le paquet en Release et le signe avec un certificat de signature de code du magasin Windows (SSL.com eSigner CKA : la cle reste chez SSL.com). L'editeur du paquet devient le sujet du certificat pendant le build, puis le manifeste est remis a l'identique.

A lancer depuis le shell developpeur Visual Studio x64 :

    .\installers\msix\Build-SignedMsix.ps1 -Thumbprint <empreinte> -Version 1.0.0.0

Le paquet signe est dans artifacts\msix.

Par defaut (-Channel Release), le script construit la version definitive "NEXUS" (identite Nexus, protocole nexus:, tuiles Release) a partir du commit courant, dans un worktree git temporaire : la copie de travail n'est pas modifiee. -Channel Dev construit la copie de travail telle quelle ("NEXUS - Dev").
