import Foundation
#if canImport(FoundationNetworking)
import FoundationNetworking
#endif
#if canImport(Network)
import Network
#endif

struct PollError: Error, LocalizedError, Sendable {
    let message: String
    var errorDescription: String? { message }
}

public actor LLMClient {
    private let session: URLSession

    init() {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.timeoutIntervalForRequest = 3
        configuration.timeoutIntervalForResource = 5
        self.session = URLSession(configuration: configuration)
    }

    func poll(_ machine: Machine) async -> Result<[LLMModel], PollError> {
        guard let endpoint = machine.endpoint else { return .failure(PollError(message: "Invalid address")) }
        do {
            let models: [LLMModel]
            switch machine.serverKind {
            case .ollama: models = try await ollamaModels(endpoint)
            case .openAICompatible: models = try await openAIModels(endpoint)
            case .lmStudio: models = try await lmStudioModels(endpoint)
            }
            return .success(models)
        } catch {
            return .failure(PollError(message: error.localizedDescription))
        }
    }

    private func data(from url: URL) async throws -> Data {
        let (data, response) = try await session.data(from: url)
        guard let http = response as? HTTPURLResponse, 200..<300 ~= http.statusCode else { throw URLError(.badServerResponse) }
        return data
    }

    private func ollamaModels(_ endpoint: URL) async throws -> [LLMModel] {
        struct Response: Decodable { let models: [Item] }
        struct Item: Decodable { let name: String; let size: Int64?; let modified_at: Date? }
        let response = try JSONDecoder.ollama.decode(Response.self, from: try await data(from: endpoint.appending(path: "api/tags")))
        return response.models.map { LLMModel(name: $0.name, sizeBytes: $0.size, modifiedAt: $0.modified_at) }.sorted { $0.name < $1.name }
    }

    private func openAIModels(_ endpoint: URL) async throws -> [LLMModel] {
        let responseData = try await data(from: endpoint.appending(path: "v1/models"))
        let models = try Self.decodeOpenAICompatibleModels(from: responseData)
        // llama.cpp publishes the API alias in /v1/models but the loaded GGUF
        // filename in /props. Other OpenAI-compatible servers may omit /props.
        guard let propsData = try? await data(from: endpoint.appending(path: "props")) else { return models }
        return Self.modelsWithLoadedGGUFNames(models, propsData: propsData)
    }

    /// Supports the standard OpenAI `data` shape and the `models` shape used by llama-server.
    nonisolated static func decodeOpenAICompatibleModels(from data: Data) throws -> [LLMModel] {
        struct Response: Decodable { let data: [Item]?; let models: [Item]? }
        struct Item: Decodable { let id: String?; let name: String?; let model: String? }
        let response = try JSONDecoder().decode(Response.self, from: data)
        let items = response.data ?? response.models ?? []
        return items.compactMap { item in
            guard let name = item.id ?? item.name ?? item.model else { return nil }
            return LLMModel(name: name)
        }.sorted { $0.name < $1.name }
    }

    nonisolated static func modelsWithLoadedGGUFNames(_ models: [LLMModel], propsData: Data) -> [LLMModel] {
        struct Properties: Decodable {
            let model_alias: String?
            let model_path: String?
        }
        guard let properties = try? JSONDecoder().decode(Properties.self, from: propsData),
              let alias = properties.model_alias, !alias.isEmpty,
              let path = properties.model_path, !path.isEmpty else { return models }

        let filename = URL(fileURLWithPath: path).lastPathComponent
        guard filename.lowercased().hasSuffix(".gguf") else { return models }
        var modelName = String(filename.dropLast(5))
        if let shardSuffix = modelName.range(of: "-[0-9]{5}-of-[0-9]{5}$", options: .regularExpression) {
            modelName.removeSubrange(shardSuffix)
        }
        guard !modelName.isEmpty, modelName != alias else { return models }

        return models.map { model in
            guard model.name == alias else { return model }
            var identified = model
            identified.name = modelName
            identified.apiAlias = alias
            return identified
        }
    }

    private func lmStudioModels(_ endpoint: URL) async throws -> [LLMModel] {
        struct Response: Decodable { let data: [Item] }
        struct Item: Decodable { let id: String; let max_context_length: Int? }
        let response = try JSONDecoder().decode(Response.self, from: try await data(from: endpoint.appending(path: "api/v0/models")))
        return response.data.map { LLMModel(name: $0.id, contextLength: $0.max_context_length) }.sorted { $0.name < $1.name }
    }
}

