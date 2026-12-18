import SwiftUI

// MARK: - Compare

struct CompareTool: View {
    @Environment(WindowModel.self) private var window
    let tab: TabModel
    @State private var left = ""
    @State private var right = ""
    @State private var content = false
    @State private var onlyDifferences = true
    @State private var entries: [Entry] = []
    @State private var selection = Set<String>()
    @State private var running = false
    @State private var message = ""
    @State private var diff: DiffPair?

    struct Entry: Identifiable {
        let path: String
        let status: String
        let left: [String: Any]?
        let right: [String: Any]?
        var id: String { path }
        var isFolder: Bool { (left?["isFolder"] ?? right?["isFolder"]) as? Bool ?? false }
    }

    struct DiffPair: Identifiable {
        let left: URL
        let right: URL
        var id: String { left.path }
    }

    var body: some View {
        VStack(spacing: 0) {
            ToolHeader(tool: .compare) {
                Toggle("Comparer le contenu", isOn: $content)
                Toggle("Differences seulement", isOn: $onlyDifferences)
                if running { ProgressView().controlSize(.small) } else {
                    Button("Comparer") { run() }.keyboardShortcut(.defaultAction).disabled(left.isEmpty || right.isEmpty)
                }
            }
            VStack(spacing: 6) {
                FolderField(label: "Gauche", path: $left)
                FolderField(label: "Droite", path: $right)
            }
            .padding(.horizontal, 14)
            .padding(.bottom, 8)
            Divider()
            Table(shown, selection: $selection) {
                TableColumn("Chemin") { entry in
                    Label(entry.path, systemImage: entry.isFolder ? "folder" : "doc").lineLimit(1)
                }
                TableColumn("Etat") { entry in Text(label(entry.status)).foregroundStyle(color(entry.status)) }.width(150)
                TableColumn("Gauche") { entry in Text(sideText(entry.left)).foregroundStyle(.secondary) }.width(190)
                TableColumn("Droite") { entry in Text(sideText(entry.right)).foregroundStyle(.secondary) }.width(190)
            }
            .contextMenu(forSelectionType: String.self) { ids in
                Button("Copier vers la droite") { copy(ids, toRight: true) }
                Button("Copier vers la gauche") { copy(ids, toRight: false) }
                Button("Voir les differences de texte") { showDiff(ids.first) }.disabled(ids.count != 1)
            } primaryAction: { ids in showDiff(ids.first) }
            HStack {
                Text(message).foregroundStyle(.secondary)
                Spacer()
                Button("Copier la selection vers la droite") { copy(selection, toRight: true) }.disabled(selection.isEmpty)
                Button("Copier la selection vers la gauche") { copy(selection, toRight: false) }.disabled(selection.isEmpty)
            }
            .padding(14)
        }
        .onAppear {
            if left.isEmpty { left = tab.toolFolder.path }
            if right.isEmpty, let dual = window.tabs.first(where: { $0.tool == nil && $0.isDual }) {
                left = dual.active.url.path
                right = dual.other?.url.path ?? ""
            }
        }
        .sheet(item: $diff) { pair in DiffView(left: pair.left, right: pair.right) }
    }

    private var shown: [Entry] { onlyDifferences ? entries.filter { $0.status != "Same" } : entries }

    private func label(_ status: String) -> String {
        switch status {
        case "Same": "Identique"
        case "LeftOnly": "Seulement a gauche"
        case "RightOnly": "Seulement a droite"
        case "Different": "Contenu different"
        case "LeftNewer": "Plus recent a gauche"
        case "RightNewer": "Plus recent a droite"
        case "TypeMismatch": "Fichier / dossier"
        default: status
        }
    }

    private func color(_ status: String) -> Color {
        switch status {
        case "Same": .secondary
        case "LeftOnly", "LeftNewer": .blue
        case "RightOnly", "RightNewer": .orange
        default: .red
        }
    }

    private func sideText(_ side: [String: Any]?) -> String {
        guard let side else { return "--" }
        if side["isFolder"] as? Bool == true { return "Dossier" }
        let size = ByteCountFormatter.string(fromByteCount: (side["size"] as? NSNumber)?.int64Value ?? 0, countStyle: .file)
        return "\(size), \(ISO8601.parse(side["modified"] as? String).shortText)"
    }

