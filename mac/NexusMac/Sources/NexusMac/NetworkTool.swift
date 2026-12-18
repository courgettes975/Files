import SwiftUI

/// NEXUS on the local network: other computers, chat, files, clipboard, shared folders.
struct NetworkTool: View {
    @Environment(WindowModel.self) private var window
    let tab: TabModel
    @State private var events = EventCenter.shared
    @State private var selected: String?
    @State private var draft = ""
    @State private var sending = JobProgress()
    @State private var isSending = false
    @State private var message = ""
    @State private var showShares = false

    var body: some View {
        VStack(spacing: 0) {
            ToolHeader(tool: .network) {
                if !events.receiving.isEmpty { Text(events.receiving).font(.caption).foregroundStyle(.secondary) }
                Toggle("Recevoir le presse-papiers", isOn: Binding(get: { events.receiveClipboard }, set: { events.receiveClipboard = $0 }))
                Button("Partages...") { showShares = true }
                Toggle("Reseau NEXUS actif", isOn: Binding(get: { events.running }, set: { events.setRunning($0) }))
                    .toggleStyle(.switch)
            }
            Divider()
            if !events.running {
                ContentUnavailableView {
                    Label("Reseau NEXUS arrete", systemImage: "network.slash")
                } description: {
                    Text("Activez-le pour voir les autres ordinateurs NEXUS (Mac ou Windows) du reseau local, discuter et echanger des fichiers. Les echanges sont chiffres (TLS) et chaque appareil doit etre associe avec un code.")
                } actions: {
                    Button("Activer") { events.setRunning(true) }
                }
            } else {
                HSplitView {
                    List(events.peers, selection: $selected) { peer in
                        HStack {
                            Circle().fill(peer.online ? Color.green : Color.gray).frame(width: 8, height: 8)
                            VStack(alignment: .leading) {
                                Text(peer.name).bold()
                                Text(peer.machine + (peer.address.isEmpty ? "" : " - \(peer.address)")).font(.caption).foregroundStyle(.secondary)
                            }
                            Spacer()
                            if let count = events.unread[peer.id], count > 0 {
                                Text("\(count)").font(.caption.bold()).padding(.horizontal, 6).background(Color.red, in: Capsule()).foregroundStyle(.white)
                            }
                            Image(systemName: peer.paired ? "lock.fill" : "lock.open").foregroundStyle(peer.paired ? .green : .secondary)
                        }
                        .tag(peer.id)
                    }
                    .frame(minWidth: 240, idealWidth: 280)
                    if let peer = events.peers.first(where: { $0.id == selected }) {
                        PeerPanel(peer: peer, draft: $draft, sending: $sending, isSending: $isSending, message: $message)
                            .frame(minWidth: 380)
                            .onAppear { events.unread[peer.id] = 0 }
                    } else {
                        ContentUnavailableView("Choisissez un appareil", systemImage: "desktopcomputer")
                            .frame(minWidth: 380)
                    }
                }
            }
        }
        .onAppear { events.refresh() }
        .sheet(isPresented: $showShares) { SharesEditor(peers: events.peers) }
    }
}

