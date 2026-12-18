// swift-tools-version:6.0
// NEXUS for macOS: SwiftUI app. Build it with mac/build.sh, which also builds the .NET bridge.
import PackageDescription

let bridgeDir = Context.packageDirectory + "/../build/bridge"

let package = Package(
    name: "NexusMac",
    platforms: [.macOS(.v14)],
    dependencies: [
        // Terminal emulator (MIT), replaces ConPTY of the Windows version.
        .package(url: "https://github.com/migueldeicaza/SwiftTerm", from: "1.2.0"),
    ],
    targets: [
        .target(name: "CNexusBridge", path: "Sources/CNexusBridge"),
        .executableTarget(
            name: "NexusMac",
            dependencies: ["CNexusBridge", .product(name: "SwiftTerm", package: "SwiftTerm")],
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
