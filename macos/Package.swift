// swift-tools-version:5.9
import PackageDescription

let package = Package(
    name: "ScreenPilot",
    platforms: [.macOS(.v13)],
    products: [
        .library(name: "ScreenPilotCore", targets: ["ScreenPilotCore"]),
        .executable(name: "screenpilot", targets: ["screenpilot"]),
    ],
    targets: [
        // Déclarations C de l'API privée IOAVService (DDC sur Apple Silicon).
        .target(
            name: "CIOAVService",
            linkerSettings: [.linkedFramework("IOKit"), .linkedFramework("CoreFoundation")]
        ),
        .target(
            name: "ScreenPilotCore",
            dependencies: ["CIOAVService"]
        ),
        .executableTarget(
            name: "screenpilot",
            dependencies: ["ScreenPilotCore"]
        ),
        .testTarget(
            name: "ScreenPilotCoreTests",
            dependencies: ["ScreenPilotCore"]
        ),
    ]
)
