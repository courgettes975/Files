import AppKit
import Observation
import UserNotifications

/// Receives the bridge events (network, automation) and the questions to ask the user.
@Observable
final class EventCenter {
    static let shared = EventCenter()

    struct Peer: Identifiable, Hashable {
        let id: String
        var name: String
        var machine: String
        var address: String
        var paired: Bool
        var online: Bool
    }

    struct Message: Identifiable {
        let id = UUID()
        let mine: Bool
        let author: String
        let text: String
        let date = Date()
    }

    struct Question: Identifiable {
        let id: String
        let kind: String
        let payload: [String: Any]
    }

    var peers: [Peer] = []
    var messages: [String: [Message]] = [:]
    var unread: [String: Int] = [:]
    var questions: [Question] = []
    var receiving = ""
    var running = false
    var automationLog: [String] = []
    @ObservationIgnored private var started = false

    var receiveClipboard: Bool {
        get { UserDefaults.standard.bool(forKey: "lanReceiveClipboard") }
        set { UserDefaults.standard.set(newValue, forKey: "lanReceiveClipboard") }
    }

    func start() {
        guard !started else { return }
        started = true
        Bridge.shared.start("events", [:], progress: { [weak self] in self?.handle($0) }) { _ in }
        UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound]) { _, _ in }
        _ = try? Bridge.shared.call("auto.start")
        refresh()
        if UserDefaults.standard.bool(forKey: "lanAutoStart") { setRunning(true) }
    }

    func refresh() {
        let status = (try? Bridge.shared.call("net.status")) as? [String: Any] ?? [:]
        running = status["running"] as? Bool ?? false
        updatePeers(status["peers"])
    }

    func setRunning(_ on: Bool) {
        UserDefaults.standard.set(on, forKey: "lanAutoStart")
        Bridge.shared.start(on ? "net.start" : "net.stop") { [weak self] result in
            if case .failure(let error) = result { self?.notify("Reseau NEXUS", error.localizedDescription) }
            self?.refresh()
        }
    }

    func answer(_ question: Question, _ value: String?) {
        var args: [String: Any] = ["question": question.id]
        if let value { args["answer"] = value }
        _ = try? Bridge.shared.call("answer", args)
        questions.removeAll { $0.id == question.id }
    }

    func send(_ text: String, to peer: Peer) {
        Bridge.shared.start("net.chat", ["peer": peer.id, "text": text]) { [weak self] result in
            switch result {
            case .success: self?.messages[peer.id, default: []].append(Message(mine: true, author: NSFullUserName(), text: text))
            case .failure(let error): self?.messages[peer.id, default: []].append(Message(mine: true, author: "Erreur", text: error.localizedDescription))
            }
        }
    }

    private func updatePeers(_ object: Any?) {
        guard let list = object as? [[String: Any]] else { return }
        peers = list.map {
            Peer(id: $0["id"] as? String ?? "", name: $0["name"] as? String ?? "", machine: $0["machine"] as? String ?? "",
                 address: $0["address"] as? String ?? "", paired: $0["paired"] as? Bool ?? false, online: $0["online"] as? Bool ?? false)
        }
        .sorted { ($0.online ? 0 : 1, $0.name) < ($1.online ? 0 : 1, $1.name) }
    }

    private func handle(_ object: Any) {
        guard let event = object as? [String: Any], let type = event["event"] as? String else { return }
        if let question = event["question"] as? String {
            questions.append(Question(id: question, kind: type, payload: event))
            NSApp.requestUserAttention(.criticalRequest)
            return
        }
        switch type {
        case "peers":
            updatePeers(event["peers"])
        case "chat":
            let peer = event["peer"] as? String ?? ""
            let name = event["name"] as? String ?? ""
            messages[peer, default: []].append(Message(mine: false, author: name, text: event["text"] as? String ?? ""))
            unread[peer, default: 0] += 1
            notify("\(name) (\(event["machine"] as? String ?? ""))", event["text"] as? String ?? "")
        case "clipboard":
            guard receiveClipboard else { return }
            let board = NSPasteboard.general
            board.clearContents()
            if let text = event["text"] as? String { board.setString(text, forType: .string) }
            if let image = event["image"] as? String, let data = Data(base64Encoded: image) { board.setData(data, forType: .png) }
            notify("Presse-papiers recu", "De \(event["name"] as? String ?? "")")
        case "receiving":
            let done = (event["done"] as? NSNumber)?.int64Value ?? 0
            let total = (event["total"] as? NSNumber)?.int64Value ?? 0
            receiving = total > 0 && done < total ? "Reception de \(event["file"] as? String ?? "") (\(done * 100 / total) %)" : ""
        case "received":
            receiving = ""
            if event["status"] as? String == "Completed" {
                notify("Fichiers recus", "\(event["count"] as? Int ?? 0) fichier(s) dans \(event["folder"] as? String ?? "")")
            } else if let error = event["error"] as? String {
                notify("Transfert echoue", error)
            }
        case "automation":
            let line = "\(event["rule"] as? String ?? "") : \(event["action"] as? String ?? "") \((event["source"] as? String).map { ($0 as NSString).lastPathComponent } ?? "")" + ((event["error"] as? String).map { " (erreur : \($0))" } ?? "")
            automationLog.insert(line, at: 0)
            History.shared.log("Automatisation : " + line)
        default:
            break
        }
    }

    func notify(_ title: String, _ body: String) {
        let content = UNMutableNotificationContent()
        content.title = title
        content.body = body
        UNUserNotificationCenter.current().add(UNNotificationRequest(identifier: UUID().uuidString, content: content, trigger: nil))
    }
}
