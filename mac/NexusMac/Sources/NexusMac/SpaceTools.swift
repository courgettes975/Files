import SwiftUI

/// Duplicate files (Nexus.Operations.Space.DuplicateFinder).
struct DuplicatesTool: View {
    @Environment(WindowModel.self) private var window
    let tab: TabModel
    @State private var minSizeKB = 1
    @State private var groups: [Group] = []
    @State private var checked = Set<String>()
    @State private var running = false
    @State private var progress = ""
    @State private var task: Task<Void, Never>?
    @State private var confirmTrash = false

    struct Group: Identifiable {
        let id: String
        let size: Int64
        let wasted: Int64
        let files: [(path: String, modified: Date)]
    }

    var body: some View {
        VStack(spacing: 0) {
            ToolHeader(tool: .duplicates) {
                Text("Dans \(tab.toolFolder.path)").foregroundStyle(.secondary).lineLimit(1).truncationMode(.head)
                Stepper("Taille mini : \(minSizeKB) Ko", value: $minSizeKB, in: 0...1_000_000, step: 10)
                if running {
                    ProgressView().controlSize(.small)
                    Button("Stop") { task?.cancel() }
                } else {
                    Button("Chercher") { find() }.keyboardShortcut(.defaultAction)
                }
            }
            if running || !progress.isEmpty {
                Text(progress).font(.caption).foregroundStyle(.secondary).frame(maxWidth: .infinity, alignment: .leading).padding(.horizontal, 14)
            }
            Divider()
            List {
                ForEach(groups) { group in
                    Section("\(group.files.count) copies de \(bytes(group.size)) : \(bytes(group.wasted)) en trop") {
                        ForEach(group.files, id: \.path) { file in
                            let url = URL(fileURLWithPath: file.path)
                            HStack {
                                Toggle("", isOn: Binding(get: { checked.contains(file.path) }, set: { on in
                                    if on { checked.insert(file.path) } else { checked.remove(file.path) }
                                }))
                                .labelsHidden()
                                Image(nsImage: IconCache.icon(for: url)).resizable().frame(width: 16, height: 16)
                                Text(file.path).lineLimit(1).truncationMode(.head)
                                Spacer()
                                Text(file.modified.shortText).foregroundStyle(.secondary)
                                Button("Afficher") { window.reveal(url) }.controlSize(.small)
                            }
                        }
                    }
                }
            }
            HStack {
                Text("\(groups.count) groupe(s), \(bytes(groups.reduce(0) { $0 + $1.wasted })) recuperables").foregroundStyle(.secondary)
                Spacer()
                Button("Cocher les copies en trop (garder la plus recente)") { selectExtras(keepNewest: true) }
                Button("(garder la plus ancienne)") { selectExtras(keepNewest: false) }
                Button("Mettre \(checked.count) fichier(s) a la corbeille", role: .destructive) { confirmTrash = true }
                    .disabled(checked.isEmpty)
            }
            .padding(14)
        }
        .confirmationDialog("Mettre \(checked.count) fichier(s) a la corbeille ?", isPresented: $confirmTrash) {
            Button("Mettre a la corbeille", role: .destructive, action: trash)
        }
    }

    private func bytes(_ value: Int64) -> String { ByteCountFormatter.string(fromByteCount: value, countStyle: .file) }

    private func find() {
        running = true
        groups = []
        checked = []
        task = Task {
            do {
                let result = try await Bridge.shared.run("duplicates", ["roots": [tab.toolFolder.path], "minSize": max(1, minSizeKB * 1024)]) { p in
                    guard let dict = p as? [String: Any] else { return }
                    progress = "\(dict["step"] as? String ?? "") \(dict["done"] as? Int ?? 0) / \(dict["total"] as? Int ?? 0)"
                }
                groups = (result as? [[String: Any]] ?? []).map { dict in
                    Group(id: dict["hash"] as? String ?? UUID().uuidString,
                          size: (dict["size"] as? NSNumber)?.int64Value ?? 0,
                          wasted: (dict["wasted"] as? NSNumber)?.int64Value ?? 0,
                          files: (dict["files"] as? [[String: Any]] ?? []).map { ($0["path"] as? String ?? "", ISO8601.parse($0["modified"] as? String)) })
                }
                progress = groups.isEmpty ? "Aucun doublon." : ""
            } catch is CancellationError {
                progress = "Recherche arretee."
            } catch {
                progress = error.localizedDescription
            }
            running = false
        }
    }

