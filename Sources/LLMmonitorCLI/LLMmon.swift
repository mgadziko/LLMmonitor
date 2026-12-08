import Foundation
import LLMmonitorCore

// llmmon — LLMmonitor headless client (Linux port, Phase 1).
// Usage: llmmon [scan] [--live] [--interval N] [--ports p1,p2,...] [--one-shot]

struct CLIOptions {
    var live = false
    var interval = 15.0
    var ports = [11434, 11435, 1234, 8080]
}

func parseOptions(_ args: [String]) -> CLIOptions {
    var options = CLIOptions()
    var index = args.startIndex
    while index < args.endIndex {
        switch args[index] {
        case "--live": options.live = true
        case "--interval":
            index = args.index(after: index)
            if index < args.endIndex, let value = Double(args[index]) { options.interval = max(2, value) }
        case "--ports":
            index = args.index(after: index)
            if index < args.endIndex {
                options.ports = args[index].split(separator: ",").compactMap { Int($0) }
            }
        case "scan", "one-shot", "--one-shot": break  // default mode
        default:
            FileHandle.standardError.write(Data("llmmon: unknown argument \(args[index])\n".utf8))
        }
        index = args.index(after: index)
    }
    return options
}

@main
struct LLMmon {
    static func main() async {
        let options = parseOptions(Array(CommandLine.arguments.dropFirst()))
        if options.live { await runLive(ports: options.ports, interval: options.interval) }
        else { await runOneShot(ports: options.ports) }
    }
}