struct PeerPanel: View {
    let peer: EventCenter.Peer
    @Binding var draft: String
    @Binding var sending: JobProgress
    @Binding var isSending: Bool
    @Binding var message: String
    @State private var events = EventCenter.shared
    @State private var browsing = false

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Text(peer.name).font(.headline)
                Spacer()
                if peer.paired {
                    Button("Envoyer des fichiers...") { send(Picker2.items("Fichiers a envoyer")) }.disabled(!peer.online || isSending)
                    Button("Envoyer le presse-papiers") { sendClipboard() }.disabled(!peer.online)
                    Button("Ses partages...") { browsing = true }.disabled(!peer.online)
                    Button("Oublier", role: .destructive) { _ = try? Bridge.shared.call("net.forget", ["peer": peer.id]) }
                } else {
                    Button("Associer...") { pair() }.disabled(!peer.online)
                }
            }
            .padding(10)
            if isSending { ProgressView(value: sending.fraction) { Text(sending.path).font(.caption) }.padding(.horizontal, 10) }
            if !message.isEmpty { Text(message).font(.caption).foregroundStyle(.secondary).padding(.horizontal, 10) }
            Divider()
            ScrollViewReader { proxy in
                ScrollView {
                    VStack(alignment: .leading, spacing: 6) {
                        ForEach(events.messages[peer.id] ?? []) { item in
                            HStack {
                                if item.mine { Spacer() }
                                VStack(alignment: item.mine ? .trailing : .leading) {
                                    Text(item.text).textSelection(.enabled).padding(8)
                                        .background(item.mine ? Color.accentColor.opacity(0.25) : Color.secondary.opacity(0.15), in: RoundedRectangle(cornerRadius: 8))
                                    Text(item.date.formatted(date: .omitted, time: .shortened)).font(.caption2).foregroundStyle(.secondary)
                                }
                                if !item.mine { Spacer() }
                            }
                            .id(item.id)
                        }
                    }
                    .padding(10)
                }
                .onChange(of: events.messages[peer.id]?.count) { if let last = events.messages[peer.id]?.last { proxy.scrollTo(last.id) } }
            }
            .dropDestination(for: URL.self) { urls, _ in send(urls); return true }
            HStack {
                TextField("Message", text: $draft).textFieldStyle(.roundedBorder).onSubmit(sendText)
                Button("Envoyer", action: sendText).disabled(draft.isEmpty || !peer.online || !peer.paired)
            }
            .padding(10)
        }
        .sheet(isPresented: $browsing) { RemoteSharesBrowser(peer: peer) }
    }

    private func sendText() {
        guard !draft.isEmpty else { return }
        events.send(draft, to: peer)
        draft = ""
    }

    private func pair() {
        message = "Association en cours : un code va s'afficher sur l'autre appareil."
        Bridge.shared.start("net.pair", ["peer": peer.id]) { result in
            switch result {
            case .success(let value): message = value as? String == "Paired" ? "Appareil associe." : "Association : \(value)"
            case .failure(let error): message = error.localizedDescription
            }
        }
    }

    private func send(_ urls: [URL]) {
        guard !urls.isEmpty else { return }
        isSending = true
        sending = JobProgress()
        Bridge.shared.start("net.sendFiles", ["peer": peer.id, "paths": urls.map(\.path)], progress: { sending.update($0) }) { result in
            isSending = false
            switch result {
            case .success(let value):
                let dict = value as? [String: Any] ?? [:]
                message = dict["status"] as? String == "Completed" ? "\(dict["count"] as? Int ?? 0) fichier(s) envoye(s)." : "Envoi : \(dict["status"] as? String ?? "") \(dict["error"] as? String ?? "")"
                events.messages[peer.id, default: []].append(.init(mine: true, author: NSFullUserName(), text: message))
            case .failure(let error): message = error.localizedDescription
            }
        }
    }

    private func sendClipboard() {
        let board = NSPasteboard.general
        var args: [String: Any] = ["peer": peer.id]
        if let text = board.string(forType: .string) { args["text"] = text }
        if let png = board.data(forType: .png) { args["image"] = png.base64EncodedString() }
        else if let tiff = board.data(forType: .tiff), let rep = NSBitmapImageRep(data: tiff), let png = rep.representation(using: .png, properties: [:]) { args["image"] = png.base64EncodedString() }
        Bridge.shared.start("net.sendClipboard", args) { result in
            message = (try? result.get()) != nil ? "Presse-papiers envoye." : "Echec de l'envoi du presse-papiers."
        }
    }
}

/// Folders this Mac shares with paired devices.
struct SharesEditor: View {
    let peers: [EventCenter.Peer]
    @Environment(\.dismiss) private var dismiss
    @State private var shares: [[String: Any]] = []

