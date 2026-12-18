import SwiftUI

/// Places on the left: favorites, pinned folders, cloud, volumes.
struct SidebarView: View {
    @Environment(WindowModel.self) private var window
    @AppStorage("pinnedFolders") private var pinnedData = Data()
    @State private var volumes: [URL] = []
    @State private var clouds: [URL] = []

    private var pinned: [URL] {
        (try? JSONDecoder().decode([URL].self, from: pinnedData)) ?? []
    }

    private func setPinned(_ list: [URL]) {
        pinnedData = (try? JSONEncoder().encode(list)) ?? Data()
    }

    var body: some View {
        List {
            Section("Favoris") {
                place("Accueil", "house", home)
                place("Bureau", "menubar.dock.rectangle", home.appendingPathComponent("Desktop"))
                place("Documents", "doc", home.appendingPathComponent("Documents"))
                place("Telechargements", "arrow.down.circle", home.appendingPathComponent("Downloads"))
                place("Images", "photo", home.appendingPathComponent("Pictures"))
                place("Applications", "square.grid.3x3", URL(fileURLWithPath: "/Applications"))
            }
            Section("Outils") {
                ForEach(Tool.allCases) { tool in
                    Button { window.openTool(tool) } label: { Label(tool.title, systemImage: tool.symbol) }
                        .buttonStyle(.plain)
                }
            }
            if !pinned.isEmpty {
                Section("Epingles") {
                    ForEach(pinned, id: \.self) { url in
                        place(FileManager.default.displayName(atPath: url.path), "pin", url)
                            .contextMenu {
                                Button("Retirer des epingles") { setPinned(pinned.filter { $0 != url }) }
                            }
                    }
                }
            }
            if !clouds.isEmpty {
                Section("Cloud") {
                    ForEach(clouds, id: \.self) { url in
                        place(cloudName(url), "icloud", url)
                    }
                }
            }
            Section("Emplacements") {
                ForEach(volumes, id: \.self) { url in
                    place(FileManager.default.displayName(atPath: url.path), url.path == "/" ? "internaldrive" : "externaldrive", url)
                }
            }
        }
        .listStyle(.sidebar)
        .dropDestination(for: URL.self) { urls, _ in
            let folders = urls.filter { (try? $0.resourceValues(forKeys: [.isDirectoryKey]).isDirectory) == true }
            setPinned(pinned + folders.filter { !pinned.contains($0) })
            return !folders.isEmpty
        }
        .onAppear(perform: refresh)
        .onReceive(NotificationCenter.default.publisher(for: NSWorkspace.didMountNotification, object: NSWorkspace.shared)) { _ in refresh() }
        .onReceive(NotificationCenter.default.publisher(for: NSWorkspace.didUnmountNotification, object: NSWorkspace.shared)) { _ in refresh() }
        .onReceive(NotificationCenter.default.publisher(for: .pinFolder)) { note in
            if let url = note.object as? URL, !pinned.contains(url) { setPinned(pinned + [url]) }
        }
    }

    private var home: URL { URL(fileURLWithPath: NSHomeDirectory()) }

    private func place(_ title: String, _ symbol: String, _ url: URL) -> some View {
        Button {
            window.pane.navigate(to: url)
        } label: {
            Label(LocalizedStringKey(title), systemImage: symbol)
        }
        .buttonStyle(.plain)
        .dropDestination(for: URL.self) { urls, _ in
            window.operations.run(.copy, sources: urls, to: url)
            return true
        }
        .contextMenu {
            Button("Ouvrir dans un nouvel onglet") { window.newTab(url) }
        }
    }

    private func cloudName(_ url: URL) -> String {
        if url.path.hasSuffix("com~apple~CloudDocs") { return "iCloud Drive" }
        let name = url.lastPathComponent
        return name.components(separatedBy: "-").first ?? name
    }

    private func refresh() {
        let keys: [URLResourceKey] = [.volumeNameKey]
        volumes = FileManager.default.mountedVolumeURLs(includingResourceValuesForKeys: keys, options: [.skipHiddenVolumes]) ?? []
        var found: [URL] = []
        let icloud = home.appendingPathComponent("Library/Mobile Documents/com~apple~CloudDocs")
        if FileManager.default.fileExists(atPath: icloud.path) { found.append(icloud) }
        let storage = home.appendingPathComponent("Library/CloudStorage")
        if let list = try? FileManager.default.contentsOfDirectory(at: storage, includingPropertiesForKeys: nil, options: [.skipsHiddenFiles]) {
            found.append(contentsOf: list.sorted { $0.lastPathComponent < $1.lastPathComponent })
        }
        clouds = found
    }
}

extension Notification.Name {
    static let pinFolder = Notification.Name("NexusPinFolder")
}