    private func selectExtras(keepNewest: Bool) {
        checked = []
        for group in groups {
            let sorted = group.files.sorted { keepNewest ? $0.modified > $1.modified : $0.modified < $1.modified }
            sorted.dropFirst().forEach { checked.insert($0.path) }
        }
    }

    private func trash() {
        let urls = checked.map { URL(fileURLWithPath: $0) }
        NSWorkspace.shared.recycle(urls) { done, _ in
            History.shared.log("Doublons mis a la corbeille : \(done.count)")
            let removed = Set(done.keys.map(\.path))
            checked.subtract(removed)
            groups = groups.compactMap { group in
                let files = group.files.filter { !removed.contains($0.path) }
                return files.count > 1 ? Group(id: group.id, size: group.size, wasted: group.size * Int64(files.count - 1), files: files) : nil
            }
        }
    }
}

/// Disk space: treemap and folder sizes (Nexus.Operations.Space).
struct SpaceTool: View {
    @Environment(WindowModel.self) private var window
    let tab: TabModel
    @State private var scan: String?
    @State private var node: SpaceItem?
    @State private var largest: [SpaceItem] = []
    @State private var running = false
    @State private var progress = ""
    @State private var task: Task<Void, Never>?
    @State private var hovered: SpaceItem?

    struct SpaceItem: Identifiable, Hashable {
        let path: String
        let name: String
        let isFolder: Bool
        let size: Int64
        let files: Int
        let children: [SpaceItem]
        var id: String { path }
        var url: URL { URL(fileURLWithPath: path) }

        init(_ dict: [String: Any]) {
            path = dict["path"] as? String ?? ""
            name = dict["name"] as? String ?? ""
            isFolder = dict["isFolder"] as? Bool ?? false
            size = (dict["size"] as? NSNumber)?.int64Value ?? 0
            files = (dict["files"] as? NSNumber)?.intValue ?? 0
            children = (dict["children"] as? [[String: Any]] ?? []).map(SpaceItem.init)
        }
    }

    var body: some View {
        VStack(spacing: 0) {
            ToolHeader(tool: .space) {
                if let node {
                    Button { open(parentOf: node) } label: { Image(systemName: "arrow.up") }.disabled(node.path == rootPath)
                    Text(node.path).lineLimit(1).truncationMode(.head).foregroundStyle(.secondary)
                    Text(bytes(node.size)).bold()
                }
                if running {
                    ProgressView().controlSize(.small)
                    Button("Stop") { task?.cancel() }
                } else {
                    Button("Analyser \(tab.toolFolder.lastPathComponent)") { start() }.keyboardShortcut(.defaultAction)
                }
            }
            if running { Text(progress).font(.caption).foregroundStyle(.secondary).padding(.horizontal, 14).frame(maxWidth: .infinity, alignment: .leading) }
            Divider()
            if let node {
                HSplitView {
                    TreemapView(items: node.children.filter { $0.size > 0 }, hovered: $hovered) { item in
                        if item.isFolder { open(item.path) } else { window.reveal(item.url) }
                    }
                    .frame(minWidth: 320, maxWidth: .infinity, maxHeight: .infinity)
                    List {
                        Section("Contenu") {
                            ForEach(node.children) { child in
                                row(child, total: node.size)
                            }
                        }
                        Section("Plus gros fichiers") {
                            ForEach(largest) { file in row(file, total: node.size) }
                        }
                    }
                    .frame(minWidth: 300, idealWidth: 380)
                }
                if let hovered {
                    Text("\(hovered.path) : \(bytes(hovered.size))").font(.caption).padding(6).frame(maxWidth: .infinity, alignment: .leading)
                }
            } else if !running {
                ContentUnavailableView("Analysez un dossier pour voir ce qui prend de la place", systemImage: "chart.pie")
            }
        }
    }

    @State private var rootPath = ""

