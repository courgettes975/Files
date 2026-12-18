import QuickLook
import SwiftUI

/// One pane: navigation bar, content in the chosen layout, status bar.
struct PaneView: View {
    @Environment(WindowModel.self) private var window
    @Bindable var pane: PaneModel
    let isActive: Bool
    let activate: () -> Void
    @State private var quickLook: URL?

    var body: some View {
        VStack(spacing: 0) {
            PaneHeader(pane: pane, isActive: isActive)
            Divider()
            ZStack {
                switch pane.viewMode {
                case .list: ListContent(pane: pane)
                case .grid: GridContent(pane: pane)
                case .columns: ColumnsContent(pane: pane)
                }
                if let error = pane.error {
                    ContentUnavailableView("Dossier inaccessible", systemImage: "lock", description: Text(error))
                } else if pane.items.isEmpty && !pane.isLoading {
                    ContentUnavailableView("Dossier vide", systemImage: "folder")
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .dropDestination(for: URL.self) { urls, _ in
                dropInto(pane.url, urls)
            }
            Divider()
            StatusBar(pane: pane)
        }
        .overlay(alignment: .top) {
            if isActive && window.tab.isDual {
                Rectangle().fill(Color.accentColor).frame(height: 2)
            }
        }
        .simultaneousGesture(TapGesture().onEnded(activate))
        .onKeyPress(.space) {
            quickLook = pane.selectedURLs.first
            return quickLook == nil ? .ignored : .handled
        }
        .quickLookPreview($quickLook, in: pane.selectedURLs.isEmpty ? pane.visibleItems.map(\.url) : pane.selectedURLs)
        .onReceive(NotificationCenter.default.publisher(for: .quickLook)) { _ in
            if isActive { quickLook = pane.selectedURLs.first }
        }
    }

    private func dropInto(_ folder: URL, _ urls: [URL]) -> Bool {
        guard !urls.isEmpty else { return false }
        let sameVolume = urls.allSatisfy { Self.volume($0) == Self.volume(folder) }
        window.operations.run(sameVolume ? .move : .copy, sources: urls, to: folder)
        return true
    }

    static func volume(_ url: URL) -> URL? {
        try? url.resourceValues(forKeys: [.volumeURLKey]).volume
    }
}

extension Notification.Name {
    static let quickLook = Notification.Name("NexusQuickLook")
}

/// Back, forward, up, clickable path, filter and layout picker.
struct PaneHeader: View {
    @Bindable var pane: PaneModel
    let isActive: Bool
    @State private var editingPath = false
    @State private var pathText = ""

    var body: some View {
        HStack(spacing: 6) {
            Button(action: pane.goBack) { Image(systemName: "chevron.left") }
                .disabled(!pane.canGoBack).help("Precedent")
            Button(action: pane.goForward) { Image(systemName: "chevron.right") }
                .disabled(!pane.canGoForward).help("Suivant")
            Button(action: pane.goUp) { Image(systemName: "arrow.up") }
                .disabled(!pane.canGoUp).help("Dossier parent")
            if editingPath {
                TextField("Chemin", text: $pathText)
                    .textFieldStyle(.roundedBorder)
                    .onSubmit {
                        let expanded = (pathText as NSString).expandingTildeInPath
                        var isDir: ObjCBool = false
                        if FileManager.default.fileExists(atPath: expanded, isDirectory: &isDir), isDir.boolValue {
                            pane.navigate(to: URL(fileURLWithPath: expanded))
                        }
                        editingPath = false
                    }
                    .onExitCommand { editingPath = false }
            } else {
                Breadcrumbs(pane: pane)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .contentShape(Rectangle())
                    .onTapGesture(count: 2) {
                        pathText = pane.url.path
                        editingPath = true
                    }
            }
            TextField("Filtrer", text: $pane.filter)
                .textFieldStyle(.roundedBorder)
                .frame(width: 140)
            Picker("Affichage", selection: $pane.viewMode) {
                ForEach(ViewMode.allCases) { mode in
                    Image(systemName: mode.symbol).help(mode.label).tag(mode)
                }
            }
            .pickerStyle(.segmented)
            .labelsHidden()
            .frame(width: 110)
        }
        .buttonStyle(.borderless)
        .padding(.horizontal, 8)
        .padding(.vertical, 5)
        .background(isActive ? Color.accentColor.opacity(0.06) : Color.clear)
    }
}

/// The folder path as buttons.
struct Breadcrumbs: View {
    @Environment(WindowModel.self) private var window
    let pane: PaneModel

    var body: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 2) {
                ForEach(Array(chain.enumerated()), id: \.offset) { index, url in
                    if index > 0 {
                        Image(systemName: "chevron.compact.right").foregroundStyle(.tertiary)
                    }
                    Button {
                        pane.navigate(to: url)
                    } label: {
                        HStack(spacing: 3) {
                            if index == 0 {
                                Image(nsImage: IconCache.icon(for: url)).resizable().frame(width: 14, height: 14)
                            }
                            Text(FileManager.default.displayName(atPath: url.path))
                                .fontWeight(index == chain.count - 1 ? .semibold : .regular)
                        }
                    }
                    .buttonStyle(.borderless)
                    .dropDestination(for: URL.self) { urls, _ in
                        window.operations.run(.move, sources: urls, to: url)
                        return true
                    }
                }
            }
        }
    }

    private var chain: [URL] {
        var list: [URL] = []
        var current = pane.url
        while true {
            list.insert(current, at: 0)
            if current.path == "/" { break }
            current = current.deletingLastPathComponent()
        }
        return list
    }
}

