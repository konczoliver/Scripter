// swift-tools-version:6.0
import PackageDescription

let package = Package(
    name: "Scripter",
    platforms: [.macOS("27.0")],
    products: [
        .executable(name: "Scripter", targets: ["Scripter"]),
        .executable(name: "ScripterQuickLook", targets: ["ScripterQuickLook"]),
    ],
    targets: [
        .target(name: "ScripterKit", swiftSettings: [.swiftLanguageMode(.v5)]),
        .executableTarget(name: "Scripter", dependencies: ["ScripterKit"], swiftSettings: [.swiftLanguageMode(.v5)]),
        .executableTarget(name: "ScripterQuickLook", dependencies: ["ScripterKit"], swiftSettings: [.swiftLanguageMode(.v5)]),
        .testTarget(name: "ScripterKitTests", dependencies: ["ScripterKit"], swiftSettings: [.swiftLanguageMode(.v5)]),
    ]
)
