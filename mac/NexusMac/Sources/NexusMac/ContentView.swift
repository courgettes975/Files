import Quartz
import SwiftUI

struct ContentView: View {
    @State private var window = WindowModel()

    var body: some View {
        @Bindable var window = window
        NavigationSplitView {
            SidebarView()
                .navigationSplitViewColumnWidth(min: 170, ideal: 210, max: 300)
        } detail: {
            VStack(spacing: 0) {
                if window.tabs.count > 1 { TabBar() ; Divider() }
                HSplitView {
                    TabContent(tab: window.tab)
                        .frame(minWidth: 400, maxWidth: .infinity, maxHeight: .infinity)
                    if (window.showPreview || window.showInfo) && window.tab.tool == nil {
                        SidePanel()
                            .frame(minWidth: 240, idealWidth: 300, maxWidth: 520, maxHeight: .infinity)
                    }
                }
            }
        }
        .navigationTitle(window.pane.title)
        .toolbar { MainToolbar() }
        .environment(window)
        .focusedSceneValue(\.windowModel, window)
        .alert("Renommer", isPresented: Binding(get: { window.renaming != nil }, set: { if !$0 { window.renaming = nil } })) {
            TextField("Nom", text: $window.renameText)
            Button("Renommer") { window.commitRename() }
            Button("Annuler", role: .cancel) { window.renaming = nil }
        }
        .sheet(isPresented: Binding(get: { window.editingNote != nil }, set: { if !$0 { window.editingNote = nil } })) {
            VStack(alignment: .leading) {
                Text("Note : \(window.editingNote?.lastPathComponent ?? "")").font(.headline)
                TextEditor(text: $window.noteText).font(.body).frame(minWidth: 380, minHeight: 160)
                HStack {
                    Spacer()
                    Button("Annuler", role: .cancel) { window.editingNote = nil }
                    Button("Enregistrer") { window.commitNote() }.keyboardShortcut(.defaultAction)
                }
            }
            .padding()
        }
        .alert("Erreur", isPresented: Binding(get: { window.alert != nil }, set: { if !$0 { window.alert = nil } })) {
            Button("OK", role: .cancel) {}
        } message: {
            Text(window.alert ?? "")
        }
        .frame(minWidth: 760, minHeight: 440)
        .onAppear {
            JobScheduler.shared.start()
            EventCenter.shared.start()
        }
        .modifier(QuestionsOverlay())
    }
}

/// One or two panes for the current tab.
struct TabContent: View {
    let tab: TabModel

    var body: some View {
        if let tool = tab.tool {
            ToolView(tool: tool, tab: tab).id(tab.id)
        } else {
            panes
        }
    }

    private var panes: some View {
        HSplitView {
            ForEach(Array(tab.panes.enumerated()), id: \.element.id) { index, pane in
                PaneView(pane: pane, isActive: tab.activeIndex == index) { tab.activeIndex = index }
                    .frame(minWidth: 300, maxWidth: .infinity, maxHeight: .infinity)
            }
        }
        .id(tab.id)
    }
}

struct TabBar: View {
    @Environment(WindowModel.self) private var window

    var body: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 4) {
                ForEach(window.tabs) { tab in
                    let selected = tab.id == window.selectedTab
                    HStack(spacing: 6) {
                        Image(systemName: tab.tool?.symbol ?? (tab.isDual ? "rectangle.split.2x1" : "folder"))
                        Text(tab.title).lineLimit(1)
                        Button { window.closeTab(tab.id) } label: { Image(systemName: "xmark").font(.caption2) }
                            .buttonStyle(.borderless)
                    }
                    .padding(.horizontal, 10).padding(.vertical, 4)
                    .background(selected ? Color.accentColor.opacity(0.18) : Color.secondary.opacity(0.08), in: RoundedRectangle(cornerRadius: 6))
                    .onTapGesture { window.selectedTab = tab.id }
                    .dropDestination(for: URL.self) { urls, _ in
                        window.operations.run(.copy, sources: urls, to: tab.active.url)
                        return true
                    }
                }
                Button { window.newTab() } label: { Image(systemName: "plus") }.buttonStyle(.borderless)
            }
            .padding(.horizontal, 8).padding(.vertical, 4)
        }
    }
}

struct MainToolbar: ToolbarContent {
    @Environment(WindowModel.self) private var window

    var body: some ToolbarContent {
        ToolbarItemGroup {
            OperationsButton()
            Button { window.openTool(.search) } label: { Label("Recherche", systemImage: "magnifyingglass") }
            Button { window.newFolder() } label: { Label("Nouveau dossier", systemImage: "folder.badge.plus") }
            Button { window.newTab() } label: { Label("Nouvel onglet", systemImage: "plus.square.on.square") }
            Button { window.tab.toggleDual() } label: { Label("Double panneau", systemImage: window.tab.isDual ? "rectangle" : "rectangle.split.2x1") }
                .help("Double panneau")
            Toggle(isOn: Binding(get: { window.showPreview }, set: { window.showPreview = $0 })) {
                Label("Apercu", systemImage: "eye")
            }
            Toggle(isOn: Binding(get: { window.showInfo }, set: { window.showInfo = $0 })) {
                Label("Proprietes", systemImage: "info.circle")
            }
        }
    }
}

/// Progress of copies and moves.
struct OperationsButton: View {
    @Environment(WindowModel.self) private var window
    @State private var shown = false

