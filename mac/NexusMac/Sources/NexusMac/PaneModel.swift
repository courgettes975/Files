import AppKit
import Observation

enum ViewMode: String, CaseIterable, Identifiable {
    case list, grid, columns
    var id: String { rawValue }
    var label: String {
        switch self {
        case .list: String(localized: "Liste")
        case .grid: String(localized: "Icones")
        case .columns: String(localized: "Colonnes")
        }
    }
    var symbol: String {
        switch self {
        case .list: "list.bullet"
        case .grid: "square.grid.2x2"
        case .columns: "rectangle.split.3x1"
        }
    }
}

/// One file browser pane: a folder, its items, selection and history.
@Observable
final class PaneModel: Identifiable {
    let id = UUID()
    private(set) var url: URL
    private(set) var items: [FileItem] = []
    private(set) var error: String?
    private(set) var isLoading = false
    var selection = Set<URL>()
    var sortOrder = [KeyPathComparator(\FileItem.name, comparator: .localizedStandard)]
    var viewMode: ViewMode = ViewMode(rawValue: UserDefaults.standard.string(forKey: "defaultViewMode") ?? "") ?? .list
    var filter = ""
    var showHidden = UserDefaults.standard.bool(forKey: "showHidden") {
        didSet { UserDefaults.standard.set(showHidden, forKey: "showHidden"); reload() }
    }
    var foldersFirst = UserDefaults.standard.object(forKey: "foldersFirst") as? Bool ?? true
    private var back: [URL] = []
    private var forward: [URL] = []
    @ObservationIgnored private var watcher: DirectoryWatcher?
    @ObservationIgnored private var loadTask: Task<Void, Never>?

    init(url: URL) {
        self.url = url
        reload()
    }

    var title: String {
        url.path == "/" ? (FileManager.default.displayName(atPath: "/")) : FileManager.default.displayName(atPath: url.path)
    }

    var canGoBack: Bool { !back.isEmpty }
    var canGoForward: Bool { !forward.isEmpty }
    var canGoUp: Bool { url.path != "/" }

    /// Items after filter and sort, as shown.
    var visibleItems: [FileItem] {
        var list = items
        if !filter.isEmpty {
            list = list.filter { $0.name.localizedCaseInsensitiveContains(filter) }
        }
        list.sort(using: sortOrder)
        if foldersFirst {
            list = list.filter(\.isBrowsable) + list.filter { !$0.isBrowsable }
        }
        return list
    }

    var selectedItems: [FileItem] { items.filter { selection.contains($0.url) } }
    var selectedURLs: [URL] { selectedItems.map(\.url) }

    func navigate(to newURL: URL, record: Bool = true) {
        let target = newURL.standardizedFileURL
        guard target != url else { return }
        if record {
            back.append(url)
            forward.removeAll()
        }
        url = target
        selection.removeAll()
        filter = ""
        History.shared.record(target)
        reload()
    }

    func goBack() {
        guard let previous = back.popLast() else { return }
        forward.append(url)
        navigate(to: previous, record: false)
    }

    func goForward() {
        guard let next = forward.popLast() else { return }
        back.append(url)
        navigate(to: next, record: false)
    }

    func goUp() {
        guard canGoUp else { return }
        let child = url
        navigate(to: url.deletingLastPathComponent())
        selection = [child]
    }

    /// Opens an item: folders in the pane, everything else with its app.
    func open(_ item: FileItem) {
        if item.isBrowsable {
            navigate(to: item.url)
        } else {
            NSWorkspace.shared.open(item.url)
        }
    }

    func openSelection() {
        let picked = selectedItems
        if picked.count == 1, let first = picked.first { open(first); return }
        picked.filter { !$0.isBrowsable }.forEach { NSWorkspace.shared.open($0.url) }
    }

    func reload() {
        loadTask?.cancel()
        let folder = url
        let hidden = showHidden
        isLoading = true
        loadTask = Task { [weak self] in
            let result: Result<[FileItem], Error> = await Task.detached(priority: .userInitiated) {
                Result {
                    let urls = try FileManager.default.contentsOfDirectory(
                        at: folder, includingPropertiesForKeys: FileItem.keys,
                        options: hidden ? [] : [.skipsHiddenFiles])
                    return urls.map(FileItem.init(url:))
                }
            }.value
            guard let self, !Task.isCancelled, self.url == folder else { return }
            switch result {
            case .success(let list):
                self.items = list
                self.error = nil
                self.selection = self.selection.filter { url in list.contains { $0.url == url } }
            case .failure(let failure):
                self.items = []
                self.error = failure.localizedDescription
            }
            self.isLoading = false
            self.watch(folder)
        }
    }

    private func watch(_ folder: URL) {
        if watcher?.url == folder { return }
        watcher = DirectoryWatcher(url: folder) { [weak self] in self?.reload() }
    }

    /// Free space of the volume holding this folder.
    var freeSpaceText: String {
        guard let values = try? url.resourceValues(forKeys: [.volumeAvailableCapacityForImportantUsageKey]),
              let free = values.volumeAvailableCapacityForImportantUsage else { return "" }
        return ByteCountFormatter.string(fromByteCount: free, countStyle: .file) + " disponibles"
    }
}

/// Calls back when the content of a folder changes.
final class DirectoryWatcher {
    let url: URL
    private let source: DispatchSourceFileSystemObject?
    private var pending: DispatchWorkItem?

    init(url: URL, onChange: @escaping () -> Void) {
        self.url = url
        let descriptor = open(url.path, O_EVTONLY)
        guard descriptor >= 0 else { source = nil; return }
        let source = DispatchSource.makeFileSystemObjectSource(
            fileDescriptor: descriptor, eventMask: [.write, .rename, .delete, .extend], queue: .main)
        self.source = source
        source.setEventHandler { [weak self] in
            self?.pending?.cancel()
            let work = DispatchWorkItem(block: onChange)
            self?.pending = work
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.25, execute: work)
        }
        source.setCancelHandler { close(descriptor) }
        source.resume()
    }

    deinit { source?.cancel() }
}
