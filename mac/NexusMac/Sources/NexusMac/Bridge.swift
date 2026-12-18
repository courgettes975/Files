import CNexusBridge
import Foundation

/// Swift side of the .NET bridge. Calls take a method name and a JSON object,
/// and answer with the JSON "result" or throw the bridge's error.
final class Bridge: @unchecked Sendable {
    static let shared = Bridge()

    struct BridgeError: LocalizedError {
        let message: String
        var errorDescription: String? { message }
    }

    struct Handlers {
        let progress: (Any) -> Void
        let completion: (Result<Any, Error>) -> Void
    }

    private let lock = NSLock()
    private var handlers: [Int64: Handlers] = [:]

    private init() {
        nexus_set_callback { token, json, final in
            guard let json else { return }
            let text = String(cString: json)
            Bridge.shared.deliver(token: token, text: text, final: final != 0)
        }
    }

    /// Runs a quick call and returns its result.
    func call(_ method: String, _ args: [String: Any] = [:]) throws -> Any {
        let payload = try Self.encode(args)
        guard let raw = nexus_call(method, payload) else { throw BridgeError(message: "No answer from the bridge") }
        defer { nexus_free(raw) }
        return try Self.unwrap(String(cString: raw))
    }

    /// Starts a background job. Progress and the final result arrive on the main queue.
    @discardableResult
    func start(_ method: String, _ args: [String: Any] = [:],
               progress: @escaping (Any) -> Void = { _ in },
               completion: @escaping (Result<Any, Error>) -> Void) -> Int64 {
        let payload = (try? Self.encode(args)) ?? "{}"
        lock.lock()
        let token = nexus_start(method, payload)
        handlers[token] = Handlers(progress: progress, completion: completion)
        lock.unlock()
        return token
    }

    func cancel(_ token: Int64) { nexus_cancel(token) }

    /// Async form of `start`, cancelled with the calling task.
    func run(_ method: String, _ args: [String: Any] = [:], progress: @escaping (Any) -> Void = { _ in }) async throws -> Any {
        var token: Int64 = 0
        return try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { continuation in
                token = start(method, args, progress: progress) { continuation.resume(with: $0) }
            }
        } onCancel: { [token] in
            Bridge.shared.cancel(token)
        }
    }

    private func deliver(token: Int64, text: String, final: Bool) {
        lock.lock()
        let handler = handlers[token]
        if final { handlers[token] = nil }
        lock.unlock()
        guard let handler else { return }
        let object = (try? JSONSerialization.jsonObject(with: Data(text.utf8), options: [.fragmentsAllowed])) ?? [:]
        DispatchQueue.main.async {
            if final {
                handler.completion(Result { try Self.unwrapObject(object) })
            } else {
                handler.progress(object)
            }
        }
    }

    private static func encode(_ args: [String: Any]) throws -> String {
        let data = try JSONSerialization.data(withJSONObject: args)
        return String(decoding: data, as: UTF8.self)
    }

    private static func unwrap(_ text: String) throws -> Any {
        let object = try JSONSerialization.jsonObject(with: Data(text.utf8), options: [.fragmentsAllowed])
        return try unwrapObject(object)
    }

    private static func unwrapObject(_ object: Any) throws -> Any {
        guard let dict = object as? [String: Any] else { throw BridgeError(message: "Invalid answer") }
        if dict["ok"] as? Bool == true { return dict["result"] ?? NSNull() }
        if dict["cancelled"] as? Bool == true { throw CancellationError() }
        throw BridgeError(message: dict["error"] as? String ?? "Unknown error")
    }
}