    private func run() {
        running = true
        message = ""
        Task {
            do {
                let result = try await Bridge.shared.run("compare", ["left": left, "right": right, "content": content]) as? [[String: Any]] ?? []
                entries = result.map { Entry(path: $0["path"] as? String ?? "", status: $0["status"] as? String ?? "", left: $0["left"] as? [String: Any], right: $0["right"] as? [String: Any]) }
                message = "\(entries.count) chemin(s), \(entries.filter { $0.status != "Same" }.count) difference(s)"
            } catch { message = error.localizedDescription }
            running = false
        }
    }

    private func copy(_ ids: Set<String>, toRight: Bool) {
        let from = URL(fileURLWithPath: toRight ? left : right)
        let to = URL(fileURLWithPath: toRight ? right : left)
        var errors: [String] = []
        for path in ids.sorted() {
            let source = from.appendingPathComponent(path)
            let target = to.appendingPathComponent(path)
            guard FileManager.default.fileExists(atPath: source.path) else { continue }
            do {
                try FileManager.default.createDirectory(at: target.deletingLastPathComponent(), withIntermediateDirectories: true)
                if FileManager.default.fileExists(atPath: target.path) {
                    _ = try FileManager.default.replaceItemAt(target, withItemAt: try copyToTemp(source))
                } else {
                    try FileManager.default.copyItem(at: source, to: target)
                }
            } catch { errors.append("\(path) : \(error.localizedDescription)") }
        }
        message = errors.isEmpty ? "\(ids.count) element(s) copie(s)." : errors.joined(separator: "\n")
        History.shared.log("Comparer : \(ids.count) element(s) copie(s) vers la \(toRight ? "droite" : "gauche")")
        run()
    }

    private func copyToTemp(_ url: URL) throws -> URL {
        let temp = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString + "-" + url.lastPathComponent)
        try FileManager.default.copyItem(at: url, to: temp)
        return temp
    }

    private func showDiff(_ id: String?) {
        guard let id, let entry = entries.first(where: { $0.id == id }), entry.left != nil, entry.right != nil, !entry.isFolder else { return }
        diff = DiffPair(left: URL(fileURLWithPath: left).appendingPathComponent(id), right: URL(fileURLWithPath: right).appendingPathComponent(id))
    }
}

/// Side by side text differences (Nexus.Sync.Compare.TextDiff).
struct DiffView: View {
    let left: URL
    let right: URL
    @Environment(\.dismiss) private var dismiss
    @State private var rows: [[String: Any]] = []
    @State private var error = ""
    @State private var ignoreWhitespace = false

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Text(left.lastPathComponent).font(.headline)
                Spacer()
                Toggle("Ignorer les espaces", isOn: $ignoreWhitespace).onChange(of: ignoreWhitespace) { load() }
                Button("Fermer") { dismiss() }.keyboardShortcut(.cancelAction)
            }
            .padding()
            if !error.isEmpty { Text(error).foregroundStyle(.red).padding() }
            ScrollView([.vertical, .horizontal]) {
                LazyVStack(alignment: .leading, spacing: 0) {
                    ForEach(rows.indices, id: \.self) { index in
                        let row = rows[index]
                        HStack(spacing: 0) {
                            cell(row["ln"] as? Int ?? 0, row["lt"] as? String, row["lk"] as? String ?? "")
                            Divider()
                            cell(row["rn"] as? Int ?? 0, row["rt"] as? String, row["rk"] as? String ?? "")
                        }
                    }
                }
                .font(.system(.caption, design: .monospaced))
            }
        }
        .frame(minWidth: 900, minHeight: 560)
        .onAppear(perform: load)
    }

    private func cell(_ number: Int, _ text: String?, _ kind: String) -> some View {
        HStack(spacing: 6) {
            Text(number > 0 ? "\(number)" : "").foregroundStyle(.secondary).frame(width: 44, alignment: .trailing)
            Text(text ?? "").frame(width: 400, alignment: .leading).lineLimit(1)
        }
        .padding(.vertical, 1)
        .background(kind == "Removed" ? Color.red.opacity(0.18) : kind == "Added" ? Color.green.opacity(0.18) : Color.clear)
    }

    private func load() {
        do {
            rows = try Bridge.shared.call("diff", ["left": left.path, "right": right.path, "ignoreWhitespace": ignoreWhitespace]) as? [[String: Any]] ?? []
        } catch { self.error = error.localizedDescription }
    }
}

// MARK: - Sync

struct SyncTool: View {
    let tab: TabModel
    @State private var jobs: [[String: Any]] = []
    @State private var editing: [String: Any]?
    @State private var plan: [[String: Any]] = []
    @State private var running: String?
    @State private var progress = JobProgress()
    @State private var message = ""
    @State private var task: Task<Void, Never>?

