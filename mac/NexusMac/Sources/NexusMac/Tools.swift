import SwiftUI

/// Tools that open in their own tab, like the pages of NEXUS for Windows.
enum Tool: String, CaseIterable, Identifiable {
    case search, tagsNotes, rename, duplicates, space, compare, sync, backup, vault, archives, shred, network, remote, git, terminal, automation, history

    var id: String { rawValue }

    var title: String { String(localized: String.LocalizationValue(titleKey)) }

    private var titleKey: String {
        switch self {
        case .search: "Recherche"
        case .tagsNotes: "Tags et notes"
        case .rename: "Renommage en lot"
        case .duplicates: "Doublons"
        case .space: "Espace disque"
        case .compare: "Comparer"
        case .sync: "Synchronisation"
        case .backup: "Sauvegarde"
        case .vault: "Coffre chiffre"
        case .archives: "Archives"
        case .shred: "Effacement securise"
        case .network: "Reseau local"
        case .remote: "Connexions distantes"
        case .git: "Git"
        case .terminal: "Terminal"
        case .automation: "Automatisation"
        case .history: "Historique"
        }
    }

    var symbol: String {
        switch self {
        case .search: "magnifyingglass"
        case .tagsNotes: "tag"
        case .rename: "character.cursor.ibeam"
        case .duplicates: "doc.on.doc"
        case .space: "chart.pie"
        case .compare: "arrow.left.arrow.right"
        case .sync: "arrow.triangle.2.circlepath"
        case .backup: "externaldrive.badge.timemachine"
        case .vault: "lock.shield"
        case .archives: "archivebox"
        case .shred: "flame"
        case .network: "network"
        case .remote: "server.rack"
        case .git: "arrow.triangle.branch"
        case .terminal: "terminal"
        case .automation: "gearshape.2"
        case .history: "clock.arrow.circlepath"
        }
    }
}

struct ToolView: View {
    let tool: Tool
    let tab: TabModel

    var body: some View {
        switch tool {
        case .search: SearchTool(tab: tab)
        case .tagsNotes: TagsNotesTool(tab: tab)
        case .rename: RenameTool(tab: tab)
        case .duplicates: DuplicatesTool(tab: tab)
        case .space: SpaceTool(tab: tab)
        case .compare: CompareTool(tab: tab)
        case .sync: SyncTool(tab: tab)
        case .backup: BackupTool(tab: tab)
        case .vault: VaultTool(tab: tab)
        case .archives: ArchivesTool(tab: tab)
        case .shred: ShredTool(tab: tab)
        case .network: NetworkTool(tab: tab)
        case .remote: RemoteTool(tab: tab)
        case .git: GitTool(tab: tab)
        case .terminal: TerminalTool(tab: tab)
        case .automation: AutomationTool(tab: tab)
        case .history: HistoryTool()
        }
    }
}

/// A file or folder returned by the bridge.
struct FoundItem: Identifiable, Hashable {
    let path: String
    let name: String
    let isDirectory: Bool
    let size: Int64
    let modified: Date
    var line: Int = 0
    var excerpt: String = ""

    var id: String { path + "#\(line)" }
    var url: URL { URL(fileURLWithPath: path) }
    var folder: String { (path as NSString).deletingLastPathComponent }
    var sizeText: String { isDirectory ? "--" : ByteCountFormatter.string(fromByteCount: size, countStyle: .file) }

    init?(_ object: Any) {
        guard let dict = object as? [String: Any], let path = dict["path"] as? String else { return nil }
        self.path = path
        name = dict["name"] as? String ?? (path as NSString).lastPathComponent
        isDirectory = dict["isDirectory"] as? Bool ?? false
        size = (dict["size"] as? NSNumber)?.int64Value ?? 0
        modified = ISO8601.parse(dict["modified"] as? String)
        line = dict["line"] as? Int ?? 0
        excerpt = dict["excerpt"] as? String ?? ""
    }
}

enum ISO8601 {
    private static let formatter: ISO8601DateFormatter = {
        let f = ISO8601DateFormatter()
        f.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return f
    }()

    static func parse(_ text: String?) -> Date {
        guard let text else { return .distantPast }
        let trimmed = text.count > 27 ? String(text.prefix(26)) + "Z" : text
        return formatter.date(from: trimmed) ?? ISO8601DateFormatter().date(from: text) ?? .distantPast
    }
}

/// Header shared by the tools.
struct ToolHeader<Content: View>: View {
    let tool: Tool
    @ViewBuilder let content: Content

    var body: some View {
        HStack(spacing: 10) {
            Label(tool.title, systemImage: tool.symbol).font(.title3.bold())
            Spacer()
            content
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 10)
    }
}

// MARK: - Instant search

struct SearchTool: View {
    @Environment(WindowModel.self) private var window
    let tab: TabModel
    @State private var query = ""
    @State private var inContent = false
    @State private var onlyHere = false
    @State private var results: [FoundItem] = []
    @State private var status: [String: Any] = [:]
    @State private var indexing = false
    @State private var indexCount = 0
    @State private var searching = false
    @State private var contentTask: Task<Void, Never>?
    @State private var selection = Set<String>()

