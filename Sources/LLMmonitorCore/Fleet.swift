import Foundation
#if canImport(FoundationNetworking)
import FoundationNetworking
#endif

/// A headless machine library over the discovered LLM fleet: persists the same
/// `machines.json` record the macOS app uses, minus any AppKit dependency.
public actor FleetStore {
    private(set) var machines: [Machine] = []
    let scanPorts: [Int]
    private let client = LLMClient()
    private let scanner = LANScanner()
    private let fileURL: URL

    public init(fileURL: URL? = nil, scanPorts: [Int] = [11434, 11435, 1234, 8080]) {
        self.scanPorts = scanPorts
        let url: URL
        if let fileURL { url = fileURL }
        else {
            let home = FileManager.default.homeDirectoryForCurrentUser
            let directory = home.appending(path: ".local/share/llmmon")
            try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
            url = directory.appending(path: "machines.json")
        }
        self.fileURL = url
    }

    /// Actor init cannot call load(); callers start with ensureLoaded().
    func ensureLoaded() {
        guard !didLoad else { return }
        didLoad = true
        load()
    }
    private var didLoad = false

    func scanLAN() async {
        ensureLoaded()
        let discovered = await scanner.discover(ports: scanPorts)
        for machine in discovered {
            if let index = machines.firstIndex(where: { $0.address == machine.address && $0.port == machine.port }) {
                machines[index].displayName = machines[index].displayName == machines[index].address ? machine.displayName : machines[index].displayName
                machines[index].serverKind = machine.serverKind
                machines[index].models = machine.models
                machines[index].isOnline = true
                machines[index].lastSeen = .now
                machines[index].lastError = nil
            } else {
                machines.append(machine)
            }
        }
        // Mirror the app: discovery reports responders only, so recheck
        // remembered endpoints to avoid stale "online" flags.
        await refreshKnownMachinesLocked()
        save()
    }

    func refreshAll() async {
        ensureLoaded()
        await refreshKnownMachinesLocked()
        save()
    }

    private func refreshKnownMachinesLocked() async {
        for index in machines.indices {
            if Task.isCancelled { break }
            let original = machines[index]
            switch await client.poll(original) {
            case .success(let models):
                machines[index].models = models
                machines[index].isOnline = true
                machines[index].lastSeen = .now
                machines[index].lastError = nil
            case .failure(let error):
                // The stored server kind may be stale or wrong (e.g. an OpenAI server
                // first answered on a port probed as Ollama). Re-fingerprint before
                // declaring the endpoint dead.
                if var refingerprinted = await LANScanner.probe(address: original.address, port: original.port) {
                    refingerprinted.displayName = original.displayName
                    machines[index] = refingerprinted
                } else {
                    machines[index].isOnline = false
                    machines[index].lastError = error.message
                }
            }
        }
    }

    /// Snapshot under lock so renderers never race a refresh.
    func snapshot() -> [Machine] { machines }

    private func load() {
        guard let data = try? Data(contentsOf: fileURL), let saved = try? JSONDecoder().decode([Machine].self, from: data) else { return }
        machines = saved.map {
            var machine = $0
            if machine.displayName == machine.address, let knownName = Machine.knownName(for: machine.address) {
                machine.displayName = knownName
            }
            machine.isOnline = false
            return machine
        }
    }

    private func save() {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        if let data = try? encoder.encode(machines) { try? data.write(to: fileURL, options: .atomic) }
    }
}

/// One-shot fleet snapshot: scan, print, exit (cron/CI friendly).
public func runOneShot(ports: [Int]) async {
    let store = FleetStore(scanPorts: ports)
    await store.scanLAN()
    print(TableView.render(await store.snapshot()))
}

/// Live dashboard: redraw the table on a fixed interval until Ctrl-C.
public func runLive(ports: [Int], interval: Double) async {
    let store = FleetStore(scanPorts: ports)
    while !Task.isCancelled {
        let start = Date()
        let snap = await store.snapshot()
        if snap.isEmpty { await store.scanLAN() } else { await store.refreshAll() }
        print("\u{001B}c", terminator: "")  // clear screen each frame; harmless in logs  // clear screen (ANSI), no termios needed
        print(TableView.render(await store.snapshot()))
        print("\nllmmon live — refresh every \(Int(interval))s — Ctrl-C to quit")
        let elapsed = Date().timeIntervalSince(start)
        try? await Task.sleep(nanoseconds: UInt64(max(1, interval - elapsed) * 1_000_000_000))
    }
}

/// Fixed-column table, no third-party dependency.
public enum TableView {
    public static func render(_ machines: [Machine]) -> String {
        let sorted = machines.sorted { ($0.ipSortKey, $0.port) < ($1.ipSortKey, $1.port) }
        let header = ["MACHINE", "STATUS", "SERVER", "ENDPOINT", "GPU", "MODELS", "LAST SEEN"]
        var rows: [[String]] = [header]
        for m in sorted {
            rows.append([
                m.displayName,
                m.isOnline ? "online" : "offline",
                m.serverKind.rawValue,
                "\(m.address):\(m.port)",
                m.gpuSummary ?? "—",
                m.models.isEmpty ? "—" : m.models.map(\.name).joined(separator: ", "),
                m.lastSeen.map { relative($0) } ?? "never"
            ])
        }
        let widths = header.indices.map { col in rows.map { $0[col].count }.max() ?? 0 }
        return rows.map { row in
            zip(row, widths).map { value, width in value.padding(toLength: width, withPad: " ", startingAt: 0) }
                .joined(separator: "  ")
        }.joined(separator: "\n")
    }

    private static func relative(_ date: Date) -> String {
        let seconds = Int(Date().timeIntervalSince(date))
        if seconds < 60 { return "\(seconds)s ago" }
        if seconds < 3600 { return "\(seconds / 60)m ago" }
        if seconds < 86400 { return "\(seconds / 3600)h ago" }
        return "\(seconds / 86400)d ago"
    }
}