    var body: some View {
        let center = window.operations
        if !center.operations.isEmpty {
            Button { shown.toggle() } label: {
                if center.active.isEmpty {
                    Label("Operations", systemImage: "checkmark.circle")
                } else {
                    ProgressView(value: center.active.first?.fraction ?? 0).progressViewStyle(.circular).controlSize(.small)
                }
            }
            .popover(isPresented: $shown) {
                VStack(alignment: .leading, spacing: 10) {
                    ForEach(center.operations) { op in
                        VStack(alignment: .leading, spacing: 3) {
                            Text(op.title).font(.callout)
                            if op.finished {
                                Text(op.errors.isEmpty ? "Termine" : op.errors.joined(separator: "\n"))
                                    .font(.caption).foregroundStyle(op.errors.isEmpty ? Color.secondary : Color.red)
                            } else {
                                HStack {
                                    ProgressView(value: op.fraction)
                                    Button("Annuler") { op.cancelled = true }.controlSize(.small)
                                }
                                Text(op.current).font(.caption).foregroundStyle(.secondary)
                            }
                        }
                    }
                    Button("Effacer les operations terminees") { center.clearFinished() }.controlSize(.small)
                }
                .padding()
                .frame(width: 360)
            }
        }
    }
}

/// Preview and properties of the selection.
struct SidePanel: View {
    @Environment(WindowModel.self) private var window

    var body: some View {
        let item = window.pane.selectedItems.first
        VSplitView {
            if window.showPreview {
                Group {
                    if let item { QuickLookView(url: item.url) } else { ContentUnavailableView("Aucune selection", systemImage: "eye.slash") }
                }
                .frame(minHeight: 160, maxHeight: .infinity)
            }
            if window.showInfo {
                Group {
                    if let item { InfoPanel(item: item).id(item.url) } else { InfoPanel(item: FileItem(url: window.pane.url)).id(window.pane.url) }
                }
                .frame(minHeight: 160, maxHeight: .infinity)
            }
        }
    }
}

struct QuickLookView: NSViewRepresentable {
    let url: URL

    func makeNSView(context: Context) -> QLPreviewView {
        let view = QLPreviewView(frame: .zero, style: .normal)!
        view.autostarts = true
        return view
    }

    func updateNSView(_ view: QLPreviewView, context: Context) {
        if (view.previewItem as? URL) != url { view.previewItem = url as NSURL }
    }
}

/// General properties, folder size and checksums (computed by the Nexus.Core module).
struct InfoPanel: View {
    let item: FileItem
    @State private var folderSize: String?
    @State private var hashes: [String: String] = [:]
    @State private var hashing = false
    @State private var hashTask: Task<Void, Never>?

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 10) {
                HStack {
                    Image(nsImage: IconCache.icon(for: item.url)).resizable().frame(width: 48, height: 48)
                    Text(item.name).font(.headline).textSelection(.enabled)
                }
                Grid(alignment: .leading, horizontalSpacing: 10, verticalSpacing: 4) {
                    row("Type", item.kind)
                    row("Taille", item.isBrowsable ? (folderSize ?? "Calcul...") : item.sizeText)
                    row("Cree le", item.created.shortText)
                    row("Modifie le", item.modified.shortText)
                    row("Emplacement", item.url.deletingLastPathComponent().path)
                }
                .font(.callout)
                if !item.isDirectory {
                    Divider()
                    HStack {
                        Text("Sommes de controle").font(.subheadline.bold())
                        Spacer()
                        if hashing {
                            ProgressView().controlSize(.small)
                            Button("Annuler") { hashTask?.cancel() }.controlSize(.small)
                        } else if hashes.isEmpty {
                            Button("Calculer") { computeHashes() }.controlSize(.small)
                        }
                    }
                    ForEach(["CRC32", "MD5", "SHA1", "SHA256"], id: \.self) { name in
                        if let value = hashes[name] {
                            VStack(alignment: .leading) {
                                Text(name).font(.caption).foregroundStyle(.secondary)
                                Text(value).font(.caption.monospaced()).textSelection(.enabled)
                            }
                        }
                    }
                }
            }
            .padding()
            .frame(maxWidth: .infinity, alignment: .leading)
        }
        .task {
            guard item.isBrowsable else { return }
            let url = item.url
            let total = await Task.detached { FolderSize.compute(url) }.value
            folderSize = ByteCountFormatter.string(fromByteCount: total.bytes, countStyle: .file) + " (\(total.files) fichiers)"
        }
        .onDisappear { hashTask?.cancel() }
    }

    private func row(_ title: String, _ value: String) -> some View {
        GridRow {
            Text(title).foregroundStyle(.secondary)
            Text(value).textSelection(.enabled).lineLimit(3)
        }
    }

    private func computeHashes() {
        hashing = true
        hashTask = Task {
            do {
                _ = try await Bridge.shared.run("hash", ["path": item.url.path]) { progress in
                    if let dict = progress as? [String: Any], let name = dict["algorithm"] as? String, let value = dict["value"] as? String {
                        hashes[name] = value
                    }
                }
            } catch {}
            hashing = false
        }
    }
}

enum FolderSize {
    static func compute(_ url: URL) -> (bytes: Int64, files: Int) {
        guard let enumerator = FileManager.default.enumerator(at: url, includingPropertiesForKeys: [.totalFileAllocatedSizeKey, .isRegularFileKey]) else { return (0, 0) }
        var bytes: Int64 = 0
        var files = 0
        for case let file as URL in enumerator {
            guard let values = try? file.resourceValues(forKeys: [.totalFileAllocatedSizeKey, .isRegularFileKey]), values.isRegularFile == true else { continue }
            bytes += Int64(values.totalFileAllocatedSize ?? 0)
            files += 1
        }
        return (bytes, files)
    }
}
