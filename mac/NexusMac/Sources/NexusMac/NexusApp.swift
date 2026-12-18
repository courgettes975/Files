import AppKit
import SwiftUI

@main
struct NexusApp: App {
    @FocusedValue(\.windowModel) private var window

    var body: some Scene {
        WindowGroup("NEXUS") {
            ContentView()
        }
        Settings {
            SettingsView()
        }
        .commands {
            CommandGroup(after: .newItem) {
                Button("Nouvel onglet") { window?.newTab() }.keyboardShortcut("t")
                Button("Fermer l'onglet") { window?.closeTab() }.keyboardShortcut("w", modifiers: [.command, .shift])
                Divider()
                Button("Nouveau dossier") { window?.newFolder() }.keyboardShortcut("n", modifiers: [.command, .shift])
                Button("Nouveau fichier texte") { window?.newFile() }.keyboardShortcut("n", modifiers: [.command, .option])
                Divider()
                Button("Ouvrir") { window?.pane.openSelection() }.keyboardShortcut(.downArrow)
                Button("Renommer") { window?.beginRename() }.keyboardShortcut(.return, modifiers: [])
                Button("Rechercher") { window?.openTool(.search) }.keyboardShortcut("f")
                Button("Dupliquer") { window?.duplicateSelection() }.keyboardShortcut("d")
                Button("Mettre a la corbeille") { window?.trashSelection() }.keyboardShortcut(.delete)
                Button("Coup d'oeil") { NotificationCenter.default.post(name: .quickLook, object: nil) }.keyboardShortcut("y")
            }
            CommandGroup(replacing: .pasteboard) {
                Button("Couper") { window?.copy(cut: true) }.keyboardShortcut("x")
                Button("Copier") { window?.copy() }.keyboardShortcut("c")
                Button("Coller") { window?.paste() }.keyboardShortcut("v")
                Button("Tout selectionner") { window?.selectAll() }.keyboardShortcut("a")
                Divider()
                Button("Copier le chemin") { window?.copyPath() }.keyboardShortcut("c", modifiers: [.command, .option])
            }
            CommandMenu("Outils") {
                ForEach(Tool.allCases) { tool in
                    Button(tool.title) { window?.openTool(tool) }
                }
            }
            CommandMenu("Aller") {
                Button("Precedent") { window?.pane.goBack() }.keyboardShortcut("[")
                Button("Suivant") { window?.pane.goForward() }.keyboardShortcut("]")
                Button("Dossier parent") { window?.pane.goUp() }.keyboardShortcut(.upArrow)
                Divider()
                Button("Accueil") { window?.pane.navigate(to: URL(fileURLWithPath: NSHomeDirectory())) }.keyboardShortcut("h", modifiers: [.command, .shift])
                Button("Onglet suivant") { window?.selectTab(offset: 1) }.keyboardShortcut("}")
                Button("Onglet precedent") { window?.selectTab(offset: -1) }.keyboardShortcut("{")
            }
            CommandGroup(after: .sidebar) {
                Button("Liste") { window?.pane.viewMode = .list }.keyboardShortcut("1")
                Button("Icones") { window?.pane.viewMode = .grid }.keyboardShortcut("2")
                Button("Colonnes") { window?.pane.viewMode = .columns }.keyboardShortcut("3")
                Divider()
                Button("Double panneau") { window?.tab.toggleDual() }.keyboardShortcut("d", modifiers: [.command, .shift])
                Button("Inverser les panneaux") { window?.tab.swapPanes() }.keyboardShortcut("u", modifiers: [.command, .shift])
                Button("Copier vers l'autre panneau") { window?.transferToOtherPane(move: false) }.keyboardShortcut(KeyEquivalent(Character(UnicodeScalar(NSF5FunctionKey)!)), modifiers: [])
                Button("Deplacer vers l'autre panneau") { window?.transferToOtherPane(move: true) }.keyboardShortcut(KeyEquivalent(Character(UnicodeScalar(NSF6FunctionKey)!)), modifiers: [])
                Divider()
                Button("Afficher les fichiers caches") { window?.pane.showHidden.toggle() }.keyboardShortcut(".", modifiers: [.command, .shift])
                Button("Apercu") { window?.showPreview.toggle() }.keyboardShortcut("p", modifiers: [.command, .shift])
                Button("Proprietes") { window?.showInfo.toggle() }.keyboardShortcut("i")
                Button("Actualiser") { window?.pane.reload() }.keyboardShortcut("r")
            }
        }
    }
}

struct WindowModelKey: FocusedValueKey {
    typealias Value = WindowModel
}

extension FocusedValues {
    var windowModel: WindowModel? {
        get { self[WindowModelKey.self] }
        set { self[WindowModelKey.self] = newValue }
    }
}
