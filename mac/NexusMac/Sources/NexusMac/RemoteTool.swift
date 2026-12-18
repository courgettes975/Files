import Security
import SwiftUI

/// Passwords of remote connections, kept in the macOS keychain.
enum Keychain {
    private static let service = "NEXUS remote"

    static func password(for id: String) -> String? {
        let query: [String: Any] = [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service,
                                    kSecAttrAccount as String: id, kSecReturnData as String: true]
        var item: CFTypeRef?
        guard SecItemCopyMatching(query as CFDictionary, &item) == errSecSuccess, let data = item as? Data else { return nil }
        return String(data: data, encoding: .utf8)
    }

    static func setPassword(_ password: String?, for id: String) {
        let base: [String: Any] = [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service, kSecAttrAccount as String: id]
        SecItemDelete(base as CFDictionary)
        guard let password, !password.isEmpty else { return }
        var add = base
        add[kSecValueData as String] = Data(password.utf8)
        SecItemAdd(add as CFDictionary, nil)
    }
}

/// FTP, FTPS, SFTP and WebDAV servers (Nexus.Cloud.Remote).
struct RemoteTool: View {
    @Environment(WindowModel.self) private var window
    let tab: TabModel
    @State private var connections: [[String: Any]] = []
    @State private var editing: [String: Any]?
    @State private var session: String?
    @State private var title = ""
    @State private var path = "/"
    @State private var entries: [FoundItem] = []
    @State private var selection = Set<String>()
    @State private var busy = false
    @State private var progress = JobProgress()
    @State private var message = ""
    @State private var newFolder: String?
    @State private var renaming: FoundItem?
    @State private var newName = ""
    @State private var confirmDelete = false

    var body: some View {
        VStack(spacing: 0) {
            ToolHeader(tool: .remote) {
                if session != nil {
                    Button { goTo((path as NSString).deletingLastPathComponent) } label: { Image(systemName: "arrow.up") }.disabled(path == "/")
                    Text("\(title) : \(path)").foregroundStyle(.secondary).lineLimit(1)
                    Button("Envoyer...") { upload(Picker2.items("Fichiers a envoyer")) }
                    Button("Nouveau dossier") { newFolder = "" }
                    Button("Deconnecter") { disconnect() }
                } else {
                    Button("Nouvelle connexion") { editing = ["protocol": "Sftp", "port": 0, "startPath": "/"] }
                }
                if busy { ProgressView().controlSize(.small) }
            }
            Divider()
            if session == nil {
                List {
                    ForEach(connections.indices, id: \.self) { index in
                        let c = connections[index]
                        HStack {
                            Image(systemName: "server.rack")
                            VStack(alignment: .leading) {
                                Text(c["title"] as? String ?? "").bold()
                                Text(c["summary"] as? String ?? "").font(.caption).foregroundStyle(.secondary)
                                if c["unencrypted"] as? Bool == true { Text("Non chiffre : le mot de passe circule en clair.").font(.caption).foregroundStyle(.orange) }
                            }
                            Spacer()
                            Button("Se connecter") { connect(c) }.disabled(busy)
                            Button("Modifier") { editing = c }
                            Button(role: .destructive) {
                                let id = c["id"] as? String ?? ""
                                _ = try? Bridge.shared.call("remote.remove", ["id": id])
                                Keychain.setPassword(nil, for: id)
                                load()
                            } label: { Image(systemName: "trash") }
                        }
                        .padding(.vertical, 4)
                    }
                }
            } else {
                Table(entries, selection: $selection) {
                    TableColumn("Nom") { item in Label(item.name, systemImage: item.isDirectory ? "folder" : "doc") }
                    TableColumn("Taille") { item in Text(item.sizeText).foregroundStyle(.secondary) }.width(90)
                    TableColumn("Modifie le") { item in Text(item.modified.shortText).foregroundStyle(.secondary) }.width(150)
                }
                .contextMenu(forSelectionType: String.self) { ids in
                    Button("Telecharger...") { download(ids) }
                    Button("Renommer") { if let item = entries.first(where: { ids.contains($0.id) }) { renaming = item; newName = item.name } }.disabled(ids.count != 1)
                    Button("Supprimer", role: .destructive) { selection = ids; confirmDelete = true }
                } primaryAction: { ids in
                    if let item = entries.first(where: { ids.contains($0.id) }), item.isDirectory { goTo(item.path) } else { download(ids) }
                }
                .dropDestination(for: URL.self) { urls, _ in upload(urls); return true }
            }
            if busy && progress.total > 0 { ProgressView(value: progress.fraction) { Text(progress.path).font(.caption) }.padding(10) }
            if !message.isEmpty { Text(message).foregroundStyle(.secondary).padding(10).frame(maxWidth: .infinity, alignment: .leading) }
        }
        .onAppear(perform: load)
        .onDisappear(perform: disconnect)
        .sheet(isPresented: Binding(get: { editing != nil }, set: { if !$0 { editing = nil } })) {
            if let editing { RemoteEditor(connection: editing) { saved, password in save(saved, password) } }
        }
        .alert("Nouveau dossier", isPresented: Binding(get: { newFolder != nil }, set: { if !$0 { newFolder = nil } })) {
            TextField("Nom", text: Binding(get: { newFolder ?? "" }, set: { newFolder = $0 }))
            Button("Creer") { makeFolder(newFolder ?? "") }
            Button("Annuler", role: .cancel) {}
        }
        .alert("Renommer", isPresented: Binding(get: { renaming != nil }, set: { if !$0 { renaming = nil } })) {
            TextField("Nom", text: $newName)
            Button("Renommer") { rename() }
            Button("Annuler", role: .cancel) {}
        }
        .confirmationDialog("Supprimer \(selection.count) element(s) du serveur ?", isPresented: $confirmDelete) {
            Button("Supprimer", role: .destructive, action: delete)
        }
    }

