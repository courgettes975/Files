import AppKit
import SwiftUI
import UniformTypeIdentifiers

/// One file or folder shown in a pane.
struct FileItem: Identifiable, Hashable {
    let url: URL
    let name: String
    let isDirectory: Bool
    let isPackage: Bool
    let isHidden: Bool
    let size: Int64
    let modified: Date
    let created: Date
    let kind: String
    let tags: [String]

    var id: URL { url }
    /// Folders open in the pane; packages (apps, bundles) open like files.
    var isBrowsable: Bool { isDirectory && !isPackage }
    var ext: String { url.pathExtension.lowercased() }

    static let keys: [URLResourceKey] = [
        .isDirectoryKey, .isPackageKey, .isHiddenKey, .fileSizeKey, .totalFileAllocatedSizeKey,
        .contentModificationDateKey, .creationDateKey, .localizedTypeDescriptionKey, .nameKey, .tagNamesKey,
    ]

    init(url: URL) {
        let values = try? url.resourceValues(forKeys: Set(Self.keys))
        self.url = url
        name = values?.name ?? url.lastPathComponent
        isDirectory = values?.isDirectory ?? false
        isPackage = values?.isPackage ?? false
        isHidden = values?.isHidden ?? url.lastPathComponent.hasPrefix(".")
        size = isDirectory && !(values?.isPackage ?? false) ? -1 : Int64(values?.fileSize ?? 0)
        modified = values?.contentModificationDate ?? .distantPast
        created = values?.creationDate ?? .distantPast
        kind = values?.localizedTypeDescription ?? (isDirectory ? "Dossier" : "Fichier")
        tags = values?.tagNames ?? []
    }

    var sizeText: String {
        size < 0 ? "--" : ByteCountFormatter.string(fromByteCount: size, countStyle: .file)
    }
}

/// Icons from the system, cached by path.
enum IconCache {
    private static let cache = NSCache<NSURL, NSImage>()

    static func icon(for url: URL) -> NSImage {
        if let image = cache.object(forKey: url as NSURL) { return image }
        let image = NSWorkspace.shared.icon(forFile: url.path)
        cache.setObject(image, forKey: url as NSURL)
        return image
    }
}

extension Date {
    var shortText: String {
        self == .distantPast ? "--" : formatted(date: .abbreviated, time: .shortened)
    }
}

/// Finder tags and their colors.
enum Tags {
    static var all: [String] { NSWorkspace.shared.fileLabels.filter { !$0.isEmpty } }

    static func color(_ tag: String) -> Color {
        let labels = NSWorkspace.shared.fileLabels
        if let index = labels.firstIndex(of: tag), index > 0, index < NSWorkspace.shared.fileLabelColors.count {
            return Color(nsColor: NSWorkspace.shared.fileLabelColors[index])
        }
        return .gray
    }
}
