// swift-tools-version:6.0
// NEXUS for macOS: SwiftUI app. Build it with mac/build.sh, which also builds the .NET bridge.
import PackageDescription

let bridgeDir = Context.packageDirectory + "/../build/bridge"

let package = Package(
    name: "NexusMac",
    platforms: [.macOS(.v14)],
    targets: [
        .target(name: "CNexusBridge", path: "Sources/CNexusBridge"),
        .executableTarget(
            name: "NexusMac",
            dependencies: ["CNexusBridge"],
            path: "Sources/NexusMac",
            swiftSettings: [.swiftLanguageMode(.v5)],
            linkerSettings: [
                .unsafeFlags([
                    "-Xlinker", bridgeDir + "/NexusBridge.dylib",
                    "-Xlinker", "-rpath", "-Xlinker", "@executable_path/../Frameworks",
                ]),
                .linkedFramework("Quartz"),
            ]
        ),
    ]
)
