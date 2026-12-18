import AppKit
import Observation

/// A tab: one pane, or two side by side.
@Observable
final class TabModel: Identifiable {
    let id = UUID()
    var panes: [PaneModel]
    var activeIndex = 0
    /// Set when the tab shows a tool (search, bulk rename...) instead of folders.
    var tool: Tool?
    var toolInput: [URL] = []
    var toolFolder: URL

    init(url: URL) {
        panes = [PaneModel(url: url)]
        toolFolder = url
    }

    init(tool: Tool, folder: URL, input: [URL]) {
        panes = [PaneModel(url: folder)]
        self.tool = tool
        toolFolder = folder
        toolInput = input
    }

    var active: PaneModel { panes[min(activeIndex, panes.count - 1)] }
    var other: PaneModel? { panes.count > 1 ? panes[activeIndex == 0 ? 1 : 0] : nil }
    var isDual: Bool { panes.count > 1 }
    var title: String { tool?.title ?? active.title }

    func toggleDual() {
        if isDual {
            panes = [active]
            activeIndex = 0
        } else {
            panes.append(PaneModel(url: active.url))
        }
    }

    func swapPanes() {
        guard isDual else { return }
        panes.reverse()
        activeIndex = activeIndex == 0 ? 1 : 0
    }
}

/// Everything one window shows: tabs, side panels and file operations.
@Observable
final class WindowModel {
    var tabs: [TabModel]
    var selectedTab: UUID
    var showPreview = false
    var showInfo = false
    var editingNote: URL?
    var noteText = ""
    var renaming: FileItem?
    var renameText = ""
    var alert: String?
    let operations = OperationCenter.shared

    init() {
        let saved = UserDefaults.standard.string(forKey: "startFolder") ?? NSHomeDirectory()
        let start = URL(fileURLWithPath: FileManager.default.fileExists(atPath: saved) ? saved : NSHomeDirectory())
        let first = TabModel(url: start)
        tabs = [first]
        selectedTab = first.id
    }

    var tab: TabModel { tabs.first { $0.id == selectedTab } ?? tabs[0] }
    var pane: PaneModel { tab.active }

    func newTab(_ url: URL? = nil) {
        let created = TabModel(url: url ?? (tab.tool == nil ? pane.url : tab.toolFolder))
        tabs.append(created)
        selectedTab = created.id
    }

    /// Opens a tool in its own tab, or shows the one already open.
    func openTool(_ tool: Tool) {
        let source = tab.tool == nil ? pane : nil
        if let existing = tabs.first(where: { $0.tool == tool }) {
            if let source {
                existing.toolFolder = source.url
                existing.toolInput = source.selectedURLs
            }
            selectedTab = existing.id
            return
        }
        let folder = source?.url ?? tab.toolFolder
        let created = TabModel(tool: tool, folder: folder, input: source?.selectedURLs ?? [])
        tabs.append(created)
        selectedTab = created.id
    }

    /// Opens the folder of an item in a new tab and selects the item.
    func reveal(_ url: URL) {
        newTab(url.deletingLastPathComponent())
        pane.selection = [url]
    }

    func closeTab(_ id: UUID? = nil) {
        let target = id ?? selectedTab
        guard tabs.count > 1, let index = tabs.firstIndex(where: { $0.id == target }) else { return }
        tabs.remove(at: index)
        if selectedTab == target { selectedTab = tabs[max(0, index - 1)].id }
    }

    func selectTab(offset: Int) {
        guard let index = tabs.firstIndex(where: { $0.id == selectedTab }) else { return }
        selectedTab = tabs[(index + offset + tabs.count) % tabs.count].id
    }

    // MARK: File commands on the active pane

    func newFolder() {
        let folder = pane.url
        do {
            let created = try FileOps.newFolder(in: folder)
            pane.reload()
            pane.selection = [created]
            beginRename(FileItem(url: created))
        } catch { alert = error.localizedDescription }
    }

    func newFile() {
        do {
            let created = try FileOps.newFile(in: pane.url)
            pane.reload()
            pane.selection = [created]
            beginRename(FileItem(url: created))
        } catch { alert = error.localizedDescription }
    }

    func beginRename(_ item: FileItem? = nil) {
        guard let target = item ?? pane.selectedItems.first else { return }
        renaming = target
        renameText = target.name
    }