    var body: some View {
        VStack(spacing: 0) {
            ToolHeader(tool: .search) {
                if indexing {
                    ProgressView().controlSize(.small)
                    Text("Indexation : \(indexCount) elements").foregroundStyle(.secondary)
                } else {
                    Text(statusText).foregroundStyle(.secondary).font(.callout)
                    Button("Indexer le dossier personnel") { rebuild([NSHomeDirectory()]) }
                    Button("Ajouter \(tab.toolFolder.lastPathComponent)") { rebuild(roots + [tab.toolFolder.path]) }
                }
            }
            HStack {
                TextField("Nom, *.pdf, ext:jpg,png, type:folder, dossier/mot...", text: $query)
                    .textFieldStyle(.roundedBorder)
                    .onSubmit(run)
                    .onChange(of: query) { if !inContent { run() } }
                Toggle("Dans le contenu", isOn: $inContent).onChange(of: inContent) { run() }
                Toggle("Seulement dans \(tab.toolFolder.lastPathComponent)", isOn: $onlyHere).onChange(of: onlyHere) { run() }
                if searching { ProgressView().controlSize(.small); Button("Stop") { contentTask?.cancel() } }
            }
            .padding(.horizontal, 14)
            .padding(.bottom, 8)
            Divider()
            Table(results, selection: $selection) {
                TableColumn("Nom") { item in
                    HStack(spacing: 6) {
                        Image(nsImage: IconCache.icon(for: item.url)).resizable().frame(width: 16, height: 16)
                        VStack(alignment: .leading) {
                            Text(item.name)
                            if !item.excerpt.isEmpty {
                                Text("Ligne \(item.line) : \(item.excerpt)").font(.caption).foregroundStyle(.secondary).lineLimit(1)
                            }
                        }
                    }
                    .draggable(item.url)
                }
                .width(min: 200, ideal: 320)
                TableColumn("Dossier") { item in Text(item.folder).foregroundStyle(.secondary).lineLimit(1).truncationMode(.head) }
                TableColumn("Taille") { item in Text(item.sizeText).foregroundStyle(.secondary) }.width(70)
                TableColumn("Modifie le") { item in Text(item.modified.shortText).foregroundStyle(.secondary) }.width(140)
            }
            .contextMenu(forSelectionType: String.self) { ids in
                let picked = results.filter { ids.contains($0.id) }
                Button("Ouvrir") { picked.forEach { NSWorkspace.shared.open($0.url) } }
                Button("Afficher dans un onglet") { picked.first.map { window.reveal($0.url) } }
                Button("Afficher dans le Finder") { NSWorkspace.shared.activateFileViewerSelecting(picked.map(\.url)) }
            } primaryAction: { ids in
                for item in results where ids.contains(item.id) {
                    if item.isDirectory { window.newTab(item.url) } else { NSWorkspace.shared.open(item.url) }
                }
            }
        }
        .onAppear(perform: refreshStatus)
    }

    private var roots: [String] { status["roots"] as? [String] ?? [] }

    private var statusText: String {
        let count = status["count"] as? Int ?? 0
        if count == 0 { return "Index vide : indexez un dossier pour chercher." }
        let rootsText = roots.map { ($0 as NSString).lastPathComponent }.joined(separator: ", ")
        return "\(count) elements indexes (\(rootsText))"
    }

    private func refreshStatus() {
        status = (try? Bridge.shared.call("index.status")) as? [String: Any] ?? [:]
    }

    private func rebuild(_ roots: [String]) {
        indexing = true
        Task {
            _ = try? await Bridge.shared.run("index.rebuild", ["roots": Array(Set(roots))]) { progress in
                indexCount = (progress as? [String: Any])?["count"] as? Int ?? indexCount
            }
            indexing = false
            refreshStatus()
            run()
        }
    }

    private var effectiveQuery: String {
        query.split(separator: " ").map { word in
            word.contains("/") ? word.replacingOccurrences(of: "/", with: "\\") : String(word)
        }.joined(separator: " ")
    }

    private func run() {
        contentTask?.cancel()
        let text = effectiveQuery
        guard !text.trimmingCharacters(in: .whitespaces).isEmpty else { results = []; return }
        let folder = onlyHere ? tab.toolFolder.path : ""
        if inContent {
            results = []
            searching = true
            contentTask = Task {
                _ = try? await Bridge.shared.run("index.content", ["query": text, "folder": folder]) { progress in
                    if let item = FoundItem(progress) { results.append(item) }
                }
                searching = false
            }
        } else {
            let found = (try? Bridge.shared.call("index.search", ["query": text, "max": 500])) as? [Any] ?? []
            results = found.compactMap(FoundItem.init).filter { folder.isEmpty || $0.path.hasPrefix(folder + "/") }
        }
    }
}

// MARK: - Tags and notes