extension JSONDecoder {
    static let ollama: JSONDecoder = {
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .iso8601
        return decoder
    }()
}

/// Finds responding services on the local /24 network. It only probes the configured service ports.
public actor LANScanner {
    private let client = LLMClient()

    /// Fingerprint a single endpoint: try each server kind in order, return the first
    /// responder, or nil if nothing answers.
    static func probe(address: String, port: Int, client: LLMClient = LLMClient()) async -> Machine? {
        for kind in [ServerKind.ollama, .openAICompatible, .lmStudio] {
            let machine = Machine(displayName: address, address: address, port: port, serverKind: kind)
            if case .success(let models) = await client.poll(machine) {
                return Machine(displayName: Machine.knownName(for: address) ?? address, address: address, port: port, serverKind: kind, models: models, isOnline: true, lastSeen: .now)
            }
        }
        return nil
    }

    func discover(ports: [Int]) async -> [Machine] {
        let subnets = Self.localIPv4Subnets()
        var candidatePairs = subnets.flatMap { subnet in (1...254).flatMap { host in ports.map { ("\(subnet).\(host)", $0) } } }
        // Loopback-only servers (e.g. a local llama-server/vllm bound to 127.0.0.1) are real endpoints too.
        candidatePairs += ports.map { ("127.0.0.1", $0) }
        var seen = Set<String>()
        var candidates: [(String, Int)] = []
        for pair in candidatePairs where seen.insert("\(pair.0):\(pair.1)").inserted { candidates.append(pair) }
        return await withTaskGroup(of: Machine?.self, returning: [Machine].self) { group in
            for (address, port) in candidates {
                group.addTask {
                    for kind in [ServerKind.ollama, .openAICompatible, .lmStudio] {
                        let machine = Machine(displayName: address, address: address, port: port, serverKind: kind)
                        if case .success(let models) = await self.client.poll(machine) {
                            return Machine(displayName: Machine.knownName(for: address) ?? address, address: address, port: port, serverKind: kind, models: models, isOnline: true, lastSeen: .now)
                        }
                    }
                    return nil
                }
            }
            var found: [Machine] = []
            for await machine in group { if let machine { found.append(machine) } }
            return found
        }
    }

    public nonisolated static func localIPv4Subnet() -> String? { localIPv4Subnets().first }

    public nonisolated static func localIPv4Subnets() -> [String] {
        var addresses: [String] = []
        var interfaces: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&interfaces) == 0, let first = interfaces else { return [] }
        defer { freeifaddrs(interfaces) }
        for pointer in sequence(first: first, next: { $0.pointee.ifa_next }) {
            guard pointer.pointee.ifa_addr.pointee.sa_family == UInt8(AF_INET) else { continue }
            var hostname = [CChar](repeating: 0, count: Int(NI_MAXHOST))
            var address = pointer.pointee.ifa_addr.pointee
            let length = withUnsafeBytes(of: &address) { raw in
                (raw.load(as: sa_family_t.self) == sa_family_t(AF_INET6)) ? socklen_t(MemoryLayout<sockaddr_in6>.size) : socklen_t(MemoryLayout<sockaddr_in>.size)
            }
            if getnameinfo(pointer.pointee.ifa_addr, length, &hostname, socklen_t(hostname.count), nil, 0, NI_NUMERICHOST) == 0 {
                addresses.append(String(decoding: hostname.prefix { $0 != 0 }.map { UInt8(bitPattern: $0) }, as: UTF8.self))
            }
        }
        let subnets = Set(addresses
            .filter { !$0.hasPrefix("127.") && $0.split(separator: ".").count == 4 }
            .map { $0.split(separator: ".").prefix(3).joined(separator: ".") })
        return Array(subnets).sorted()
    }
}