    private func row(_ item: SpaceItem, total: Int64) -> some View {
        HStack {
            Image(nsImage: IconCache.icon(for: item.url)).resizable().frame(width: 16, height: 16)
            Text(item.name).lineLimit(1)
            Spacer()
            ProgressView(value: total > 0 ? Double(item.size) / Double(total) : 0).frame(width: 80)
            Text(bytes(item.size)).monospacedDigit().frame(width: 80, alignment: .trailing)
        }
        .contentShape(Rectangle())
        .onTapGesture(count: 2) { if item.isFolder { open(item.path) } else { NSWorkspace.shared.open(item.url) } }
        .contextMenu {
            Button("Afficher dans un onglet") { window.reveal(item.url) }
            Button("Mettre a la corbeille", role: .destructive) {
                NSWorkspace.shared.recycle([item.url]) { _, _ in History.shared.log("Mis a la corbeille : \(item.name)") }
            }
        }
    }

    private func bytes(_ value: Int64) -> String { ByteCountFormatter.string(fromByteCount: value, countStyle: .file) }

    private func start() {
        running = true
        node = nil
        task = Task {
            do {
                let result = try await Bridge.shared.run("space.scan", ["root": tab.toolFolder.path]) { p in
                    guard let dict = p as? [String: Any] else { return }
                    let size = ByteCountFormatter.string(fromByteCount: (dict["bytes"] as? NSNumber)?.int64Value ?? 0, countStyle: .file)
                    progress = "\(dict["files"] as? Int ?? 0) fichiers, \(size) : \(dict["folder"] as? String ?? "")"
                } as? [String: Any]
                scan = result?["scan"] as? String
                let root = SpaceItem(result?["root"] as? [String: Any] ?? [:])
                rootPath = root.path
                open(root.path)
            } catch {
                progress = error is CancellationError ? "Analyse arretee." : error.localizedDescription
            }
            running = false
        }
    }

    private func open(_ path: String) {
        guard let scan else { return }
        if let dict = try? Bridge.shared.call("space.node", ["scan": scan, "path": path, "depth": 1]) as? [String: Any] {
            node = SpaceItem(dict)
        }
        largest = ((try? Bridge.shared.call("space.largest", ["scan": scan, "path": path, "count": 50])) as? [[String: Any]] ?? []).map(SpaceItem.init)
    }

    private func open(parentOf item: SpaceItem) {
        open((item.path as NSString).deletingLastPathComponent)
    }
}

/// Rectangles sized like the items (layout by Nexus.Operations.Space.Treemap).
struct TreemapView: View {
    let items: [SpaceTool.SpaceItem]
    @Binding var hovered: SpaceTool.SpaceItem?
    let open: (SpaceTool.SpaceItem) -> Void

    private static let palette: [Color] = [.blue, .teal, .green, .orange, .pink, .purple, .indigo, .mint, .cyan, .brown]

    var body: some View {
        GeometryReader { geometry in
            let shown = Array(items.prefix(300))
            let rects = layout(shown, geometry.size)
            ZStack(alignment: .topLeading) {
                ForEach(rects, id: \.0) { index, rect in
                    let item = shown[index]
                    Rectangle()
                        .fill((item.isFolder ? Self.palette[index % Self.palette.count] : Color.gray).opacity(hovered == item ? 0.95 : 0.7))
                        .overlay(Rectangle().stroke(Color.black.opacity(0.25), lineWidth: 0.5))
                        .overlay(alignment: .topLeading) {
                            if rect.width > 60 && rect.height > 18 {
                                Text(item.name).font(.caption2).foregroundStyle(.white).padding(3).lineLimit(1)
                            }
                        }
                        .frame(width: max(rect.width, 0), height: max(rect.height, 0))
                        .offset(x: rect.minX, y: rect.minY)
                        .onHover { inside in if inside { hovered = item } }
                        .onTapGesture(count: 2) { open(item) }
                        .help("\(item.name) : \(ByteCountFormatter.string(fromByteCount: item.size, countStyle: .file))")
                }
            }
        }
        .padding(6)
    }

    private func layout(_ shown: [SpaceTool.SpaceItem], _ size: CGSize) -> [(Int, CGRect)] {
        guard !shown.isEmpty, size.width > 0, size.height > 0 else { return [] }
        let result = (try? Bridge.shared.call("treemap", ["sizes": shown.map { Double($0.size) }, "width": Int(size.width), "height": Int(size.height)])) as? [[String: Any]] ?? []
        return result.compactMap { dict in
            guard let index = dict["i"] as? Int, index < shown.count else { return nil }
            let rect = CGRect(x: dict["x"] as? Double ?? 0, y: dict["y"] as? Double ?? 0, width: dict["w"] as? Double ?? 0, height: dict["h"] as? Double ?? 0)
            return (index, rect)
        }
    }
}