    var body: some View {
        VStack(spacing: 0) {
            ToolHeader(tool: .sync) {
                Button("Nouvelle synchronisation") { editing = ["left": tab.toolFolder.path, "right": "", "mode": "Update", "interval": 0, "name": ""] }
            }
            Divider()
            List {
                ForEach(jobs.indices, id: \.self) { index in
                    let job = jobs[index]
                    let id = job["id"] as? String ?? ""
                    HStack {
                        VStack(alignment: .leading, spacing: 2) {
                            Text((job["name"] as? String).flatMap { $0.isEmpty ? nil : $0 } ?? "Synchronisation").bold()
                            Text("\(job["left"] as? String ?? "")  ->  \(job["right"] as? String ?? "")").font(.caption).lineLimit(1).truncationMode(.middle)
                            Text("\(modeLabel(job["mode"] as? String ?? "")), \(intervalLabel(job["interval"] as? Int ?? 0)). \(lastRun(job))").font(.caption).foregroundStyle(.secondary)
                        }
                        Spacer()
                        if running == id {
                            ProgressView(value: progress.fraction).frame(width: 120)
                            Button("Stop") { task?.cancel() }
                        } else {
                            Button("Apercu") { preview(job) }
                            Button("Lancer") { runJob(id) }.disabled(running != nil)
                            Button("Modifier") { editing = job }
                            Button(role: .destructive) { remove(id) } label: { Image(systemName: "trash") }
                        }
                    }
                    .padding(.vertical, 4)
                }
            }
            .frame(minHeight: 160)
            if !plan.isEmpty || !message.isEmpty {
                Divider()
                VStack(alignment: .leading) {
                    Text(message).foregroundStyle(.secondary)
                    if !plan.isEmpty {
                        List(plan.indices, id: \.self) { index in
                            let action = plan[index]
                            HStack {
                                Text(actionLabel(action["kind"] as? String ?? "")).frame(width: 170, alignment: .leading)
                                    .foregroundStyle(action["kind"] as? String == "Conflict" ? .red : .primary)
                                Text(action["path"] as? String ?? "")
                            }
                        }
                        .frame(minHeight: 160)
                    }
                }
                .padding(14)
            }
        }
        .onAppear(perform: reload)
        .sheet(isPresented: Binding(get: { editing != nil }, set: { if !$0 { editing = nil } })) {
            if let editing { SyncJobEditor(job: editing) { saved in save(saved) } }
        }
    }

    private func reload() { jobs = (try? Bridge.shared.call("sync.jobs")) as? [[String: Any]] ?? [] }

    private func lastRun(_ job: [String: Any]) -> String {
        guard let date = job["lastRun"] as? String else { return "Jamais lancee." }
        return "Derniere fois : \(ISO8601.parse(date).shortText), \(job["lastResult"] as? String ?? "")"
    }

    private func save(_ job: [String: Any]) {
        do { _ = try Bridge.shared.call("sync.saveJob", job) } catch { message = error.localizedDescription }
        editing = nil
        reload()
    }

    private func remove(_ id: String) {
        _ = try? Bridge.shared.call("sync.removeJob", ["id": id])
        reload()
    }

    private func preview(_ job: [String: Any]) {
        message = "Calcul..."
        Task {
            do {
                plan = try await Bridge.shared.run("sync.plan", job) as? [[String: Any]] ?? []
                message = plan.isEmpty ? "Rien a faire : les dossiers sont a jour." : "\(plan.count) action(s) prevue(s)"
            } catch { message = error.localizedDescription }
        }
    }

    private func runJob(_ id: String) {
        running = id
        progress = JobProgress()
        task = Task {
            do {
                let result = try await Bridge.shared.run("sync.runJob", ["id": id]) { progress.update($0) } as? [String: Any]
                message = result?["summary"] as? String ?? ""
                History.shared.log("Synchronisation : \(message)")
            } catch { message = error is CancellationError ? "Synchronisation arretee." : error.localizedDescription }
            plan = []
            running = nil
            reload()
        }
    }
}

func modeLabel(_ mode: String) -> String {
    switch mode {
    case "Mirror": "Miroir (la droite devient une copie exacte)"
    case "TwoWay": "Dans les deux sens"
    default: "Mise a jour (gauche vers droite)"
    }
}

func intervalLabel(_ minutes: Int) -> String {
    switch minutes {
    case 0: "a la demande"
    case 60: "toutes les heures"
    case 1440: "tous les jours"
    default: "toutes les \(minutes) min"
    }
}

