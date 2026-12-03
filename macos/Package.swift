// swift-tools-version:5.9
import PackageDescription

let package = Package(
    name: "ScreenPilot",
    platforms: [.macOS(.v13)],
    products: [
        .library(name: "ScreenPilotCore", targets: ["ScreenPilotCore"]),
        .executable(name: "screenpilot", targets: ["screenpilot"]),
        // « ScreenPilot » et « screenpilot » se confondraient sur un disque insensible à la casse.
        .executable(name: "ScreenPilotApp", targets: ["ScreenPilotApp"]),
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
        .executableTarget(
            name: "ScreenPilotApp",
            dependencies: ["ScreenPilotCore"]
        ),
        .testTarget(
            name: "ScreenPilotCoreTests",
            dependencies: ["ScreenPilotCore"]
        ),
    ]
)
