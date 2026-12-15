import AppKit
import DictationCore
import SwiftUI

/// Entry point used by the executable target.
public enum DictationMain {
    @MainActor public static func run() {
        let app = NSApplication.shared
        let delegate = AppDelegate()
        app.delegate = delegate
        // Menu bar only; Info.plist also sets LSUIElement so there is never a Dock icon.
        app.setActivationPolicy(.accessory)
        app.mainMenu = mainMenu()
        withExtendedLifetime(delegate) { app.run() }
    }
}

/// Never visible (the app has no menu bar of its own), but it gives windows the standard key
/// equivalents: Command W, and Cut, Copy, Paste, Undo and Select All in text fields.
///
/// Command Q closes the window in front and leaves dictation running: in an app that lives in
/// the menu bar, people press it to get rid of a window. Quitting is in the menu bar menu.
/// There is no Minimize: with no Dock icon, a minimized window is a lost window.
@MainActor
private func mainMenu() -> NSMenu {
    let main = NSMenu()
    let appItem = NSMenuItem()
    appItem.submenu = NSMenu()
    appItem.submenu?.addItem(withTitle: "Close Window", action: #selector(AppDelegate.closeWindowOrQuit(_:)), keyEquivalent: "q")
    main.addItem(appItem)

    let editItem = NSMenuItem()
    let edit = NSMenu(title: "Edit")
    edit.addItem(withTitle: "Undo", action: Selector(("undo:")), keyEquivalent: "z")
    edit.addItem(withTitle: "Redo", action: Selector(("redo:")), keyEquivalent: "Z")
    edit.addItem(.separator())
    edit.addItem(withTitle: "Cut", action: #selector(NSText.cut(_:)), keyEquivalent: "x")
    edit.addItem(withTitle: "Copy", action: #selector(NSText.copy(_:)), keyEquivalent: "c")
    edit.addItem(withTitle: "Paste", action: #selector(NSText.paste(_:)), keyEquivalent: "v")
    edit.addItem(withTitle: "Select All", action: #selector(NSText.selectAll(_:)), keyEquivalent: "a")
    editItem.submenu = edit
    main.addItem(editItem)

    let windowItem = NSMenuItem()
    let window = NSMenu(title: "Window")
    window.addItem(withTitle: "Close", action: #selector(NSWindow.performClose(_:)), keyEquivalent: "w")
    windowItem.submenu = window
    main.addItem(windowItem)
    return main
}

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, NSWindowDelegate {
    private var model: AppModel!
    private var menu: StatusMenu!
    private var settingsWindow: NSWindow?
    private var setupWindow: NSWindow?
    /// The user closed the setup window; do not push it back until they ask from the menu.
    private var setupDismissed = false
    private var needsSetup = false
    private var setupComplete = false
    /// The setup window on screen was opened by `LaunchSetup`, not asked for by the user, so it
    /// may also close by itself.
    private var setupOpenedByItself = false
    /// Setup was finished in an earlier run (read once at launch, so finishing it in this run
    /// does not turn a first setup's try-it page into a window that closes by itself).
    private var returningUser = false
    private var launchedAt = 0.0
    /// Kept until the launch line is written to the timing log.
    private var launchReport: LaunchReport?
    /// `AppModel.launchReadings` at the first look, when a wrong state would show in them.
    private var launchReadings = ""
    private var terminationSignal: DispatchSourceSignal?

    /// After this the launch line is written even if a step is still not done (a slow model).
    private static let launchReportLimit: TimeInterval = 120

    func applicationDidFinishLaunching(_ notification: Notification) {
        model = AppModel()
        returningUser = model.settings.onboardingDone
        launchedAt = ProcessInfo.processInfo.systemUptime
        model.launchSettling = returningUser
        menu = StatusMenu(model: model, openSettings: { [weak self] in self?.showSettings() },
                          openSetup: { [weak self] in self?.openSetup() },
                          openAbout: { [weak self] in self?.showAbout() })
        model.onStatusChange = { [weak self] in self?.statusChanged() }
        model.onOpenSetup = { [weak self] in self?.openSetup() }
        model.start()
        listenForTerminationSignal()
        launchReport = LaunchReport(first: model.setup, returningUser: returningUser)
        launchReadings = model.launchReadings
        // Quiet start: nothing appears unless something is missing, and for a returning user only
        // once launch has had time to settle (see LaunchSetup).
        applySetupRule(atLaunch: true)
        needsSetup = model.setup.needsWindow
        setupComplete = model.setup.isComplete
        if setupComplete { model.settings.onboardingDone = true }
        if returningUser {
            // The end of the settling period is a change of its own: look again then, even if
            // nothing else changes.
            DispatchQueue.main.asyncAfter(deadline: .now() + LaunchSetup.settlingPeriod + 0.1) { [weak self] in
                guard let self else { return }
                model.launchSettling = false
                menu.refresh()
                applySetupRule(atLaunch: false)
            }
        }
        DispatchQueue.main.asyncAfter(deadline: .now() + Self.launchReportLimit) { [weak self] in self?.writeLaunchReport() }
        if setupComplete { writeLaunchReport() }
    }

    private var secondsSinceLaunch: TimeInterval { ProcessInfo.processInfo.systemUptime - launchedAt }

    private func statusChanged() {
        menu.refresh()
        let setup = model.setup
        launchReport?.update(setup, at: secondsSinceLaunch)
        applySetupRule(atLaunch: false)
        // The window does not close by itself during a first setup: when the last step is done it
        // turns into the place to try a dictation, and the user closes it. It comes to the front
        // for that moment without taking the keyboard, which may be in use in another app.
        if setup.isComplete, !setupComplete { setupWindow?.orderFrontRegardless() }
        needsSetup = setup.needsWindow
        setupComplete = setup.isComplete
        if setup.isComplete {
            model.settings.onboardingDone = true
            writeLaunchReport()
        }
    }

    /// Opens or closes the setup window as `LaunchSetup` decides.
    private func applySetupRule(atLaunch: Bool) {
        let setup = model.setup
        let action = LaunchSetup.action(.init(
            returningUser: returningUser, secondsSinceLaunch: secondsSinceLaunch, setup: setup,
            neededBefore: atLaunch ? false : needsSetup, windowOpen: setupWindow != nil,
            openedByItself: setupOpenedByItself, dismissed: setupDismissed))
        switch action {
        case .none, .wait:
            break
        case .open:
            let missing = setup.steps.filter { !$0.isDone && $0 != .model(.loading) }.map { "\($0.name) \($0.state)" }
            launchReport?.window("opened (\(missing.joined(separator: ", ")))", at: secondsSinceLaunch)
            // Only a first setup takes the keyboard, at launch, as before. A window that opens later
            // by itself must not pull focus out of whatever the user is typing in.
            let wasOpen = setupWindow != nil
            showSetup(activate: atLaunch && !returningUser)
            if !wasOpen { setupOpenedByItself = true }
        case .close:
            launchReport?.window("closed by itself, every step done", at: secondsSinceLaunch)
            setupWindow?.close()
        }
    }

    /// Writes the launch line once: when every step is done, or at `launchReportLimit`.
    private func writeLaunchReport() {
        guard let report = launchReport else { return }
        launchReport = nil
        TimingLog.note(report.line(extra: "at first look: " + launchReadings))
    }

    /// Asked for by the user (menu, a clicked message, opening the app again): always shown.
    private func openSetup() {
        setupDismissed = false
        setupOpenedByItself = false
        showSetup(activate: true)
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        // Opening the app again from Finder goes where the user is needed: setup while something
        // is missing, Settings otherwise.
        if !flag {
            if model.setup.needsWindow { openSetup() } else { showSettings() }
        }
        return true
    }

    /// Command Q with a window in front closes that window; without one it quits.
    @objc func closeWindowOrQuit(_ sender: Any?) {
        if let window = NSApp.keyWindow, window.isVisible, window.styleMask.contains(.closable) {
            window.performClose(sender)
        } else {
            NSApp.terminate(sender)
        }
    }

    /// The standard About panel: icon, version and build, copyright, and the credits the
    /// licences ask for, with the bundled notices one click away.
    private func showAbout() {
        let small = NSFont.systemFont(ofSize: 11)
        let centred = NSMutableParagraphStyle()
        centred.alignment = .center
        let plain: [NSAttributedString.Key: Any] = [.font: small, .foregroundColor: NSColor.secondaryLabelColor, .paragraphStyle: centred]
        let credits = NSMutableAttributedString(string: "Speech by NVIDIA Parakeet (CC BY 4.0) via FluidAudio.", attributes: plain)
        if let notices = Bundle.main.url(forResource: "THIRD-PARTY-NOTICES", withExtension: "md") {
            credits.append(NSAttributedString(string: "\n", attributes: plain))
            var link = plain
            link[.link] = notices
            credits.append(NSAttributedString(string: "Licences", attributes: link))
        }
        NSApp.activate()
        NSApp.orderFrontStandardAboutPanel(options: [.credits: credits])
    }

    /// Lets a dictation in progress finish and paste, and the user's clipboard come back, before
    /// the app goes away.
    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        guard model.hasWorkBeforeQuit else { return .terminateNow }
        Task {
            await model.finishBeforeQuit()
            NSApp.reply(toApplicationShouldTerminate: true)
        }
        return .terminateLater
    }

    func applicationWillTerminate(_ notification: Notification) {
        model.willTerminate()
    }

    /// `make run` and the system ask running apps to quit with SIGTERM. Route it through the normal
    /// quit path so an unfinished dictation is still pasted.
    private func listenForTerminationSignal() {
        signal(SIGTERM, SIG_IGN)
        let source = DispatchSource.makeSignalSource(signal: SIGTERM, queue: .main)
        source.setEventHandler { NSApp.terminate(nil) }
        source.resume()
        terminationSignal = source
    }

    func showSettings(pane: SettingsPane? = nil) {
        // A particular section was asked for: the window is built again on that section.
        if pane != nil, let old = settingsWindow {
            old.close()
            settingsWindow = nil
        }
        if settingsWindow == nil {
            let window = SettingsWindow(rootView: SettingsView(model: model, pane: pane ?? .general))
            // A new name: the frame saved for the old, smaller window must not be restored.
            window.setFrameAutosaveName("Window")
            window.clearInitialFocus()
            window.center()
            settingsWindow = window
        }
        NSApp.activate()
        settingsWindow!.makeKeyAndOrderFront(nil)
    }

    /// Shows the setup window. It only takes focus when the user asked for it or at launch.
    func showSetup(activate: Bool) {
        if setupWindow == nil {
            let view = SetupView(model: model,
                                 openShortcutSettings: { [weak self] in self?.showSettings(pane: .general) },
                                 done: { [weak self] in self?.setupWindow?.close() })
            let window = SetupWindow(rootView: view)
            window.delegate = self
            window.center()
            setupWindow = window
        }
        model.setupWindowVisible = true
        if activate {
            NSApp.activate()
            setupWindow!.makeKeyAndOrderFront(nil)
        } else {
            setupWindow!.orderFrontRegardless()
        }
    }

    func windowWillClose(_ notification: Notification) {
        guard (notification.object as? NSWindow) === setupWindow else { return }
        // Closed by hand while something is still missing: respect that until the menu is used.
        if model.setup.needsWindow { setupDismissed = true }
        model.setupWindowVisible = false
        setupOpenedByItself = false
        setupWindow = nil
    }
}
