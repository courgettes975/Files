import AppKit
import Observation

/// Basic file system actions.
enum FileOps {
    static func newFolder(in folder: URL) throws -> URL {
        let target = uniqueURL(folder.appendingPathComponent("Nouveau dossier"))
        try FileManager.default.createDirectory(at: target, withIntermediateDirectories: false)
        return target
    }

    static func newFile(in folder: URL) throws -> URL {
        let target = uniqueURL(folder.appendingPathComponent("Nouveau fichier.txt"))
        guard FileManager.default.createFile(atPath: target.path, contents: Data()) else {
            throw CocoaError(.fileWriteUnknown)
        }
        return target
    }

    static func rename(_ url: URL, to name: String) throws -> URL {
        guard !name.contains("/") else { throw CocoaError(.fileWriteInvalidFileName) }
        let target = url.deletingLastPathComponent().appendingPathComponent(name)
        if FileManager.default.fileExists(atPath: target.path),
           target.path.lowercased() != url.path.lowercased() {
            throw CocoaError(.fileWriteFileExists)
        }
        try FileManager.default.moveItem(at: url, to: target)
        return target
    }

    /// "name.ext" becomes "name 2.ext", "name 3.ext"... when the name is taken.
    static func uniqueURL(_ url: URL) -> URL {
        let manager = FileManager.default
        guard manager.fileExists(atPath: url.path) else { return url }
        let folder = url.deletingLastPathComponent()
        let ext = url.pathExtension
        var base = url.deletingPathExtension().lastPathComponent
        var number = 2
        if let range = base.range(of: #" \d+$"#, options: .regularExpression),
           let current = Int(base[range].trimmingCharacters(in: .whitespaces)) {
            number = current + 1
            base.removeSubrange(range)
        }
        while true {
            let name = ext.isEmpty ? "\(base) \(number)" : "\(base) \(number).\(ext)"
            let candidate = folder.appendingPathComponent(name)
            if !manager.fileExists(atPath: candidate.path) { return candidate }
            number += 1
        }
    }
}

/// File URLs on the pasteboard, plus whether they were cut.
enum Clipboard {
    private static var cutURLs: [URL] = []

    static func put(_ urls: [URL], cut: Bool) {
        guard !urls.isEmpty else { return }
        let board = NSPasteboard.general
        board.clearContents()
        board.writeObjects(urls as [NSURL])
        cutURLs = cut ? urls : []
    }

    static func get() -> ([URL], Bool) {
        let urls = NSPasteboard.general.readObjects(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) as? [URL] ?? []
        let cut = !cutURLs.isEmpty && Set(cutURLs) == Set(urls)
        return (urls, cut)
    }

    static func clearCut() { cutURLs = [] }
}

/// Copy and move jobs, with progress, run in the background.
@Observable
final class OperationCenter {
    static let shared = OperationCenter()

    enum Kind { case copy, move }

    @Observable
    final class Operation: Identifiable {
        let id = UUID()
        let title: String
        var done = 0
        let total: Int
        var current = ""
        var finished = false
        var errors: [String] = []
        var cancelled = false

        init(title: String, total: Int) {
            self.title = title
            self.total = total
        }

        var fraction: Double { total == 0 ? 1 : Double(done) / Double(total) }
    }

    var operations: [Operation] = []
    var active: [Operation] { operations.filter { !$0.finished } }

    func run(_ kind: Kind, sources: [URL], to destination: URL) {
        let items = sources.filter { $0.standardizedFileURL != destination.standardizedFileURL }
        guard !items.isEmpty else { return }
        let verb = kind == .copy ? "Copie" : "Deplacement"
        let operation = Operation(title: "\(verb) de \(items.count) element(s) vers \(destination.lastPathComponent)", total: items.count)
        operations.insert(operation, at: 0)
        Task.detached(priority: .userInitiated) {
            let manager = FileManager.default
            for source in items {
                if await MainActor.run(body: { operation.cancelled }) { break }
                await MainActor.run { operation.current = source.lastPathComponent }
                do {
                    if destination.path.hasPrefix(source.path + "/") {
                        throw CocoaError(.fileWriteInvalidFileName, userInfo: [NSLocalizedDescriptionKey: "Impossible de placer un dossier dans lui-meme : \(source.lastPathComponent)"])
                    }
                    let samePlace = source.deletingLastPathComponent().standardizedFileURL == destination.standardizedFileURL
                    if kind == .move && samePlace { continue }
                    let target = FileOps.uniqueURL(destination.appendingPathComponent(source.lastPathComponent))
                    if kind == .copy {
                        try manager.copyItem(at: source, to: target)
                    } else {
                        try manager.moveItem(at: source, to: target)
                    }
                } catch {
                    await MainActor.run { operation.errors.append("\(source.lastPathComponent) : \(error.localizedDescription)") }
                }
                await MainActor.run { operation.done += 1 }
            }
            await MainActor.run {
                operation.finished = true
                operation.current = ""
                History.shared.log(operation.title + (operation.errors.isEmpty ? "" : " (\(operation.errors.count) erreur(s))"))
            }
        }
    }

    func clearFinished() { operations.removeAll { $0.finished } }
}

/// Recent folders and a log of actions (shown in the History panel).
@Observable
final class History {
    static let shared = History()

    struct Entry: Identifiable {
        let id = UUID()
        let date = Date()
        let text: String
    }

    private(set) var recentFolders: [URL] = []
    private(set) var entries: [Entry] = []

    func record(_ url: URL) {
        recentFolders.removeAll { $0 == url }
        recentFolders.insert(url, at: 0)
        if recentFolders.count > 30 { recentFolders.removeLast() }
    }

    func log(_ text: String) {
        entries.insert(Entry(text: text), at: 0)
        if entries.count > 500 { entries.removeLast() }
    }
}