func actionLabel(_ kind: String) -> String {
    switch kind {
    case "CopyToRight": "Copier vers la droite"
    case "CopyToLeft": "Copier vers la gauche"
    case "DeleteRight": "Retirer a droite"
    case "Conflict": "Conflit"
    default: kind
    }
}

struct SyncJobEditor: View {
    @State var job: [String: Any]
    let save: ([String: Any]) -> Void
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        Form {
            TextField("Nom", text: binding("name", ""))
            FolderField(label: "Gauche", path: binding("left", ""))
            FolderField(label: "Droite", path: binding("right", ""))
            Picker("Mode", selection: binding("mode", "Update")) {
                Text(modeLabel("Update")).tag("Update")
                Text(modeLabel("Mirror")).tag("Mirror")
                Text(modeLabel("TwoWay")).tag("TwoWay")
            }
            Toggle("Comparer le contenu (plus lent, plus sur)", isOn: binding("content", false))
            Picker("Automatique", selection: binding("interval", 0)) {
                Text("Non").tag(0)
                Text("Toutes les 15 min").tag(15)
                Text("Toutes les heures").tag(60)
                Text("Tous les jours").tag(1440)
            }
            HStack {
                Spacer()
                Button("Annuler", role: .cancel) { dismiss() }
                Button("Enregistrer") { save(job) }.keyboardShortcut(.defaultAction)
                    .disabled((job["left"] as? String ?? "").isEmpty || (job["right"] as? String ?? "").isEmpty)
            }
        }
        .padding()
        .frame(width: 620)
    }

    private func binding<T>(_ key: String, _ fallback: T) -> Binding<T> {
        Binding(get: { job[key] as? T ?? fallback }, set: { job[key] = $0 })
    }
}

// MARK: - Backup

struct BackupTool: View {
    let tab: TabModel
    @State private var jobs: [[String: Any]] = []
    @State private var editing: [String: Any]?
    @State private var selected: String?
    @State private var versions: [[String: Any]] = []
    @State private var running: String?
    @State private var progress = JobProgress()
    @State private var message = ""
    @State private var task: Task<Void, Never>?

    var body: some View {
        VStack(spacing: 0) {
            ToolHeader(tool: .backup) {
                Button("Nouvelle sauvegarde") { editing = ["source": tab.toolFolder.path, "destination": "", "keep": 30, "interval": 0, "name": ""] }
            }
            Divider()
            HSplitView {
                List(selection: $selected) {
                    ForEach(jobs.indices, id: \.self) { index in
                        let job = jobs[index]
                        let id = job["id"] as? String ?? ""
                        VStack(alignment: .leading, spacing: 2) {
                            HStack {
                                Text((job["name"] as? String).flatMap { $0.isEmpty ? nil : $0 } ?? "Sauvegarde").bold()
                                Spacer()
                                if running == id {
                                    ProgressView(value: progress.fraction).frame(width: 100)
                                    Button("Stop") { task?.cancel() }
                                } else {
                                    Button("Lancer") { run(id) }.disabled(running != nil)
                                    Button("Modifier") { editing = job }
                                    Button(role: .destructive) { remove(id) } label: { Image(systemName: "trash") }
                                }
                            }
                            Text("\(job["source"] as? String ?? "")  ->  \(job["destination"] as? String ?? "")").font(.caption).lineLimit(1).truncationMode(.middle)
                            Text("Garde \(job["keep"] as? Int ?? 30) versions, \(intervalLabel(job["interval"] as? Int ?? 0)). \(job["lastResult"] as? String ?? "")")
                                .font(.caption).foregroundStyle(.secondary)
                        }
                        .tag(id)
                        .padding(.vertical, 3)
                    }
                }
                .frame(minWidth: 380)
                VStack(alignment: .leading) {
                    Text("Versions").font(.headline)
                    List(versions.indices, id: \.self) { index in
                        let version = versions[index]
                        HStack {
                            VStack(alignment: .leading) {
                                Text(ISO8601.parse(version["created"] as? String).shortText)
                                Text("\(version["files"] as? Int ?? 0) fichiers, \(version["changed"] as? Int ?? 0) modifies, \(ByteCountFormatter.string(fromByteCount: (version["size"] as? NSNumber)?.int64Value ?? 0, countStyle: .file))")
                                    .font(.caption).foregroundStyle(.secondary)
                            }
                            Spacer()
                            Button("Restaurer...") { restore(version["id"] as? String ?? "") }
                        }
                    }
                }
                .padding(10)
                .frame(minWidth: 320)
            }
            if !message.isEmpty { Text(message).foregroundStyle(.secondary).padding(10).frame(maxWidth: .infinity, alignment: .leading) }
        }
        .onAppear(perform: reload)
        .onChange(of: selected) { loadVersions() }
        .sheet(isPresented: Binding(get: { editing != nil }, set: { if !$0 { editing = nil } })) {
            if let editing { BackupJobEditor(job: editing) { saved in save(saved) } }
        }
    }