struct StatusBar: View {
    let pane: PaneModel

    var body: some View {
        HStack {
            Text(summary)
            Spacer()
            if pane.isLoading { ProgressView().controlSize(.small) }
            Text(pane.freeSpaceText)
        }
        .font(.caption)
        .foregroundStyle(.secondary)
        .padding(.horizontal, 10)
        .padding(.vertical, 4)
    }

    private var summary: String {
        let count = pane.visibleItems.count
        let picked = pane.selectedItems
        if picked.isEmpty { return "\(count) element(s)" }
        let bytes = picked.filter { $0.size > 0 }.reduce(Int64(0)) { $0 + $1.size }
        let sizeText = bytes > 0 ? ", " + ByteCountFormatter.string(fromByteCount: bytes, countStyle: .file) : ""
        return "\(picked.count) selectionne(s) sur \(count)\(sizeText)"
    }
}

/// Right-click menu for items, shared by all layouts.
struct ItemMenu: View {
    @Environment(WindowModel.self) private var window
    let pane: PaneModel
    let urls: Set<URL>

    var body: some View {
        let items = pane.items.filter { urls.contains($0.url) }
        if items.isEmpty {
            Button("Nouveau dossier") { window.newFolder() }
            Button("Nouveau fichier texte") { window.newFile() }
            Button("Coller") { window.paste() }
            Divider()
            Button("Ouvrir dans le Terminal") { window.openInTerminal() }
            Button("Afficher dans le Finder") { window.revealInFinder() }
        } else {
            Button("Ouvrir") { pane.openSelection() }
            if items.count == 1, let item = items.first {
                if item.isBrowsable {
                    Button("Ouvrir dans un nouvel onglet") { window.newTab(item.url) }
                    Button("Epingler dans la barre laterale") { NotificationCenter.default.post(name: .pinFolder, object: item.url) }
                } else {
                    OpenWithMenu(url: item.url)
                }
            }
            Button("Coup d'oeil") { NotificationCenter.default.post(name: .quickLook, object: nil) }
            Divider()
            Button("Couper") { window.copy(cut: true) }
            Button("Copier") { window.copy() }
            Button("Dupliquer") { window.duplicateSelection() }
            if window.tab.isDual {
                Button("Copier vers l'autre panneau") { window.transferToOtherPane(move: false) }
                Button("Deplacer vers l'autre panneau") { window.transferToOtherPane(move: true) }
            }
            Divider()
            Button("Renommer") { window.beginRename(items.first) }.disabled(items.count != 1)
            Button("Renommer en lot...") { window.openTool(.rename) }
            Menu("Tags") {
                ForEach(Tags.all, id: \.self) { tag in
                    let has = items.allSatisfy { $0.tags.contains(tag) }
                    Button { window.setTag(tag, on: items.map(\.url), enabled: !has) } label: {
                        Label(tag, systemImage: has ? "checkmark.circle.fill" : "circle")
                    }
                }
            }
            Button("Note...") { window.beginNote(items.first?.url) }.disabled(items.count != 1)
            Menu("Compresser") {
                ForEach(Archiver.Format.allCases) { format in
                    Button(format.rawValue) { window.compress(items.map(\.url), format: format) }
                }
            }
            if items.count == 1, let item = items.first, Archiver.isArchive(item.url) {
                Button("Extraire ici") { window.extract(item.url) }
            }
            if window.tab.isDual {
                Button("Comparer avec l'autre panneau") { window.openTool(.compare) }
            }
            Button("Ajouter au coffre chiffre...") { window.openTool(.vault) }
            Button("Effacement securise...") { window.openTool(.shred) }
            Button("Copier le chemin") { window.copyPath() }
            Button("Afficher dans le Finder") { window.revealInFinder() }
            Button("Proprietes") { window.showInfo = true }
            Divider()
            Button("Mettre a la corbeille", role: .destructive) { window.trashSelection() }
        }
    }
}

struct OpenWithMenu: View {
    let url: URL

    var body: some View {
        let apps = NSWorkspace.shared.urlsForApplications(toOpen: url)
        Menu("Ouvrir avec") {
            ForEach(apps.prefix(15), id: \.self) { app in
                Button(FileManager.default.displayName(atPath: app.path)) {
                    NSWorkspace.shared.open([url], withApplicationAt: app, configuration: NSWorkspace.OpenConfiguration())
                }
            }
        }
    }
}
