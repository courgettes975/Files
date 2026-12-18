import SwiftUI

// MARK: - Encrypted vault

struct VaultTool: View {
    @Environment(WindowModel.self) private var window
    let tab: TabModel
    @State private var folder = ""
    @State private var password = ""
    @State private var confirm = ""
    @State private var vaultID: String?
    @State private var entries: [[String: Any]] = []
    @State private var selection = Set<String>()
    @State private var busy = false
    @State private var message = ""
    @State private var changing = false
    @State private var newPassword = ""

    private var isVault: Bool {
        guard !folder.isEmpty else { return false }
        return ((try? Bridge.shared.call("vault.isVault", ["folder": folder])) as? Bool) ?? false
    }

    var body: some View {
        VStack(spacing: 0) {
            ToolHeader(tool: .vault) {
                if vaultID != nil {
                    Button("Ajouter des fichiers...") { add(Picker2.items("Ajouter au coffre")) }
                    Button("Extraire...") { extract() }.disabled(selection.isEmpty)
                    Button("Supprimer du coffre", role: .destructive) { removeSelected() }.disabled(selection.isEmpty)
                    Button("Mot de passe...") { changing = true }
                    Button("Fermer le coffre") { close() }
                }
                if busy { ProgressView().controlSize(.small) }
            }
            Divider()
            if vaultID == nil {
                Form {
                    FolderField(label: "Dossier", path: $folder)
                    SecureField("Mot de passe", text: $password)
                    if !isVault {
                        SecureField("Confirmer le mot de passe", text: $confirm)
                        Text("Ce dossier n'est pas un coffre : un nouveau coffre chiffre (AES-GCM) y sera cree. Sans le mot de passe, rien ne peut etre recupere.")
                            .font(.caption).foregroundStyle(.secondary)
                        Button("Creer le coffre") { create() }
                            .disabled(password.count < 8 || password != confirm || folder.isEmpty || busy)
                        if !password.isEmpty && password.count < 8 { Text("8 caracteres minimum.").font(.caption).foregroundStyle(.red) }
                    } else {
                        Button("Ouvrir le coffre") { open() }.keyboardShortcut(.defaultAction).disabled(password.isEmpty || busy)
                    }
                }
                .padding()
                .frame(maxWidth: 640)
                Spacer()
            } else {
                Table(rows, selection: $selection) {
                    TableColumn("Chemin dans le coffre") { row in Label(row.path, systemImage: "doc.fill").lineLimit(1) }
                    TableColumn("Taille") { row in Text(ByteCountFormatter.string(fromByteCount: row.size, countStyle: .file)).foregroundStyle(.secondary) }.width(90)
                    TableColumn("Ajoute le") { row in Text(row.added.shortText).foregroundStyle(.secondary) }.width(150)
                }
                .dropDestination(for: URL.self) { urls, _ in add(urls); return true }
            }
            if !message.isEmpty { Text(message).foregroundStyle(.secondary).padding(10).frame(maxWidth: .infinity, alignment: .leading) }
        }
        .onAppear { if folder.isEmpty { folder = tab.toolFolder.path } }
        .onDisappear(perform: close)
        .sheet(isPresented: $changing) {
            VStack(alignment: .leading) {
                Text("Changer le mot de passe du coffre").font(.headline)
                SecureField("Mot de passe actuel", text: $password)
                SecureField("Nouveau mot de passe (8 caracteres minimum)", text: $newPassword)
                HStack {
                    Spacer()
                    Button("Annuler", role: .cancel) { changing = false }
                    Button("Changer") { changePassword() }.disabled(newPassword.count < 8)
                }
            }
            .padding()
            .frame(width: 420)
        }
    }

    struct Row: Identifiable {
        let id: String
        let path: String
        let size: Int64
        let added: Date
    }

    private var rows: [Row] {
        entries.map { Row(id: $0["id"] as? String ?? "", path: $0["path"] as? String ?? "", size: ($0["size"] as? NSNumber)?.int64Value ?? 0, added: ISO8601.parse($0["added"] as? String)) }
            .sorted { $0.path.localizedStandardCompare($1.path) == .orderedAscending }
    }

