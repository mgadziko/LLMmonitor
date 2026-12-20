import Foundation

public struct LLMModel: Codable, Identifiable, Hashable, Sendable {
    public var id: String { name }
    public var name: String
    /// The API identifier when it is an alias for a more specific loaded model.
    var apiAlias: String?
    var sizeBytes: Int64?
    var modifiedAt: Date?
    var contextLength: Int?
}

public enum ServerKind: String, Codable, CaseIterable, Sendable {
    case ollama = "Ollama"
    case openAICompatible = "OpenAI-compatible"
    case lmStudio = "LM Studio"
}

public struct Machine: Codable, Identifiable, Hashable, Sendable {
    public var id: UUID = UUID()
    public var displayName: String
    public var address: String
    public var port: Int
    public var serverKind: ServerKind
    public var models: [LLMModel] = []
    /// A GPU summary obtained by LLMmonitor from a machine's own hardware report.
    public var gpuSummary: String?
    /// The last successful read-only hardware probe, retained for offline machines.
    var hardwareProfile: HardwareProfile?
    public var isOnline = false
    public var lastSeen: Date?
    public var lastError: String?

    public var endpoint: URL? { URL(string: "http://\(address):\(port)") }
    public var statusText: String { isOnline ? "Online" : "Offline" }
    var modelSummary: String { models.isEmpty ? "—" : models.map(\.name).joined(separator: ", ") }
    var gpuDisplay: String { gpuSummary ?? "Unknown" }
    var lastSeenText: String {
        guard let lastSeen else { return "Never" }
        let seconds = Int(Date().timeIntervalSince(lastSeen))
        if seconds < 60 { return "\(seconds)s ago" }
        if seconds < 3600 { return "\(seconds / 60)m ago" }
        if seconds < 86400 { return "\(seconds / 3600)h ago" }
        return "\(seconds / 86400)d ago"
    }
    var lastSeenSortKey: String { lastSeen.map { String(format: "%020.3f", $0.timeIntervalSince1970) } ?? "" }

    /// A zero-padded address gives IPv4 addresses true numerical ordering in a table.
    public var ipSortKey: String {
        let octets = address.split(separator: ".").compactMap { Int($0) }
        guard octets.count == 4 else { return "~\(address)" }
        return octets.map { String(format: "%03d", $0) }.joined(separator: ".")
    }

    public static func knownName(for address: String) -> String? {
        if address == "127.0.0.1" { return Host.current().localizedName ?? "localhost" }
        return [
            "192.168.4.57": "GreenLotus",
            "192.168.4.78": "Hal",
            "192.168.4.54": "Cheyenne",
            "192.168.4.150": "BlackLotus",
            "192.168.4.164": "Organon",
            "192.168.4.121": "Organon",
            "192.168.4.165": "WhiteLotus"
        ][address]
    }

}

public struct HardwareProfile: Codable, Hashable, Sendable {
    /// The command that supplied this profile, not an inferred machine type.
    public var source: String
    public var observedAt: Date
    public var systemModel: String?
    public var chip: String?
    public var memory: String?
    public var driverVersion: String?
    public var gpus: [GPUDetails]

    public var gpuSummary: String {
        var models: [(name: String, count: Int)] = []
        for gpu in gpus {
            if let index = models.firstIndex(where: { $0.name == gpu.name }) {
                models[index].count += 1
            } else {
                models.append((gpu.name, 1))
            }
        }
        return models.map { model in
            let suffix = gpus.first(where: { $0.name == model.name })?.coreCount.map { " — \($0)-core GPU" } ?? ""
            return model.count == 1 ? "\(model.name)\(suffix)" : "\(model.count)× \(model.name)"
        }.joined(separator: " + ")
    }
}

public struct GPUDetails: Codable, Hashable, Sendable, Identifiable {
    public var id: String { "\(name)-\(index)" }
    var index: Int
    var name: String
    var totalMemory: String?
    var usedMemory: String?
    var temperature: String?
    var utilization: String?
    var power: String?
    var coreCount: String?

    var hasLiveTelemetry: Bool {
        temperature != nil || utilization != nil || usedMemory != nil || power != nil
    }
}

extension Machine {
    static let examples: [Machine] = [
        Machine(displayName: "Cheyenne", address: "192.168.1.10", port: 11434, serverKind: .ollama, models: [LLMModel(name: "qwen3-coder:64k")], isOnline: true, lastSeen: .now),
        Machine(displayName: "Hal", address: "192.168.1.11", port: 11434, serverKind: .ollama, models: [LLMModel(name: "gpt-oss:20b")], isOnline: false, lastSeen: .now.addingTimeInterval(-7_200))
    ]
}
