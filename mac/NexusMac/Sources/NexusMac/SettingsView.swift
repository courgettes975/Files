import SwiftUI

/// Preferences window (NEXUS > Reglages, Cmd+,).
struct SettingsView: View {
    @AppStorage("startFolder") private var startFolder = NSHomeDirectory()
    @AppStorage("showHidden") private var showHidden = false
    @AppStorage("foldersFirst") private var foldersFirst = true
    @AppStorage("defaultViewMode") private var defaultViewMode = ViewMode.list.rawValue
    @AppStorage("lanAutoStart") private var lanAutoStart = false
    @AppStorage("lanReceiveClipboard") private var receiveClipboard = false
    @AppStorage("confirmTrash") private var confirmTrash = false
    @State private var language = (UserDefaults.standard.array(forKey: "AppleLanguages") as? [String]).flatMap { list in
        UserDefaults.standard.persistentDomain(forName: Bundle.main.bundleIdentifier ?? "")?["AppleLanguages"] != nil ? list.first : nil
    } ?? ""

    var body: some View {
        TabView {
            Form {
                FolderField(label: "Dossier de depart", path: $startFolder)
                Picker("Affichage par defaut", selection: $defaultViewMode) {
                    ForEach(ViewMode.allCases) { Text($0.label).tag($0.rawValue) }
                }
                Toggle("Afficher les fichiers caches", isOn: $showHidden)
                Toggle("Dossiers en premier", isOn: $foldersFirst)
                Toggle("Demander avant de mettre a la corbeille", isOn: $confirmTrash)
                Picker("Langue", selection: Binding(get: { language }, set: { value in
                    language = value
                    if value.isEmpty { UserDefaults.standard.removeObject(forKey: "AppleLanguages") }
                    else { UserDefaults.standard.set([value], forKey: "AppleLanguages") }
                })) {
                    Text("Celle du systeme").tag("")
                    Text("Francais").tag("fr")
                    Text("English").tag("en")
                }
                Text("Le changement de langue s'applique au prochain lancement.").font(.caption).foregroundStyle(.secondary)
            }
            .padding()
            .tabItem { Label("General", systemImage: "gearshape") }
            Form {
                Toggle("Activer le reseau NEXUS au lancement", isOn: $lanAutoStart)
                Toggle("Recevoir le presse-papiers des appareils associes", isOn: $receiveClipboard)
                Text("Fichiers recus : Telechargements/NEXUS").foregroundStyle(.secondary)
            }
            .padding()
            .tabItem { Label("Reseau", systemImage: "network") }
            VStack(spacing: 10) {
                Image(nsImage: NSApp.applicationIconImage).resizable().frame(width: 96, height: 96)
                Text("NEXUS pour macOS").font(.title2.bold())
                Text("Version \(Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "")")
                Text("Base sur Files (files.community), licences MIT et MPL-2.0. Modules Nexus en .NET \(bridgeVersion).")
                    .font(.caption).foregroundStyle(.secondary).multilineTextAlignment(.center)
            }
            .padding()
            .tabItem { Label("A propos", systemImage: "info.circle") }
        }
        .frame(width: 560, height: 340)
    }

    private var bridgeVersion: String {
        ((try? Bridge.shared.call("version")) as? [String: Any])?["runtime"] as? String ?? "?"
    }
}