    private func opened(_ result: Any) {
        let dict = result as? [String: Any] ?? [:]
        vaultID = dict["vault"] as? String
        entries = dict["entries"] as? [[String: Any]] ?? []
        password = ""
        confirm = ""
        message = "Coffre ouvert : \(entries.count) fichier(s)."
    }

    private func create() {
        busy = true
        Task {
            do { opened(try await Bridge.shared.run("vault.create", ["folder": folder, "password": password])) }
            catch { message = error.localizedDescription }
            busy = false
        }
    }

    private func open() {
        busy = true
        Task {
            do { opened(try await Bridge.shared.run("vault.open", ["folder": folder, "password": password])) }
            catch { message = error.localizedDescription.contains("password") ? "Mot de passe incorrect." : error.localizedDescription }
            busy = false
        }
    }

    private func close() {
        guard let vaultID else { return }
        _ = try? Bridge.shared.call("vault.close", ["vault": vaultID])
        self.vaultID = nil
        entries = []
        selection = []
    }

    private func add(_ urls: [URL]) {
        guard let vaultID, !urls.isEmpty else { return }
        busy = true
        Task {
            do {
                let result = try await Bridge.shared.run("vault.add", ["vault": vaultID, "paths": urls.map(\.path)]) as? [String: Any]
                entries = result?["entries"] as? [[String: Any]] ?? entries
                message = "\(result?["added"] as? Int ?? 0) fichier(s) chiffre(s). Les originaux sont toujours la : effacez-les avec l'effacement securise si besoin."
            } catch { message = error.localizedDescription }
            busy = false
        }
    }

    private func extract() {
        guard let vaultID, let target = Picker2.folder("Extraire dans quel dossier ?") else { return }
        busy = true
        Task {
            do {
                let count = try await Bridge.shared.run("vault.extract", ["vault": vaultID, "ids": Array(selection), "destination": target.path])
                message = "\(count) fichier(s) dechiffre(s) dans \(target.path)"
                window.newTab(target)
            } catch { message = error.localizedDescription }
            busy = false
        }
    }

    private func removeSelected() {
        guard let vaultID else { return }
        entries = ((try? Bridge.shared.call("vault.remove", ["vault": vaultID, "ids": Array(selection)])) as? [[String: Any]]) ?? entries
        selection = []
    }

    private func changePassword() {
        guard let vaultID else { return }
        Task {
            do {
                _ = try await Bridge.shared.run("vault.changePassword", ["vault": vaultID, "current": password, "password": newPassword])
                message = "Mot de passe change."
            } catch { message = "Mot de passe actuel incorrect." }
            password = ""
            newPassword = ""
            changing = false
        }
    }
}

// MARK: - Secure erase

struct ShredTool: View {
    @Environment(WindowModel.self) private var window
    let tab: TabModel
    @State private var items: [URL] = []
    @State private var passes = 1
    @State private var confirm = false
    @State private var running = false
    @State private var progress = JobProgress()
    @State private var message = ""

    var body: some View {
        VStack(spacing: 0) {
            ToolHeader(tool: .shred) {
                Button("Ajouter...") { items += Picker2.items("Fichiers a effacer") }
                Stepper("Passes : \(passes)", value: $passes, in: 1...7)
                Button("Effacer definitivement", role: .destructive) { confirm = true }.disabled(items.isEmpty || running)
            }
            Text("Les fichiers sont reecrits avec des donnees aleatoires puis supprimes. Sur un SSD, la reecriture n'est pas garantie a 100 % (la puce peut garder d'anciens blocs) : pour les donnees tres sensibles, utilisez un coffre chiffre ou FileVault.")
                .font(.caption).foregroundStyle(.secondary).padding(.horizontal, 14).frame(maxWidth: .infinity, alignment: .leading)
            Divider().padding(.top, 6)
            List {
                ForEach(items, id: \.self) { url in
                    HStack {
                        Image(nsImage: IconCache.icon(for: url)).resizable().frame(width: 16, height: 16)
                        Text(url.path)
                        Spacer()
                        Button { items.removeAll { $0 == url } } label: { Image(systemName: "xmark") }.buttonStyle(.borderless)
                    }
                }
            }
            .dropDestination(for: URL.self) { urls, _ in items += urls.filter { !items.contains($0) }; return true }
            if running { ProgressView(value: progress.fraction) { Text(progress.path).font(.caption) }.padding(14) }
            if !message.isEmpty { Text(message).padding(14).frame(maxWidth: .infinity, alignment: .leading) }
        }
        .onAppear { if items.isEmpty { items = tab.toolInput } }
        .confirmationDialog("Effacer definitivement \(items.count) element(s) ? Ils ne pourront pas etre recuperes.", isPresented: $confirm) {
            Button("Effacer definitivement", role: .destructive, action: run)
        }
    }

