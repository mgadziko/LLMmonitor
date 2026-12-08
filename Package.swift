// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "LLMmonitor",
    platforms: [.macOS(.v14)],
    products: [
        .executable(name: "LLMmonitor", targets: ["LLMmonitor"]),
        .executable(name: "llmmon", targets: ["LLMmonitorCLI"])
    ],
    targets: [
        .executableTarget(name: "LLMmonitor"),
        .target(name: "LLMmonitorCore"),
        .executableTarget(name: "LLMmonitorCLI", dependencies: ["LLMmonitorCore"]),
        .testTarget(name: "LLMmonitorTests", dependencies: ["LLMmonitor"])
    ]
)
