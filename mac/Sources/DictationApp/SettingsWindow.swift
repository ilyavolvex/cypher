import AppKit
import SwiftUI

/// The app's one window. The frame is drawn by `SettingsView` right up to the window's top edge:
/// there is no toolbar and no visible title, so no section can change the chrome (the old
/// window let SwiftUI add a toolbar for History's search field, which made that section's
/// title bar taller than the others and moved everything below it).
package final class SettingsWindow: NSWindow {
    /// Development renders keep the window outside every screen so it never shows.
    package var staysOffscreen = false

    package convenience init(rootView: SettingsView) {
        self.init(contentRect: NSRect(origin: .zero, size: Grid.defaultSize),
                  // Not miniaturizable: the app has no Dock icon, so a minimized window is a lost window.
                  styleMask: [.titled, .closable, .resizable, .fullSizeContentView],
                  backing: .buffered, defer: true)
        let controller = NSHostingController(rootView: rootView)
        controller.sizingOptions = [] // the window decides its size, the content only has a minimum
        contentViewController = controller
        title = AppInfo.name // for the Window menu and Mission Control; not drawn
        titleVisibility = .hidden
        titlebarAppearsTransparent = true
        // Always dark, like the pill: black and white is the brand, whatever the system is set to.
        appearance = NSAppearance(named: .darkAqua)
        backgroundColor = NSColor(srgbRed: 13.0 / 255, green: 13.0 / 255, blue: 13.0 / 255, alpha: 1)
        contentMinSize = Grid.minimumSize
        setContentSize(Grid.defaultSize)
        isReleasedWhenClosed = false
    }

    /// Opens with nothing focused: no field or list is lit up before the user has touched anything.
    package func clearInitialFocus() {
        DispatchQueue.main.async { [self] in makeFirstResponder(nil) }
    }

    override package func constrainFrameRect(_ frameRect: NSRect, to screen: NSScreen?) -> NSRect {
        staysOffscreen ? frameRect : super.constrainFrameRect(frameRect, to: screen)
    }

    /// Every text field in the window types through this editor. SwiftUI supplies its own editor
    /// class and insists on it, so it is recoloured, not replaced: the caret and the selection
    /// become white and grey where the system would use the user's accent colour.
    override package func fieldEditor(_ createFlag: Bool, for object: Any?) -> NSText? {
        let editor = super.fieldEditor(createFlag, for: object)
        if let view = editor as? NSTextView { FieldInk.apply(to: view) }
        return editor
    }
}

/// The colours of typing in this app: a white caret and a grey selection, never the accent colour.
enum FieldInk {
    @MainActor static func apply(to editor: NSTextView) {
        editor.insertionPointColor = .white
        editor.selectedTextAttributes = [.backgroundColor: NSColor(white: 1, alpha: 0.24), .foregroundColor: NSColor.white]
    }
}