    private func load() { connections = (try? Bridge.shared.call("remote.list")) as? [[String: Any]] ?? [] }

    private func save(_ connection: [String: Any], _ password: String?) {
        do {
            let id = try Bridge.shared.call("remote.save", connection) as? String ?? ""
            if let password { Keychain.setPassword(password, for: id) }
        } catch { message = error.localizedDescription }
        editing = nil
        load()
    }

    private func job(_ method: String, _ args: [String: Any], done: @escaping (Any) -> Void) {
        busy = true
        progress = JobProgress()
        Bridge.shared.start(method, args, progress: { progress.update($0) }) { result in
            busy = false
            switch result {
            case .success(let value): done(value)
            case .failure(let error): message = error.localizedDescription
            }
        }
    }

    private func connect(_ c: [String: Any]) {
        let id = c["id"] as? String ?? ""
        message = ""
        job("remote.connect", ["id": id, "password": Keychain.password(for: id) ?? ""]) { value in
            let dict = value as? [String: Any] ?? [:]
            session = dict["session"] as? String
            title = c["title"] as? String ?? ""
            goTo(dict["path"] as? String ?? "/")
        }
    }

    private func disconnect() {
        guard let session else { return }
        Bridge.shared.start("remote.close", ["session": session]) { _ in }
        self.session = nil
        entries = []
    }

    private func goTo(_ newPath: String) {
        guard let session else { return }
        let target = newPath.isEmpty ? "/" : newPath
        job("remote.ls", ["session": session, "path": target]) { value in
            path = target
            selection = []
            entries = (value as? [Any] ?? []).compactMap(FoundItem.init)
        }
    }

    private func picked(_ ids: Set<String>) -> [[String: Any]] {
        entries.filter { ids.contains($0.id) }.map { ["name": $0.name, "path": $0.path, "isDirectory": $0.isDirectory, "size": $0.size] }
    }

    private func download(_ ids: Set<String>) {
        guard let session, let target = Picker2.folder("Telecharger dans", start: tab.toolFolder) else { return }
        job("remote.download", ["session": session, "entries": picked(ids), "target": target.path]) { value in
            message = "\(value) element(s) telecharge(s) dans \(target.path)"
        }
    }

    private func upload(_ urls: [URL]) {
        guard let session, !urls.isEmpty else { return }
        job("remote.upload", ["session": session, "paths": urls.map(\.path), "folder": path]) { value in
            message = "\(value) element(s) envoye(s)."
            goTo(path)
        }
    }

    private func makeFolder(_ name: String) {
        guard let session, !name.isEmpty else { return }
        job("remote.mkdir", ["session": session, "folder": path, "name": name]) { _ in goTo(path) }
    }

    private func rename() {
        guard let session, let item = renaming, !newName.isEmpty else { return }
        job("remote.rename", ["session": session, "path": item.path, "name": newName]) { _ in goTo(path) }
    }

    private func delete() {
        guard let session else { return }
        job("remote.delete", ["session": session, "entries": picked(selection)]) { _ in goTo(path) }
    }
}

struct RemoteEditor: View {
    @State var connection: [String: Any]
    let save: ([String: Any], String?) -> Void
    @Environment(\.dismiss) private var dismiss
    @State private var password = ""
    @State private var passwordChanged = false

    var body: some View {
        Form {
            TextField("Nom", text: binding("name", ""))
            Picker("Protocole", selection: binding("protocol", "Sftp")) {
                Text("SFTP (SSH)").tag("Sftp")
                Text("FTPS (FTP chiffre)").tag("Ftps")
                Text("FTP (non chiffre)").tag("Ftp")
                Text("WebDAV HTTPS").tag("WebDavs")
                Text("WebDAV HTTP (non chiffre)").tag("WebDav")
            }
            TextField("Serveur", text: binding("host", ""))
            TextField("Port (0 = par defaut)", value: binding("port", 0), format: .number)
            TextField("Utilisateur", text: binding("user", ""))
            SecureField(connection["id"] == nil ? "Mot de passe" : "Mot de passe (laisser vide pour garder)", text: $password)
                .onChange(of: password) { passwordChanged = true }
            TextField("Dossier de depart", text: binding("startPath", "/"))
            Text("Le mot de passe est garde dans le trousseau de macOS.").font(.caption).foregroundStyle(.secondary)
            HStack {
                Spacer()
                Button("Annuler", role: .cancel) { dismiss() }
                Button("Enregistrer") { save(connection, passwordChanged ? password : nil) }
                    .keyboardShortcut(.defaultAction)
                    .disabled((connection["host"] as? String ?? "").isEmpty)
            }
        }
        .padding()
        .frame(width: 480)
    }

    private func binding<T>(_ key: String, _ fallback: T) -> Binding<T> {
        Binding(get: { connection[key] as? T ?? fallback }, set: { connection[key] = $0 })
    }
}