    private func run() {
        running = true
        let paths = items.map(\.path)
        Task {
            do {
                let result = try await Bridge.shared.run("shred", ["paths": paths, "passes": passes]) { progress.update($0) } as? [String: Any]
                let failures = result?["failures"] as? [String] ?? []
                message = "\(result?["erased"] as? Int ?? 0) fichier(s) efface(s)." + (failures.isEmpty ? "" : "\n" + failures.joined(separator: "\n"))
                History.shared.log("Effacement securise : \(result?["erased"] as? Int ?? 0) fichier(s)")
                items = items.filter { FileManager.default.fileExists(atPath: $0.path) }
            } catch { message = error.localizedDescription }
            running = false
        }
    }
}

// MARK: - Archives

/// Archives with the macOS tools: bsdtar (zip, 7z, rar, tar, gz, xz, iso...) and ditto.
enum Archiver {
    static let readable: Set<String> = ["zip", "7z", "rar", "tar", "gz", "tgz", "bz2", "tbz", "xz", "txz", "zst", "iso", "cab", "lzh", "lha", "cpio", "xar", "pkg"]

    enum Format: String, CaseIterable, Identifiable {
        case zip, sevenZip = "7z", tarGz = "tar.gz", tarXz = "tar.xz", tar
        var id: String { rawValue }
    }

    static func isArchive(_ url: URL) -> Bool { readable.contains(url.pathExtension.lowercased()) }

    @discardableResult
    static func run(_ tool: String, _ arguments: [String], in folder: URL? = nil) throws -> String {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: tool)
        process.arguments = arguments
        if let folder { process.currentDirectoryURL = folder }
        let output = Pipe()
        let errors = Pipe()
        process.standardOutput = output
        process.standardError = errors
        try process.run()
        let data = output.fileHandleForReading.readDataToEndOfFile()
        let errorData = errors.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        guard process.terminationStatus == 0 else {
            throw CocoaError(.fileWriteUnknown, userInfo: [NSLocalizedDescriptionKey: String(decoding: errorData, as: UTF8.self)])
        }
        return String(decoding: data, as: UTF8.self)
    }

    static func create(_ items: [URL], format: Format, name: String) throws -> URL {
        guard let folder = items.first?.deletingLastPathComponent() else { throw CocoaError(.fileNoSuchFile) }
        let target = FileOps.uniqueURL(folder.appendingPathComponent("\(name).\(format.rawValue)"))
        let names = items.map(\.lastPathComponent)
        switch format {
        case .zip:
            if items.count == 1 {
                try run("/usr/bin/ditto", ["-c", "-k", "--sequesterRsrc", "--keepParent", items[0].path, target.path])
            } else {
                try run("/usr/bin/zip", ["-r", "-y", "-q", target.path] + names, in: folder)
            }
        case .sevenZip: try run("/usr/bin/tar", ["--format", "7zip", "-cf", target.path] + names, in: folder)
        case .tarGz: try run("/usr/bin/tar", ["-czf", target.path] + names, in: folder)
        case .tarXz: try run("/usr/bin/tar", ["-cJf", target.path] + names, in: folder)
        case .tar: try run("/usr/bin/tar", ["-cf", target.path] + names, in: folder)
        }
        return target
    }

    /// Extracts into a new folder named like the archive.
    static func extract(_ archive: URL, into parent: URL? = nil) throws -> URL {
        var base = archive.deletingPathExtension()
        if base.pathExtension.lowercased() == "tar" { base = base.deletingPathExtension() }
        let target = FileOps.uniqueURL((parent ?? archive.deletingLastPathComponent()).appendingPathComponent(base.lastPathComponent))
        try FileManager.default.createDirectory(at: target, withIntermediateDirectories: true)
        try run("/usr/bin/tar", ["-xf", archive.path, "-C", target.path])
        return target
    }

    static func list(_ archive: URL) throws -> [String] {
        try run("/usr/bin/tar", ["-tf", archive.path]).split(separator: "\n").map(String.init)
    }
}