    var body: some View {
        VStack(alignment: .leading) {
            Text("Dossiers partages avec les appareils associes").font(.headline)
            List {
                ForEach(shares.indices, id: \.self) { index in
                    let share = shares[index]
                    let allowed = Set(share["peers"] as? [String] ?? [])
                    VStack(alignment: .leading) {
                        HStack {
                            Text(share["name"] as? String ?? "").bold()
                            Text(share["path"] as? String ?? "").foregroundStyle(.secondary)
                            Spacer()
                            Button(role: .destructive) {
                                _ = try? Bridge.shared.call("net.removeShare", ["id": share["id"] as? String ?? ""])
                                load()
                            } label: { Image(systemName: "trash") }
                        }
                        HStack {
                            Text("Visible par :").font(.caption)
                            ForEach(peers.filter(\.paired)) { peer in
                                Toggle(peer.name, isOn: Binding(get: { allowed.contains(peer.id) }, set: { on in
                                    var next = allowed
                                    if on { next.insert(peer.id) } else { next.remove(peer.id) }
                                    var updated = share
                                    updated["peers"] = Array(next)
                                    _ = try? Bridge.shared.call("net.saveShare", updated)
                                    load()
                                }))
                                .toggleStyle(.checkbox)
                            }
                        }
                    }
                }
            }
            .frame(minHeight: 220)
            HStack {
                Button("Partager un dossier...") {
                    if let url = Picker2.folder("Dossier a partager") {
                        _ = try? Bridge.shared.call("net.saveShare", ["path": url.path, "name": url.lastPathComponent, "peers": peers.filter(\.paired).map(\.id)])
                        load()
                    }
                }
                Spacer()
                Button("Fermer") { dismiss() }.keyboardShortcut(.defaultAction)
            }
        }
        .padding()
        .frame(width: 640)
        .onAppear(perform: load)
    }

    private func load() {
        shares = ((try? Bridge.shared.call("net.shares")) as? [String: Any])?["shares"] as? [[String: Any]] ?? []
    }
}

/// Browses the folders another device shares, and downloads from them.
struct RemoteSharesBrowser: View {
    let peer: EventCenter.Peer
    @Environment(\.dismiss) private var dismiss
    @State private var shares: [[String: Any]] = []
    @State private var share: String?
    @State private var path = ""
    @State private var entries: [FoundItem] = []
    @State private var selection = Set<String>()
    @State private var message = ""
    @State private var busy = false

    var body: some View {
        VStack(alignment: .leading) {
            HStack {
                Picker("Partage", selection: $share) {
                    Text("Choisir").tag(String?.none)
                    ForEach(shares.indices, id: \.self) { i in Text(shares[i]["name"] as? String ?? "").tag(shares[i]["id"] as? String) }
                }
                .frame(width: 260)
                Button { path = (path as NSString).deletingLastPathComponent; browse() } label: { Image(systemName: "arrow.up") }.disabled(path.isEmpty)
                Text("/" + path).foregroundStyle(.secondary)
                Spacer()
                if busy { ProgressView().controlSize(.small) }
            }
            Table(entries, selection: $selection) {
                TableColumn("Nom") { item in Label(item.name, systemImage: item.isDirectory ? "folder" : "doc") }
                TableColumn("Taille") { item in Text(item.sizeText) }.width(80)
                TableColumn("Modifie le") { item in Text(item.modified.shortText) }.width(140)
            }
            .contextMenu(forSelectionType: String.self) { _ in } primaryAction: { ids in
                if let item = entries.first(where: { ids.contains($0.id) }), item.isDirectory { path = item.path; browse() }
            }
            HStack {
                Text(message).foregroundStyle(.secondary)
                Spacer()
                Button("Telecharger...") { download() }.disabled(selection.isEmpty || busy)
                Button("Fermer") { dismiss() }
            }
        }
        .padding()
        .frame(width: 720, height: 480)
        .onAppear {
            Bridge.shared.start("net.remoteShares", ["peer": peer.id]) { result in
                shares = (try? result.get()) as? [[String: Any]] ?? []
                if shares.isEmpty { message = "Cet appareil ne partage aucun dossier avec vous." }
            }
        }
        .onChange(of: share) { path = ""; browse() }
    }

