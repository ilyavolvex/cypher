// swift-tools-version: 6.2
import PackageDescription

let package = Package(
    name: "Dictation",
    platforms: [.macOS(.v15)],
    products: [
        .executable(name: "Dictation", targets: ["Dictation"]),
    ],
    dependencies: [
        // Speech engine, pinned to one release so a build never picks up new code unseen.
        // No traits: only ASR is needed, so TTS, diarization and the
        // text-normalization binary stay out of the app.
        .package(url: "https://github.com/FluidInference/FluidAudio.git", exact: "0.18.5", traits: []),
    ],
    targets: [
        // Pure logic with no UI or engine: dictionary, stores, level meter, hotkey timing.
        .target(name: "DictationCore"),
        // The speech engine wrapper: model download, warm load, transcription, word boosting.
        .target(
            name: "DictationEngine",
            dependencies: ["DictationCore", .product(name: "FluidAudio", package: "FluidAudio")]
        ),
        // Everything the app shows and does.
        .target(
            name: "DictationApp",
            dependencies: ["DictationCore", "DictationEngine"]
        ),
        .executableTarget(name: "Dictation", dependencies: ["DictationApp"]),
        // Development tool: renders the real views to PNG files without a screen. Its own
        // executable, so none of its code ends up in the app; it reaches the app's views
        // through `package` access.
        .executableTarget(name: "RenderScreens", dependencies: ["DictationApp", "DictationCore", "DictationEngine"]),
        .testTarget(name: "DictationCoreTests", dependencies: ["DictationCore"]),
        .testTarget(name: "DictationAppTests", dependencies: ["DictationApp"]),
        .testTarget(name: "EngineTests", dependencies: ["DictationEngine", "DictationCore"]),
    ]
)
