import AppKit
import DictationApp
import DictationCore
import DictationEngine
import SwiftUI

/// Development tool, its own executable so none of it ships inside the app. It draws the app's
/// real views into off-screen windows and saves them as PNG (no screen recording needed).
///
///     RenderScreens screens <folder>
///     RenderScreens polish <folder>      (setup window, menu, menu bar icon and messages in every state, see PolishProof)
///     RenderScreens window <folder>      (the window in every state and the redesign's proof sheets, see WindowProof)
///     RenderScreens motion <folder>      (pill-motion.mp4 and pill-motion-old.mp4, needs ffmpeg)
///     RenderScreens pillv4 <folder>      (pill proof sheets and processing.mp4, see PillCompareRenderer; needs ffmpeg)
///     RenderScreens pillv6 <folder>      (bar motion of build-11, build-12 and now, numbers and motion-compare.mp4, see PillMotionRenderer; needs ffmpeg)
///     RenderScreens pillv7 <folder>      (the pill normal and locked, see LockAndLiveTextProof)
///     RenderScreens livetext <folder>    (the live text panel above the pill, see LockAndLiveTextProof)
///     RenderScreens mictest <input name> (start timings of one microphone, see MicCheck)
enum ScreenRenderer {
    @MainActor static func run() {
        let args = CommandLine.arguments
        guard args.count == 3 || (args.count == 4 && args[1] == "mictest") else {
            print("usage: RenderScreens screens|window|polish|motion|pillv4|pillv6|pillv7|livetext <folder>  or  RenderScreens mictest <input name> [<input to switch to>]")
            exit(2)
        }
        let folder = URL(fileURLWithPath: args[2])
        do {
            switch args[1] {
            case "motion": try MotionRenderer.render(to: folder)
            case "pillv4": try PillCompareRenderer.render(to: folder)
            case "pillv6": try PillMotionRenderer.render(to: folder)
            case "pillv7": try LockAndLiveTextProof.pill(to: folder)
            case "livetext": try LockAndLiveTextProof.liveText(to: folder)
            case "window": try WindowProof.render(to: folder)
            case "polish": try PolishProof.render(to: folder)
            case "mictest": MicCheck.run(deviceName: args[2], switchTo: args.count == 4 ? args[3] : nil)
            case "screens":
                NSApplication.shared.setActivationPolicy(.accessory)
                try renderScreens(to: folder)
            default: print("unknown command \(args[1])"); exit(2)
            }
        } catch {
            print("failed: \(error)")
            exit(1)
        }
    }

    @MainActor private static func renderScreens(to folder: URL) throws {
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        // The setup window, the menu, the menu bar icon and the messages.
        _ = try PolishProof.stills(to: folder)

        // The window is always dark, so it is rendered once, in every state.
        _ = try WindowProof.states(to: folder)

        // The pill looks the same in light and dark: solid black and white by design.
        for (name, style) in [("baseline", PillStyle.baseline), ("proposal", PillStyle.proposal)] {
            for (level, heights) in [("silent", [Double](repeating: 2, count: 7)), ("medium", [4, 7, 11, 15, 11, 7, 4]), ("loud", [Double](repeating: 20, count: 7))] {
                try savePill(style: style, heights: heights, to: folder.appendingPathComponent("pill-\(name)-\(level).png"))
            }
        }
    }

    /// A window that may sit outside every screen, so it can render without showing.
    final class OffscreenWindow: NSWindow {
        override func constrainFrameRect(_ frameRect: NSRect, to screen: NSScreen?) -> NSRect { frameRect }
    }

    @MainActor private static func savePill(style: PillStyle, heights: [Double], to url: URL) throws {
        // Some margin around the pill so it reads like the approved stills.
        let margin: CGFloat = 10
        let size = NSSize(width: style.width + 2 * margin, height: style.height + 2 * margin)
        let pill = PillView(style: style)
        pill.apply(heights, scale: 2)
        let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(size.width * 2), pixelsHigh: Int(size.height * 2),
                                   bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB,
                                   bytesPerRow: 0, bitsPerPixel: 0)!
        rep.size = size
        NSGraphicsContext.saveGraphicsState()
        let context = NSGraphicsContext(bitmapImageRep: rep)!
        NSGraphicsContext.current = context
        context.cgContext.translateBy(x: margin, y: margin)
        pill.layer!.render(in: context.cgContext)
        NSGraphicsContext.restoreGraphicsState()
        try rep.representation(using: .png, properties: [:])!.write(to: url)
        print("wrote \(url.lastPathComponent)")
    }
}