    private func browse() {
        guard let share else { return }
        busy = true
        Bridge.shared.start("net.browse", ["peer": peer.id, "share": share, "path": path]) { result in
            busy = false
            switch result {
            case .success(let list):
                entries = (list as? [Any] ?? []).compactMap(FoundItem.init)
                    .sorted { ($0.isDirectory ? 0 : 1, $0.name.lowercased()) < ($1.isDirectory ? 0 : 1, $1.name.lowercased()) }
            case .failure(let error): message = error.localizedDescription
            }
        }
    }

    private func download() {
        guard let share, let target = Picker2.folder("Telecharger dans") else { return }
        let picked = entries.filter { selection.contains($0.id) }
        busy = true
        Bridge.shared.start("net.download", ["peer": peer.id, "share": share, "target": target.path,
                                             "paths": picked.map(\.path), "folders": picked.filter(\.isDirectory).map(\.path)],
                            progress: { p in message = ((p as? [String: Any])?["path"] as? String) ?? "" }) { result in
            busy = false
            message = (try? result.get()).map { "\($0) fichier(s) telecharge(s)." } ?? "Echec du telechargement."
        }
    }
}

/// Questions from the network (pairing, incoming files, server keys), shown as alerts.
struct QuestionsOverlay: ViewModifier {
    @State private var events = EventCenter.shared
    @State private var code = ""

    func body(content: Content) -> some View {
        let question = events.questions.first
        content.sheet(item: Binding(get: { question }, set: { _ in })) { q in
            VStack(alignment: .leading, spacing: 12) {
                switch q.kind {
                case "pairingRequest":
                    Text("\(q.payload["name"] as? String ?? "") (\(q.payload["machine"] as? String ?? "")) veut s'associer a ce Mac.").font(.headline)
                    Text("Verifiez que ce code est le meme sur l'autre appareil :")
                    Text(q.payload["code"] as? String ?? "").font(.system(size: 34, weight: .bold, design: .monospaced))
                    buttons(q, yes: "Associer", no: "Refuser")
                case "pairingCode":
                    Text("Tapez le code affiche sur \(q.payload["name"] as? String ?? "")").font(.headline)
                    TextField("Code", text: $code).font(.title2.monospaced())
                    HStack {
                        Spacer()
                        Button("Annuler") { events.answer(q, nil); code = "" }
                        Button("Valider") { events.answer(q, code); code = "" }.keyboardShortcut(.defaultAction)
                    }
                case "transferRequest":
                    let size = ByteCountFormatter.string(fromByteCount: (q.payload["size"] as? NSNumber)?.int64Value ?? 0, countStyle: .file)
                    Text("\(q.payload["name"] as? String ?? "") (\(q.payload["machine"] as? String ?? "")) veut vous envoyer \(q.payload["count"] as? Int ?? 0) fichier(s), \(size).").font(.headline)
                    Text("Ils seront enregistres dans Telechargements/NEXUS.")
                    buttons(q, yes: "Accepter", no: "Refuser")
                case "remoteTrust":
                    Text(q.payload["changed"] as? Bool == true ? "ATTENTION : la cle du serveur a change" : "Nouveau serveur").font(.headline)
                        .foregroundStyle(q.payload["changed"] as? Bool == true ? .red : .primary)
                    Text("\(q.payload["host"] as? String ?? "")\nEmpreinte : \(q.payload["fingerprint"] as? String ?? "")").textSelection(.enabled)
                    Text("Faire confiance a ce serveur ?")
                    buttons(q, yes: "Faire confiance", no: "Annuler")
                default:
                    buttons(q, yes: "OK", no: "Annuler")
                }
            }
            .padding()
            .frame(width: 460)
        }
    }

    private func buttons(_ q: EventCenter.Question, yes: String, no: String) -> some View {
        HStack {
            Spacer()
            Button(no) { events.answer(q, "no") }
            Button(yes) { events.answer(q, "yes") }.keyboardShortcut(.defaultAction)
        }
    }
}
