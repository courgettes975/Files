import AppKit
import SwiftUI

/// Chooses a folder (or files) with the system panel.
enum Picker2 {
    static func folder(_ title: String, start: URL? = nil, canCreate: Bool = true) -> URL? {
        let panel = NSOpenPanel()
        panel.title = title
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.canCreateDirectories = canCreate
        panel.directoryURL = start
        return panel.runModal() == .OK ? panel.url : nil
    }

    static func items(_ title: String, start: URL? = nil) -> [URL] {
        let panel = NSOpenPanel()
        panel.title = title
        panel.canChooseDirectories = true
        panel.canChooseFiles = true
        panel.allowsMultipleSelection = true
        panel.directoryURL = start
        return panel.runModal() == .OK ? panel.urls : []
    }

    static func file(_ title: String, start: URL? = nil) -> URL? {
        let panel = NSOpenPanel()
        panel.title = title
        panel.canChooseFiles = true
        panel.canChooseDirectories = false
        panel.directoryURL = start
        return panel.runModal() == .OK ? panel.url : nil
    }
}

/// A folder path field with a Choose button.
struct FolderField: View {
    let label: String
    @Binding var path: String

    var body: some View {
        HStack {
            Text(label).frame(width: 90, alignment: .leading)
            TextField("", text: $path).textFieldStyle(.roundedBorder)
            Button("Choisir...") {
                if let url = Picker2.folder(label, start: path.isEmpty ? nil : URL(fileURLWithPath: path)) { path = url.path }
            }
        }
    }
}

/// Reads a progress report with done/total/path.
struct JobProgress {
    var done = 0
    var total = 0
    var path = ""

    mutating func update(_ object: Any) {
        guard let dict = object as? [String: Any] else { return }
        done = dict["done"] as? Int ?? done
        total = dict["total"] as? Int ?? total
        path = dict["path"] as? String ?? dict["current"] as? String ?? path
    }

    var fraction: Double { total > 0 ? Double(done) / Double(total) : 0 }
}