struct TagsNotesTool: View {
    @Environment(WindowModel.self) private var window
    let tab: TabModel
    @State private var tags = Set<String>()
    @State private var text = ""
    @State private var onlyHere = false
    @State private var items: [(path: String, tags: [String], note: String)] = []
    @State private var loading = false

    var body: some View {
        VStack(spacing: 0) {
            ToolHeader(tool: .tagsNotes) {
                if loading { ProgressView().controlSize(.small) }
                Button("Actualiser") { load() }
            }
            HStack {
                ForEach(Tags.all, id: \.self) { tag in
                    let on = tags.contains(tag)
                    Button {
                        if on { tags.remove(tag) } else { tags.insert(tag) }
                        load()
                    } label: {
                        HStack(spacing: 4) { Circle().fill(Tags.color(tag)).frame(width: 9, height: 9); Text(tag) }
                            .padding(.horizontal, 8).padding(.vertical, 3)
                            .background(on ? Color.accentColor.opacity(0.25) : Color.secondary.opacity(0.1), in: Capsule())
                    }
                    .buttonStyle(.plain)
                }
                Spacer()
            }
            .padding(.horizontal, 14)
            HStack {
                TextField("Chercher dans les noms et les notes", text: $text).textFieldStyle(.roundedBorder).onSubmit(load)
                Toggle("Seulement dans \(tab.toolFolder.lastPathComponent)", isOn: $onlyHere).onChange(of: onlyHere) { load() }
            }
            .padding(14)
            Divider()
            List(items, id: \.path) { item in
                let url = URL(fileURLWithPath: item.path)
                HStack(alignment: .top) {
                    Image(nsImage: IconCache.icon(for: url)).resizable().frame(width: 32, height: 32)
                    VStack(alignment: .leading, spacing: 2) {
                        HStack {
                            Text(url.lastPathComponent).bold()
                            ForEach(item.tags, id: \.self) { tag in
                                Text(tag).font(.caption).padding(.horizontal, 5)
                                    .background(Tags.color(tag).opacity(0.3), in: Capsule())
                            }
                        }
                        Text(url.deletingLastPathComponent().path).font(.caption).foregroundStyle(.secondary)
                        if !item.note.isEmpty { Text(item.note).font(.callout).lineLimit(3) }
                    }
                    Spacer()
                    Button("Note") { window.beginNote(url) }.controlSize(.small)
                    Button("Afficher") { window.reveal(url) }.controlSize(.small)
                }
                .padding(.vertical, 3)
                .draggable(url)
            }
        }
        .onAppear(perform: load)
        .onChange(of: window.editingNote) { if window.editingNote == nil { load() } }
    }

    /// Tagged items come from Spotlight, notes from the Nexus.Search note index.
    private func load() {
        loading = true
        let folder = onlyHere ? tab.toolFolder.path : ""
        let wanted = Array(tags)
        let filterText = text
        Task {
            let tagged = await Task.detached { Self.taggedItems() }.value
            let payload: [[String: Any]] = tagged.map { ["path": $0.0, "tags": $0.1] }
            let list = (try? Bridge.shared.call("notes.list", ["tagged": payload, "tags": wanted, "text": filterText, "folder": folder])) as? [[String: Any]] ?? []
            items = list.map { ($0["path"] as? String ?? "", $0["tags"] as? [String] ?? [], $0["note"] as? String ?? "") }
            loading = false
        }
    }

    nonisolated private static func taggedItems() -> [(String, [String])] {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/mdfind")
        process.arguments = ["-onlyin", NSHomeDirectory(), "kMDItemUserTags == '*'"]
        let pipe = Pipe()
        process.standardOutput = pipe
        process.standardError = FileHandle.nullDevice
        guard (try? process.run()) != nil else { return [] }
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        return String(decoding: data, as: UTF8.self).split(separator: "\n").prefix(5000).compactMap { line in
            let url = URL(fileURLWithPath: String(line))
            let tags = (try? url.resourceValues(forKeys: [.tagNamesKey]).tagNames) ?? []
            return tags.isEmpty ? nil : (url.path, tags)
        }
    }
}

// MARK: - History

struct HistoryTool: View {
    @Environment(WindowModel.self) private var window

    var body: some View {
        VStack(spacing: 0) {
            ToolHeader(tool: .history) {}
            HSplitView {
                List {
                    Section("Dossiers recents") {
                        ForEach(History.shared.recentFolders, id: \.self) { url in
                            Button { window.newTab(url) } label: {
                                Label(url.path, systemImage: "folder")
                            }
                            .buttonStyle(.plain)
                        }
                    }
                }
                .frame(minWidth: 260)
                List {
                    Section("Actions") {
                        ForEach(History.shared.entries) { entry in
                            HStack {
                                Text(entry.date.formatted(date: .omitted, time: .standard)).foregroundStyle(.secondary).monospacedDigit()
                                Text(entry.text)
                            }
                        }
                    }
                }
                .frame(minWidth: 320)
            }
        }
    }
}
