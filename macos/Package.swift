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
    dependencies: [
        // Mises à jour automatiques de l'app.
        .package(url: "https://github.com/sparkle-project/Sparkle", from: "2.6.4"),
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
            dependencies: ["ScreenPilotCore", .product(name: "Sparkle", package: "Sparkle")],
            // Sparkle.framework est copié dans Contents/Frameworks du paquet.
            linkerSettings: [.unsafeFlags(["-Xlinker", "-rpath", "-Xlinker", "@executable_path/../Frameworks"])]
        ),
        .testTarget(
            name: "ScreenPilotCoreTests",
            dependencies: ["ScreenPilotCore"]
        ),
    ]
)