struct ArchivesTool: View {
    @Environment(WindowModel.self) private var window
    let tab: TabModel
    @State private var items: [URL] = []
    @State private var format = Archiver.Format.zip
    @State private var name = "Archive"
    @State private var archive: URL?
    @State private var content: [String] = []
    @State private var message = ""
    @State private var busy = false

    var body: some View {
        VStack(spacing: 0) {
            ToolHeader(tool: .archives) { if busy { ProgressView().controlSize(.small) } }
            Divider()
            HSplitView {
                VStack(alignment: .leading, spacing: 8) {
                    Text("Creer une archive").font(.headline)
                    List {
                        ForEach(items, id: \.self) { url in Label(url.lastPathComponent, systemImage: "doc") }
                    }
                    .dropDestination(for: URL.self) { urls, _ in items += urls; return true }
                    HStack {
                        Button("Ajouter...") { items += Picker2.items("Elements a compresser", start: tab.toolFolder) }
                        Button("Vider") { items = [] }
                    }
                    TextField("Nom", text: $name).textFieldStyle(.roundedBorder)
                    Picker("Format", selection: $format) {
                        ForEach(Archiver.Format.allCases) { Text($0.rawValue).tag($0) }
                    }
                    Button("Compresser") { compress() }.disabled(items.isEmpty || busy)
                }
                .padding()
                .frame(minWidth: 300)
                VStack(alignment: .leading, spacing: 8) {
                    Text("Ouvrir une archive").font(.headline)
                    HStack {
                        Button("Choisir...") { if let url = Picker2.file("Archive", start: tab.toolFolder) { load(url) } }
                        if let archive {
                            Text(archive.lastPathComponent).bold()
                            Spacer()
                            Button("Extraire ici") { extract(archive, nil) }
                            Button("Extraire vers...") { if let target = Picker2.folder("Extraire vers") { extract(archive, target) } }
                        }
                    }
                    List(content, id: \.self) { Text($0).font(.callout) }
                        .dropDestination(for: URL.self) { urls, _ in urls.first.map(load); return true }
                }
                .padding()
                .frame(minWidth: 360)
            }
            if !message.isEmpty { Text(message).foregroundStyle(.secondary).padding(10).frame(maxWidth: .infinity, alignment: .leading) }
        }
        .onAppear {
            let input = tab.toolInput
            if input.count == 1, Archiver.isArchive(input[0]) { load(input[0]) } else if items.isEmpty { items = input }
        }
    }

    private func load(_ url: URL) {
        archive = url
        do { content = try Archiver.list(url); message = "\(content.count) element(s) dans l'archive." }
        catch { content = []; message = error.localizedDescription }
    }

    private func compress() {
        busy = true
        let picked = items, chosen = format, base = name
        Task {
            do {
                let created = try await Task.detached { try Archiver.create(picked, format: chosen, name: base) }.value
                message = "Archive creee : \(created.path)"
                History.shared.log("Archive creee : \(created.lastPathComponent)")
            } catch { message = error.localizedDescription }
            busy = false
        }
    }

    private func extract(_ url: URL, _ target: URL?) {
        busy = true
        Task {
            do {
                let folder = try await Task.detached { try Archiver.extract(url, into: target) }.value
                message = "Extrait dans \(folder.path)"
                window.newTab(folder)
            } catch { message = error.localizedDescription }
            busy = false
        }
    }
}
