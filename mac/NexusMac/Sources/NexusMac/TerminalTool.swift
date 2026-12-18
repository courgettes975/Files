import SwiftTerm
import SwiftUI

/// Terminal opened in the folder of the tab (SwiftTerm, the user's shell).
struct TerminalTool: View {
    let tab: TabModel

    var body: some View {
        VStack(spacing: 0) {
            ToolHeader(tool: .terminal) {
                Text(tab.toolFolder.path).foregroundStyle(.secondary).lineLimit(1).truncationMode(.head)
                Button("Ouvrir dans Terminal") {
                    if let app = NSWorkspace.shared.urlForApplication(withBundleIdentifier: "com.apple.Terminal") {
                        NSWorkspace.shared.open([tab.toolFolder], withApplicationAt: app, configuration: NSWorkspace.OpenConfiguration())
                    }
                }
            }
            Divider()
            TerminalPane(folder: tab.toolFolder).id(tab.toolFolder)
        }
    }
}

struct TerminalPane: NSViewRepresentable {
    let folder: URL

    func makeNSView(context: Context) -> LocalProcessTerminalView {
        let view = LocalProcessTerminalView(frame: .zero)
        view.font = NSFont.monospacedSystemFont(ofSize: 13, weight: .regular)
        let shell = ProcessInfo.processInfo.environment["SHELL"] ?? "/bin/zsh"
        var environment = Terminal.getEnvironmentVariables(termName: "xterm-256color")
        environment.append("LANG=fr_FR.UTF-8")
        view.startProcess(executable: shell, args: ["-l"], environment: environment, execName: "-" + (shell as NSString).lastPathComponent, currentDirectory: folder.path)
        DispatchQueue.main.async { view.window?.makeFirstResponder(view) }
        return view
    }

    func updateNSView(_ view: LocalProcessTerminalView, context: Context) {}

    static func dismantleNSView(_ view: LocalProcessTerminalView, coordinator: ()) {
        view.terminate()
    }
}
