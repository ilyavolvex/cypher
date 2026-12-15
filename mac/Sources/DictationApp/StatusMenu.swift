import AppKit

/// The menu bar item: the Cypher glyph and a short menu.
///
/// Top to bottom: what the app is doing (a label, never a button), the way into setup while
/// something is missing, the last dictation, then Settings, About and Quit.
@MainActor
final class StatusMenu: NSObject, NSMenuDelegate {
    private let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
    private let statusItem = NSMenuItem(title: "", action: nil, keyEquivalent: "")
    private let setupItem = NSMenuItem(title: "Finish Setup…", action: #selector(setupChosen), keyEquivalent: "")
    private let copyItem = NSMenuItem(title: "Copy Last Dictation", action: #selector(copyChosen), keyEquivalent: "")
    private let model: AppModel
    private let openSettings: () -> Void
    private let openSetup: () -> Void
    private let openAbout: () -> Void
    /// The glyph is only rebuilt when the state it shows changes.
    private var showsAttention: Bool?

    init(model: AppModel, openSettings: @escaping () -> Void, openSetup: @escaping () -> Void, openAbout: @escaping () -> Void) {
        self.model = model
        self.openSettings = openSettings
        self.openSetup = openSetup
        self.openAbout = openAbout
        super.init()

        let menu = NSMenu()
        menu.delegate = self
        menu.autoenablesItems = false
        statusItem.isEnabled = false
        menu.addItem(statusItem)
        for entry in [setupItem, copyItem] {
            entry.target = self
            menu.addItem(entry)
        }
        menu.addItem(.separator())
        let settings = NSMenuItem(title: "Settings…", action: #selector(settingsChosen), keyEquivalent: ",")
        settings.target = self
        menu.addItem(settings)
        let about = NSMenuItem(title: "About \(AppInfo.name)", action: #selector(aboutChosen), keyEquivalent: "")
        about.target = self
        menu.addItem(about)
        menu.addItem(.separator())
        let quit = NSMenuItem(title: "Quit \(AppInfo.name)", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        menu.addItem(quit)
        item.menu = menu
        refresh()
    }

    func refresh() {
        statusItem.title = model.statusLine
        let setup = model.setup
        setupItem.isHidden = !setup.needsWindow
        copyItem.isEnabled = model.lastDictation != nil

        // The glyph dims and gains a dot while the app waits for the user (a permission, the
        // Globe key, a failed download), so a problem is visible without opening the menu.
        // Not while a returning user's launch settles: a state that resolves by itself in the
        // first seconds after login must not flash the icon.
        let attention = setup.needsAttention && !model.launchSettling
        if attention != showsAttention {
            showsAttention = attention
            item.button?.image = Glyph.menuBar(attention: attention)
            item.button?.setAccessibilityLabel(attention ? "\(AppInfo.name), needs attention" : AppInfo.name)
        }
    }

    func menuWillOpen(_ menu: NSMenu) { refresh() }

    @objc private func settingsChosen() { openSettings() }
    @objc private func setupChosen() { openSetup() }
    @objc private func aboutChosen() { openAbout() }
    @objc private func copyChosen() { model.copyLastDictation() }
}

/// The menu bar mark: finished 18 px and 36 px art from Resources/Icons.
package enum Glyph {
    /// One 18 pt image holding both pixel sizes, so a Retina menu bar picks the sharp one.
    /// Template, so macOS tints it for light, dark and highlighted menu bars.
    ///
    /// `attention`: the mark at 45% with a solid dot at the bottom right. Still a template (only
    /// the alpha channel counts), so it follows the menu bar's colour like the normal one.
    package static func menuBar(attention: Bool = false) -> NSImage {
        let size = NSSize(width: 18, height: 18)
        let mark = NSImage(size: size)
        for name in ["CypherMenuBarTemplate", "CypherMenuBarTemplate@2x"] {
            guard let url = AppInfo.resource(name, "png"), let rep = NSImageRep(contentsOf: url) else { continue }
            rep.size = size // points, whatever the pixel count
            mark.addRepresentation(rep)
        }
        guard attention else {
            mark.isTemplate = true
            return mark
        }
        // Drawn on demand, so each display scale gets the matching pixels of the mark.
        let image = NSImage(size: size, flipped: false) { rect in
            mark.draw(in: rect, from: .zero, operation: .sourceOver, fraction: 0.45)
            guard let context = NSGraphicsContext.current?.cgContext else { return true }
            let dot = CGRect(x: 12.5, y: 0.5, width: 5, height: 5)
            // A clear ring keeps the dot apart from the mark's lower segment.
            context.setBlendMode(.clear)
            context.fillEllipse(in: dot.insetBy(dx: -1.5, dy: -1.5))
            context.setBlendMode(.normal)
            context.setFillColor(.black)
            context.fillEllipse(in: dot)
            return true
        }
        image.isTemplate = true
        return image
    }
}
