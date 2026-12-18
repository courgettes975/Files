import SwiftUI

/// Git for the folder of the tab, with the git command of macOS (Xcode tools).
struct GitTool: View {
    @Environment(WindowModel.self) private var window
    let tab: TabModel
    @State private var root: URL?
    @State private var branch = ""
    @State private var branches: [String] = []
    @State private var changes: [Change] = []
    @State private var log: [String] = []
    @State private var commitMessage = ""
    @State private var output = ""
    @State private var busy = false
    @State private var newBranch: String?
    @State private var cloneURL: String?

    struct Change: Identifiable {
        let code: String
        let path: String
        var id: String { path }
        var staged: Bool { let c = code.first ?? " "; return c != " " && c != "?" }
        var label: String {
            switch code.trimmingCharacters(in: .whitespaces).first {
            case "M": "Modifie"
            case "A": "Ajoute"
            case "D": "Supprime"
            case "R": "Renomme"
            case "?": "Nouveau"
            case "U": "Conflit"
            default: code
            }
        }
    }

    var body: some View {
        VStack(spacing: 0) {
            ToolHeader(tool: .git) {
                if root != nil {
                    Picker("Branche", selection: Binding(get: { branch }, set: { checkout($0) })) {
                        ForEach(branches, id: \.self) { Text($0).tag($0) }
                    }
                    .frame(width: 220)
                    Button("Nouvelle branche") { newBranch = "" }
                    Button("Recuperer (pull)") { git(["pull", "--ff-only"]) }
                    Button("Envoyer (push)") { git(["push"]) }
                    Button("Actualiser") { refresh() }
                } else {
                    Button("Cloner un depot...") { cloneURL = "" }
                    Button("Creer un depot ici") { git(["init"]) }
                }
                if busy { ProgressView().controlSize(.small) }
            }
            Divider()
            if let root {
                HSplitView {
                    VStack(alignment: .leading) {
                        Text("Modifications dans \(root.lastPathComponent)").font(.headline)
                        List(changes) { change in
                            HStack {
                                Toggle("", isOn: Binding(get: { change.staged }, set: { on in
                                    git(on ? ["add", "--", change.path] : ["restore", "--staged", "--", change.path])
                                }))
                                .labelsHidden()
                                Text(change.label).frame(width: 70, alignment: .leading).foregroundStyle(.secondary)
                                Text(change.path).lineLimit(1)
                                Spacer()
                                Button("Afficher") { window.reveal(root.appendingPathComponent(change.path)) }.controlSize(.small)
                            }
                        }
                        HStack {
                            Button("Tout cocher") { git(["add", "-A"]) }
                            TextField("Message du commit", text: $commitMessage).textFieldStyle(.roundedBorder)
                            Button("Commit") { commit() }.disabled(commitMessage.isEmpty || !changes.contains(where: \.staged))
                        }
                    }
                    .padding(10)
                    .frame(minWidth: 420)
                    VStack(alignment: .leading) {
                        Text("Historique").font(.headline)
                        List(log, id: \.self) { Text($0).font(.system(.caption, design: .monospaced)) }
                    }
                    .padding(10)
                    .frame(minWidth: 300)
                }
            } else {
                ContentUnavailableView("\(tab.toolFolder.lastPathComponent) n'est pas dans un depot Git", systemImage: "arrow.triangle.branch",
                                       description: Text("Clonez un depot ou creez-en un dans ce dossier."))
            }
            if !output.isEmpty {
                ScrollView { Text(output).font(.system(.caption, design: .monospaced)).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading) }
                    .frame(maxHeight: 120).padding(10).background(Color.secondary.opacity(0.08))
            }
        }
        .onAppear(perform: refresh)
        .onChange(of: tab.toolFolder) { refresh() }
        .alert("Nouvelle branche", isPresented: Binding(get: { newBranch != nil }, set: { if !$0 { newBranch = nil } })) {
            TextField("Nom", text: Binding(get: { newBranch ?? "" }, set: { newBranch = $0 }))
            Button("Creer") { if let name = newBranch, !name.isEmpty { git(["switch", "-c", name]) } }
            Button("Annuler", role: .cancel) {}
        }
        .alert("Cloner un depot", isPresented: Binding(get: { cloneURL != nil }, set: { if !$0 { cloneURL = nil } })) {
            TextField("Adresse (https://...)", text: Binding(get: { cloneURL ?? "" }, set: { cloneURL = $0 }))
            Button("Cloner") { if let url = cloneURL, !url.isEmpty { git(["clone", url], in: tab.toolFolder) } }
            Button("Annuler", role: .cancel) {}
        }
    }

    nonisolated private func run(_ arguments: [String], in folder: URL) -> (Bool, String) {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/git")
        process.arguments = arguments
        process.currentDirectoryURL = folder
        var environment = ProcessInfo.processInfo.environment
        environment["GIT_TERMINAL_PROMPT"] = "0"
        process.environment = environment
        let pipe = Pipe()
        process.standardOutput = pipe
        process.standardError = pipe
        do { try process.run() } catch { return (false, error.localizedDescription) }
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        return (process.terminationStatus == 0, String(decoding: data, as: UTF8.self))
    }

    private func git(_ arguments: [String], in folder: URL? = nil) {
        let target = folder ?? root ?? tab.toolFolder
        busy = true
        Task {
            let (ok, text) = await Task.detached { run(arguments, in: target) }.value
            output = (ok ? "" : "Erreur : ") + "git \(arguments.joined(separator: " "))\n" + text
            if ok { History.shared.log("git \(arguments.first ?? "")") }
            busy = false
            refresh()
        }
    }

    private func refresh() {
        let folder = tab.toolFolder
        Task {
            let top = await Task.detached { run(["rev-parse", "--show-toplevel"], in: folder) }.value
            guard top.0 else { root = nil; return }
            let repo = URL(fileURLWithPath: top.1.trimmingCharacters(in: .whitespacesAndNewlines))
            root = repo
            let status = await Task.detached { run(["status", "--porcelain=v1", "-uall"], in: repo) }.value.1
            changes = status.split(separator: "\n").compactMap { line in
                guard line.count > 3 else { return nil }
                var path = String(line.dropFirst(3))
                if let arrow = path.range(of: " -> ") { path = String(path[arrow.upperBound...]) }
                return Change(code: String(line.prefix(2)), path: path.trimmingCharacters(in: CharacterSet(charactersIn: "\"")))
            }
            branch = await Task.detached { run(["branch", "--show-current"], in: repo) }.value.1.trimmingCharacters(in: .whitespacesAndNewlines)
            branches = await Task.detached { run(["branch", "--format=%(refname:short)"], in: repo) }.value.1.split(separator: "\n").map(String.init)
            if !branch.isEmpty && !branches.contains(branch) { branches.insert(branch, at: 0) }
            log = await Task.detached { run(["log", "--oneline", "--decorate", "-n", "100"], in: repo) }.value.1.split(separator: "\n").map(String.init)
        }
    }

    private func checkout(_ name: String) {
        guard name != branch else { return }
        git(["switch", name])
    }

    private func commit() {
        git(["commit", "-m", commitMessage])
        commitMessage = ""
    }
}