    func commitRename() {
        guard let item = renaming else { return }
        renaming = nil
        let name = renameText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty, name != item.name else { return }
        do {
            let renamed = try FileOps.rename(item.url, to: name)
            History.shared.log("Renomme \(item.name) en \(name)")
            _ = try? Bridge.shared.call("notes.move", ["from": item.url.path, "to": renamed.path])
            pane.reload()
            pane.selection = [renamed]
        } catch { alert = error.localizedDescription }
    }

    func trashSelection() {
        let urls = pane.selectedURLs
        guard !urls.isEmpty else { return }
        if UserDefaults.standard.bool(forKey: "confirmTrash") {
            let alert = NSAlert()
            alert.messageText = "Mettre \(urls.count) element(s) a la corbeille ?"
            alert.addButton(withTitle: "Mettre a la corbeille")
            alert.addButton(withTitle: "Annuler")
            guard alert.runModal() == .alertFirstButtonReturn else { return }
        }
        NSWorkspace.shared.recycle(urls) { [weak self] _, error in
            if let error { self?.alert = error.localizedDescription }
            else { History.shared.log("Mis a la corbeille : \(urls.count) element(s)") }
            self?.pane.reload()
        }
    }

    func duplicateSelection() {
        operations.run(.copy, sources: pane.selectedURLs, to: pane.url)
    }

    func copy(cut: Bool = false) { Clipboard.put(pane.selectedURLs, cut: cut) }

    func paste() {
        let (urls, cut) = Clipboard.get()
        guard !urls.isEmpty else { return }
        operations.run(cut ? .move : .copy, sources: urls, to: pane.url)
        if cut { Clipboard.clearCut() }
    }

    /// Copies or moves the selection to the other pane (dual pane mode).
    func transferToOtherPane(move: Bool) {
        guard let target = tab.other else { return }
        operations.run(move ? .move : .copy, sources: pane.selectedURLs, to: target.url)
    }

    func copyPath() {
        let text = pane.selectedURLs.map(\.path).joined(separator: "\n")
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(text.isEmpty ? pane.url.path : text, forType: .string)
    }

    func revealInFinder() {
        let urls = pane.selectedURLs
        if urls.isEmpty { NSWorkspace.shared.open(pane.url) } else { NSWorkspace.shared.activateFileViewerSelecting(urls) }
    }

    func openInTerminal() {
        let config = NSWorkspace.OpenConfiguration()
        if let terminal = NSWorkspace.shared.urlForApplication(withBundleIdentifier: "com.apple.Terminal") {
            NSWorkspace.shared.open([pane.url], withApplicationAt: terminal, configuration: config)
        }
    }

    func selectAll() { pane.selection = Set(pane.visibleItems.map(\.url)) }
}

extension WindowModel {
    func beginNote(_ url: URL? = nil) {
        guard let target = url ?? pane.selectedURLs.first else { return }
        editingNote = target
        noteText = (try? Bridge.shared.call("notes.get", ["path": target.path]) as? String) ?? ""
    }

    func commitNote() {
        guard let target = editingNote else { return }
        editingNote = nil
        do { _ = try Bridge.shared.call("notes.set", ["path": target.path, "text": noteText]) }
        catch { alert = error.localizedDescription }
    }

    func setTag(_ tag: String, on urls: [URL], enabled: Bool) {
        for url in urls {
            var tags = (try? url.resourceValues(forKeys: [.tagNamesKey]).tagNames) ?? []
            if enabled { if !tags.contains(tag) { tags.append(tag) } } else { tags.removeAll { $0 == tag } }
            do { try (url as NSURL).setResourceValue(tags, forKey: .tagNamesKey) }
            catch { alert = error.localizedDescription }
        }
        pane.reload()
    }
}

extension WindowModel {
    func compress(_ urls: [URL], format: Archiver.Format) {
        guard let first = urls.first else { return }
        let name = urls.count == 1 ? first.deletingPathExtension().lastPathComponent : "Archive"
        Task {
            do {
                let created = try await Task.detached { try Archiver.create(urls, format: format, name: name) }.value
                History.shared.log("Archive creee : \(created.lastPathComponent)")
                pane.reload()
                pane.selection = [created]
            } catch { alert = error.localizedDescription }
        }
    }

    func extract(_ archive: URL) {
        Task {
            do {
                let folder = try await Task.detached { try Archiver.extract(archive) }.value
                History.shared.log("Archive extraite : \(archive.lastPathComponent)")
                pane.reload()
                pane.selection = [folder]
            } catch { alert = error.localizedDescription }
        }
    }
}