    private var selectedJob: [String: Any]? { jobs.first { $0["id"] as? String == selected } }

    private func reload() {
        jobs = (try? Bridge.shared.call("backup.jobs")) as? [[String: Any]] ?? []
        loadVersions()
    }

    private func loadVersions() {
        guard let destination = selectedJob?["destination"] as? String else { versions = []; return }
        versions = ((try? Bridge.shared.call("backup.versions", ["destination": destination])) as? [[String: Any]] ?? []).reversed()
    }

    private func save(_ job: [String: Any]) {
        do { _ = try Bridge.shared.call("backup.saveJob", job) } catch { message = error.localizedDescription }
        editing = nil
        reload()
    }

    private func remove(_ id: String) {
        _ = try? Bridge.shared.call("backup.removeJob", ["id": id])
        reload()
    }

    private func run(_ id: String) {
        running = id
        progress = JobProgress()
        task = Task {
            do {
                let result = try await Bridge.shared.run("backup.runJob", ["id": id]) { progress.update($0) } as? [String: Any]
                message = result?["summary"] as? String ?? ""
                History.shared.log("Sauvegarde : \(message)")
            } catch { message = error is CancellationError ? "Sauvegarde arretee." : error.localizedDescription }
            running = nil
            reload()
        }
    }

    private func restore(_ version: String) {
        guard let destination = selectedJob?["destination"] as? String,
              let target = Picker2.folder("Restaurer dans quel dossier ?") else { return }
        message = "Restauration..."
        Task {
            do {
                let count = try await Bridge.shared.run("backup.restore", ["destination": destination, "version": version, "target": target.path]) { progress.update($0) }
                message = "\(count) fichier(s) restaure(s) dans \(target.path)"
            } catch { message = error.localizedDescription }
        }
    }
}

struct BackupJobEditor: View {
    @State var job: [String: Any]
    let save: ([String: Any]) -> Void
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        Form {
            TextField("Nom", text: binding("name", ""))
            FolderField(label: "Source", path: binding("source", ""))
            FolderField(label: "Destination", path: binding("destination", ""))
            Stepper("Versions gardees : \(job["keep"] as? Int ?? 30)", value: binding("keep", 30), in: 1...1000)
            Picker("Automatique", selection: binding("interval", 0)) {
                Text("Non").tag(0)
                Text("Toutes les heures").tag(60)
                Text("Tous les jours").tag(1440)
                Text("Toutes les semaines").tag(10080)
            }
            HStack {
                Spacer()
                Button("Annuler", role: .cancel) { dismiss() }
                Button("Enregistrer") { save(job) }.keyboardShortcut(.defaultAction)
                    .disabled((job["source"] as? String ?? "").isEmpty || (job["destination"] as? String ?? "").isEmpty)
            }
        }
        .padding()
        .frame(width: 620)
    }

    private func binding<T>(_ key: String, _ fallback: T) -> Binding<T> {
        Binding(get: { job[key] as? T ?? fallback }, set: { job[key] = $0 })
    }
}

/// Runs the sync and backup jobs that are due, every minute while NEXUS is open.
final class JobScheduler {
    static let shared = JobScheduler()
    private var timer: Timer?
    private var running = Set<String>()

    func start() {
        guard timer == nil else { return }
        timer = Timer.scheduledTimer(withTimeInterval: 60, repeats: true) { [weak self] _ in self?.tick() }
        DispatchQueue.main.asyncAfter(deadline: .now() + 10) { [weak self] in self?.tick() }
    }

    private func tick() {
        for (list, run) in [("sync.jobs", "sync.runJob"), ("backup.jobs", "backup.runJob")] {
            let jobs = (try? Bridge.shared.call(list)) as? [[String: Any]] ?? []
            for job in jobs where job["due"] as? Bool == true {
                guard let id = job["id"] as? String, !running.contains(id) else { continue }
                running.insert(id)
                Bridge.shared.start(run, ["id": id]) { [weak self] result in
                    self?.running.remove(id)
                    let summary = ((try? result.get()) as? [String: Any])?["summary"] as? String ?? "erreur"
                    History.shared.log("Tache automatique \((job["name"] as? String) ?? ""): \(summary)")
                }
            }
        }
    }
}
