import AppKit

/// The app icon shown inside the app. It is the same AppIcon.icns the bundle uses
/// (Resources/Icons, copied in by the Makefile), so the setup window never drifts from the Dock.
enum IconArt {
    static func image(size: CGFloat) -> NSImage {
        let image = AppInfo.resource("AppIcon", "icns").flatMap { NSImage(contentsOf: $0) } ?? NSImage()
        image.size = NSSize(width: size, height: size)
        return image
    }
}
