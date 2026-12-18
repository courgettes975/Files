import SwiftUI

/// Bulk rename with live preview (Nexus.Operations.Rename).
struct RenameTool: View {
    @Environment(WindowModel.self) private var window
    let tab: TabModel
    @State private var pattern = "{name}"
    @State private var find = ""
    @State private var replace = ""
    @State private var regex = false
    @State private var matchCase = false
    @State private var caseMode = "Keep"
    @State private var lowerExtension = false
    @State private var counterStart = 1
    @State private var counterStep = 1
    @State private var preview: [[String: Any]] = []
    @State private var lastSteps: [[String: Any]] = []
    @State private var message = ""

    private var paths: [String] {
        let picked = tab.toolInput.map(\.path)
        if !picked.isEmpty { return picked }
        let urls = (try? FileManager.default.contentsOfDirectory(at: tab.toolFolder, includingPropertiesForKeys: nil, options: [.skipsHiddenFiles])) ?? []
        return urls.map(\.path).sorted { $0.localizedStandardCompare($1) == .orderedAscending }
    }

    var body: some View {
        VStack(spacing: 0) {
            ToolHeader(tool: .rename) {
                Text(tab.toolInput.isEmpty ? "Tout le dossier \(tab.toolFolder.lastPathComponent)" : "\(tab.toolInput.count) element(s) selectionne(s)")
                    .foregroundStyle(.secondary)
            }
            Form {
                TextField("Modele", text: $pattern, prompt: Text("{name} {n:3} {date:yyyyMMdd} {exif} {parent}"))
                HStack {
                    TextField("Chercher", text: $find)
                    TextField("Remplacer par", text: $replace)
                    Toggle("Regex", isOn: $regex)
                    Toggle("Respecter la casse", isOn: $matchCase)
                }
                HStack {
                    Picker("Casse", selection: $caseMode) {
                        Text("Inchangee").tag("Keep")
                        Text("minuscules").tag("Lower")
                        Text("MAJUSCULES").tag("Upper")
                        Text("Chaque Mot").tag("Title")
                        Text("Premiere lettre").tag("Sentence")
                    }
                    .frame(width: 260)
                    Toggle("Extension en minuscules", isOn: $lowerExtension)
                    Stepper("Compteur : debut \(counterStart)", value: $counterStart, in: 0...100000)
                    Stepper("pas \(counterStep)", value: $counterStep, in: 1...1000)
                }
            }
            .padding(.horizontal, 14)
            .onChange(of: signature) { plan() }
            Divider().padding(.top, 8)
            Table(preview.indices.map { IndexedRow(index: $0) }) {
                TableColumn("Nom actuel") { row in Text((preview[row.index]["oldPath"] as? String).map { ($0 as NSString).lastPathComponent } ?? "") }
                TableColumn("Nouveau nom") { row in Text(preview[row.index]["newName"] as? String ?? "").bold() }
                TableColumn("Etat") { row in
                    let status = preview[row.index]["status"] as? String ?? ""
                    Text(label(status)).foregroundStyle(status == "Ready" ? .green : status == "Unchanged" ? .secondary : Color.red)
                }
                .width(140)
            }
            HStack {
                Text(message).foregroundStyle(.secondary)
                Spacer()
                Button("Annuler le dernier renommage") { undo() }.disabled(lastSteps.isEmpty)
                Button("Renommer \(readyCount) element(s)") { apply() }
                    .keyboardShortcut(.defaultAction)
                    .disabled(readyCount == 0)
            }
            .padding(14)
        }
        .onAppear(perform: plan)
        .onChange(of: tab.toolInput) { plan() }
    }

    struct IndexedRow: Identifiable { let index: Int; var id: Int { index } }

    private var signature: String {
        [pattern, find, replace, "\(regex)", "\(matchCase)", caseMode, "\(lowerExtension)", "\(counterStart)", "\(counterStep)"].joined(separator: "|")
    }

    private var readyCount: Int { preview.filter { $0["status"] as? String == "Ready" }.count }

    private var options: [String: Any] {
        ["paths": paths, "pattern": pattern, "find": find, "replace": replace, "regex": regex, "matchCase": matchCase,
         "case": caseMode, "lowerExtension": lowerExtension, "counterStart": counterStart, "counterStep": counterStep]
    }

    private func label(_ status: String) -> String {
        switch status {
        case "Ready": "Pret"
        case "Unchanged": "Inchange"
        case "Invalid": "Nom invalide"
        case "Duplicate": "Nom en double"
        case "Exists": "Existe deja"
        default: status
        }
    }

    private func plan() {
        do {
            preview = try Bridge.shared.call("rename.plan", options) as? [[String: Any]] ?? []
            message = ""
        } catch {
            preview = []
            message = error.localizedDescription
        }
    }

    private func apply() {
        do {
            lastSteps = try Bridge.shared.call("rename.apply", options) as? [[String: Any]] ?? []
            message = "\(lastSteps.count) element(s) renomme(s)."
            History.shared.log("Renommage en lot : \(lastSteps.count) element(s)")
            for step in lastSteps {
                if let from = step["from"] as? String, let to = step["to"] as? String {
                    _ = try? Bridge.shared.call("notes.move", ["from": from, "to": to])
                }
            }
            tab.toolInput = lastSteps.compactMap { ($0["to"] as? String).map(URL.init(fileURLWithPath:)) }
            plan()
        } catch { message = error.localizedDescription }
    }

    private func undo() {
        do {
            let undone = try Bridge.shared.call("rename.undo", ["steps": lastSteps]) as? [[String: Any]] ?? []
            message = "\(undone.count) renommage(s) annule(s)."
            tab.toolInput = undone.compactMap { ($0["to"] as? String).map(URL.init(fileURLWithPath:)) }
            lastSteps = []
            plan()
        } catch { message = error.localizedDescription }
    }
}
