import AppKit
import Observation

/// A tab: one pane, or two side by side.
@Observable
final class TabModel: Identifiable {
    let id = UUID()
    var panes: [PaneModel]
    var activeIndex = 0

    init(url: URL) { panes = [PaneModel(url: url)] }

    var active: PaneModel { panes[min(activeIndex, panes.count - 1)] }
    var other: PaneModel? { panes.count > 1 ? panes[activeIndex == 0 ? 1 : 0] : nil }
    var isDual: Bool { panes.count > 1 }
    var title: String { active.title }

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
    var renaming: FileItem?
    var renameText = ""
    var alert: String?
    let operations = OperationCenter.shared

    init() {
        let start = URL(fileURLWithPath: NSHomeDirectory())
        let first = TabModel(url: start)
        tabs = [first]
        selectedTab = first.id
    }

    var tab: TabModel { tabs.first { $0.id == selectedTab } ?? tabs[0] }
    var pane: PaneModel { tab.active }

    func newTab(_ url: URL? = nil) {
        let created = TabModel(url: url ?? pane.url)
        tabs.append(created)
        selectedTab = created.id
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
            pane.reload()
            pane.selection = [renamed]
        } catch { alert = error.localizedDescription }
    }

    func trashSelection() {
        let urls = pane.selectedURLs
        guard !urls.isEmpty else { return }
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
