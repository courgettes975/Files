import SwiftUI

/// Rules on watched folders (Nexus.Automation).
struct AutomationTool: View {
    let tab: TabModel
    @State private var rules: [[String: Any]] = []
    @State private var editing: [String: Any]?
    @State private var events = EventCenter.shared
    @State private var message = ""

    var body: some View {
        VStack(spacing: 0) {
            ToolHeader(tool: .automation) {
                Button("Nouvelle regle") {
                    editing = ["folder": tab.toolFolder.path, "action": "Move", "enabled": true, "patterns": "", "renamePattern": "{date:yyyy-MM-dd} {name}", "dateFormat": "yyyy/MM"]
                }
            }
            Text("Les regles s'appliquent toutes seules aux fichiers qui arrivent dans le dossier surveille, tant que NEXUS est ouvert.")
                .font(.caption).foregroundStyle(.secondary).padding(.horizontal, 14).frame(maxWidth: .infinity, alignment: .leading)
            Divider().padding(.top, 6)
            HSplitView {
                List {
                    ForEach(rules.indices, id: \.self) { index in
                        let rule = rules[index]
                        HStack {
                            Toggle("", isOn: Binding(get: { rule["enabled"] as? Bool ?? true }, set: { on in
                                var updated = rule
                                updated["enabled"] = on
                                save(updated)
                            }))
                            .labelsHidden()
                            VStack(alignment: .leading) {
                                Text((rule["name"] as? String).flatMap { $0.isEmpty ? nil : $0 } ?? "Regle").bold()
                                Text("\(actionText(rule["action"] as? String ?? "")) : \(rule["patterns"] as? String ?? "*") dans \(rule["folder"] as? String ?? "")")
                                    .font(.caption).foregroundStyle(.secondary).lineLimit(2)
                            }
                            Spacer()
                            Button("Appliquer maintenant") { runNow(rule["id"] as? String ?? "") }
                            Button("Modifier") { editing = rule }
                            Button(role: .destructive) {
                                rules = ((try? Bridge.shared.call("auto.remove", ["id": rule["id"] as? String ?? ""])) as? [[String: Any]]) ?? rules
                            } label: { Image(systemName: "trash") }
                        }
                        .padding(.vertical, 3)
                    }
                }
                .frame(minWidth: 460)
                VStack(alignment: .leading) {
                    Text("Journal").font(.headline)
                    List(events.automationLog, id: \.self) { Text($0).font(.caption) }
                }
                .padding(10)
                .frame(minWidth: 260)
            }
            if !message.isEmpty { Text(message).foregroundStyle(.secondary).padding(10).frame(maxWidth: .infinity, alignment: .leading) }
        }
        .onAppear { rules = (try? Bridge.shared.call("auto.rules")) as? [[String: Any]] ?? [] }
        .sheet(isPresented: Binding(get: { editing != nil }, set: { if !$0 { editing = nil } })) {
            if let editing { RuleEditor(rule: editing) { save($0); self.editing = nil } }
        }
    }

    private func save(_ rule: [String: Any]) {
        do { rules = try Bridge.shared.call("auto.save", rule) as? [[String: Any]] ?? rules }
        catch { message = error.localizedDescription }
    }

    private func runNow(_ id: String) {
        Bridge.shared.start("auto.run", ["id": id]) { result in
            message = (try? result.get()).map { "\($0) fichier(s) traite(s)." } ?? "Echec."
        }
    }
}

func actionText(_ action: String) -> String {
    switch action {
    case "Move": "Deplacer"
    case "Copy": "Copier"
    case "Rename": "Renommer"
    case "SortByDate": "Ranger par date"
    case "SortByType": "Ranger par type"
    case "Recycle": "Mettre a la corbeille"
    default: action
    }
}

struct RuleEditor: View {
    @State var rule: [String: Any]
    let save: ([String: Any]) -> Void
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        Form {
            TextField("Nom", text: binding("name", ""))
            FolderField(label: "Dossier surveille", path: binding("folder", ""))
            Toggle("Inclure les sous-dossiers", isOn: binding("subfolders", false))
            TextField("Fichiers (ex. *.pdf;facture*)", text: binding("patterns", ""))
            TextField("Plus anciens que (jours, 0 = tous)", value: binding("olderThanDays", 0), format: .number)
            Picker("Action", selection: binding("action", "Move")) {
                ForEach(["Move", "Copy", "Rename", "SortByDate", "SortByType", "Recycle"], id: \.self) { Text(actionText($0)).tag($0) }
            }
            let action = rule["action"] as? String ?? "Move"
            if ["Move", "Copy", "SortByDate", "SortByType"].contains(action) {
                FolderField(label: "Destination", path: binding("destination", ""))
            }
            if action == "Rename" { TextField("Nouveau nom ({name}, {ext}, {date:yyyy-MM-dd}, {today:yyyy-MM-dd})", text: binding("renamePattern", "")) }
            if action == "SortByDate" { TextField("Sous-dossiers (ex. yyyy/MM)", text: binding("dateFormat", "yyyy/MM")) }
            HStack {
                Spacer()
                Button("Annuler", role: .cancel) { dismiss() }
                Button("Enregistrer") { save(rule) }.keyboardShortcut(.defaultAction).disabled((rule["folder"] as? String ?? "").isEmpty)
            }
        }
        .padding()
        .frame(width: 620)
    }

    private func binding<T>(_ key: String, _ fallback: T) -> Binding<T> {
        Binding(get: { rule[key] as? T ?? fallback }, set: { rule[key] = $0 })
    }
}
