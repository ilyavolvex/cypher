import AVFoundation
import AppKit
import Carbon.HIToolbox
import DictationCore
import DictationEngine
import Network
import QuartzCore
import ServiceManagement

/// The app's state and the dictation flow: key down records, key up transcribes and pastes.
@MainActor @Observable
package final class AppModel {
    let settings: Settings
    package let history: HistoryStore
    package let dictionary: DictionaryStore

    private(set) var modelPhase: ModelPhase = .idle
    private(set) var microphone: AVAuthorizationStatus
    private(set) var accessibility: Bool
    /// True when Fn is the shortcut and the system also reacts to the Globe key on its own.
    private(set) var globeKeyConflict = false
    private(set) var launchAtLogin: Bool
    private(set) var isRecording = false
    /// The take records hands free after a double-tap, until a tap of the shortcut stops it.
    private(set) var isLocked = false
    /// Whether the keyboard event tap is installed and enabled. Trust alone is not enough: an
    /// outdated permission entry can report trust while the tap still cannot be created.
    private(set) var eventTapWorks = false
    /// When the user first pressed the Accessibility button, to recognise a grant that never arrives.
    private(set) var accessibilityRequestedAt: Date?
    /// Set by the permission timer once that press is `SetupCheck.waitedLongAfter` old. A stored
    /// flag, not a computed age: the setup window only redraws when stored state changes.
    private(set) var accessibilityWaitedLong = false
    /// The Globe key was a setup step in this run, so it stays listed (as done) once settled.
    private(set) var globeKeyWasConflict = false
    /// No network connection, as far as the system knows. Only matters after a failed download.
    private(set) var isOffline = false
    /// Counts dictations that were pasted, so the setup window sees its try-out happen.
    private(set) var completedDictations = 0
    /// The newest pasted dictation as the user reads it (no spaces around it), so the setup
    /// window can tell whether it landed in its own field or somewhere else.
    private(set) var lastPastedText: String?
    /// Dictations recorded but not yet pasted. Quitting waits for these.
    private(set) var pendingDictations = 0
    /// The microphone dictation records from right now, and every input, for General.
    private(set) var microphoneInUse: AudioDevices.Device?
    private(set) var inputDevices: [AudioDevices.Device] = []

    @ObservationIgnored private let live: Bool
    @ObservationIgnored private let transcriber = Transcriber()
    @ObservationIgnored private let recorder = AudioRecorder()
    @ObservationIgnored private let paster = Paster()
    @ObservationIgnored private let pasteMemory = PasteMemory()
    @ObservationIgnored private let sounds: Sounds?
    @ObservationIgnored private let pill = PillPanel()
    @ObservationIgnored private let toast = Toast()
    @ObservationIgnored private let hotkeys: HotkeyMonitor
    @ObservationIgnored private var gesture = TakeGesture()
    /// The live text of the take in progress; only made once the switch has been on for a take.
    @ObservationIgnored private var preview: LivePreview?
    @ObservationIgnored private var gate = StartGate()
    /// What the timing log says about each press of the shortcut (only kept with the log on).
    @ObservationIgnored private var pressNotes = PressNotes()
    /// Numbers each dictation, so a late "audio is flowing" from an earlier one is ignored.
    @ObservationIgnored private var session = 0
    @ObservationIgnored private var keyDownAt = 0.0
    @ObservationIgnored private var announcedAt: Double?
    @ObservationIgnored private var recorderReady = false
    @ObservationIgnored private var pollTimer: Timer?
    @ObservationIgnored private var boostTask: Task<Void, Never>?
    /// The language of the last dictation with text, for the tie break on very short takes.
    @ObservationIgnored private var lastLanguage: (language: DictationLanguage, at: Date)?
    /// Called whenever something shown in the menu bar menu changes.
    @ObservationIgnored var onStatusChange: (() -> Void)?
    /// Opens the setup window; messages that name a problem setup can fix call it on click.
    @ObservationIgnored var onOpenSetup: (() -> Void)?
    /// While the setup window is up it already shows what a message would say.
    @ObservationIgnored var setupWindowVisible = false
    /// A returning user's launch is still inside `LaunchSetup.settlingPeriod`. Set by the app
    /// delegate; while it holds, a tap that exists but is off gets switched back on.
    @ObservationIgnored var launchSettling = false
    /// The key has been down for `HoldGesture.announceAfter`: this is a dictation, not a tap or
    /// the first key of a chord, so the click and the pill may appear.
    @ObservationIgnored private var holdConfirmed = false
    /// Counts key presses, so a check that waits for a real hold knows it is still the same press.
    @ObservationIgnored private var pressCount = 0
    /// The newest dictation between key up and paste. The next one waits for it before pasting,
    /// so dictations always arrive in the order they were spoken.
    @ObservationIgnored private var pasteTail: Task<Void, Never>?
    /// The dictation that was ended by the length cap, to say so after its paste.
    @ObservationIgnored private var cappedDictation: Int?
    @ObservationIgnored private var modelLoadRunning = false
    @ObservationIgnored private var accessibilityPrompted = false
    @ObservationIgnored private var pathMonitor: NWPathMonitor?

    /// `live: false` builds a model with no side effects, for rendering screens.
    package init(live: Bool = true, settings: Settings = Settings(), supportDirectory: URL = AppInfo.supportDirectory) {
        self.live = live
        self.settings = settings
        history = HistoryStore(fileURL: supportDirectory.appendingPathComponent("history.json"))
        dictionary = DictionaryStore(fileURL: supportDirectory.appendingPathComponent("dictionary.json"))
        microphone = AVCaptureDevice.authorizationStatus(for: .audio)
        accessibility = AXIsProcessTrusted()
        launchAtLogin = SMAppService.mainApp.status == .enabled
        hotkeys = HotkeyMonitor(hotkey: settings.hotkey)
        sounds = live ? Sounds() : nil
    }

    // MARK: Launch

    func start() {
        guard live else { return }
        hotkeys.onEvent = { [weak self] in self?.handle($0) }
        pill.audioSource = { [recorder] in recorder.takeNewAudio() }
        recorder.setHandlers(
            flowing: { [weak self] session in
                DispatchQueue.main.async { self?.audioFlowing(session: session) }
            },
            deviceChange: { [weak self] inUse, all in
                DispatchQueue.main.async {
                    guard let self else { return }
                    if inUse?.uid != self.microphoneInUse?.uid { TimingLog.note("microphone: \(inUse.map { "\($0.name) (\($0.transport))" } ?? "none")") }
                    self.microphoneInUse = inUse
                    self.inputDevices = all
                }
            })
        refreshPermissions()
        // macOS posts this when the Accessibility list changes. The timer below would notice
        // within half a second anyway; this removes a tap that lost its permission sooner. The
        // trust flag can lag the notification by a moment, hence the second look.
        DistributedNotificationCenter.default().addObserver(forName: Notification.Name("com.apple.accessibility.api"), object: nil, queue: .main) { [weak self] _ in
            Task { @MainActor in
                self?.refreshPermissions()
                try? await Task.sleep(for: .milliseconds(200))
                self?.refreshPermissions()
            }
        }
        watchConnection()
        // Permissions can be granted in System Settings at any time. Checking twice a second is
        // cheap (AXIsProcessTrusted is a local call) and makes the setup window feel live.
        // In the common run loop modes, so it keeps running while a menu is open.
        let timer = Timer(timeInterval: 0.5, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated {
                self?.refreshPermissions()
                self?.hotkeys.checkHeldKey()
            }
        }
        RunLoop.main.add(timer, forMode: .common)
        pollTimer = timer
        loadModel()
    }

    /// What is missing right now, for the setup window and the menu.
    var setup: SetupCheck {
        let mic: SetupCheck.Permission = switch microphone {
        case .authorized: .granted
        case .notDetermined: .notAsked
        default: .denied
        }
        let model: SetupCheck.ModelStatus = switch modelPhase {
        case .ready: .ready
        case .idle, .loading: .loading
        case .downloading(let f): .downloading(f)
        case .failed: .failed(offline: isOffline)
        }
        let globe: SetupCheck.Globe = globeKeyConflict && !settings.globeKeySkipped ? .conflict
            : (globeKeyWasConflict ? .settled : .notInvolved)
        return SetupCheck(microphone: mic, accessibilityTrusted: accessibility, eventTapWorks: eventTapWorks,
                          accessibilityWaitedLong: accessibilityWaitedLong, model: model, globe: globe)
    }

    func loadModel() {
        if case .ready = modelPhase { return }
        // One load at a time: the retry button, the reconnect and the launch can all ask.
        guard !modelLoadRunning else { return }
        modelLoadRunning = true
        if case .failed = modelPhase { setPhase(.loading) }
        Task {
            defer { modelLoadRunning = false }
            do {
                try await transcriber.prepare { phase in
                    Task { @MainActor in self.setPhase(phase) }
                }
                setPhase(.ready)
                scheduleBoostUpdate(delay: .zero)
            } catch {
                setPhase(.failed(error.localizedDescription))
                // The setup window, when open, already shows this on the model's row.
                if !setupWindowVisible {
                    toast.show("The speech model could not be downloaded. Check your connection.", onClick: onOpenSetup)
                }
            }
        }
    }

    /// Follows the network state, so a download that failed without a connection starts again
    /// by itself when the connection is back.
    private func watchConnection() {
        let monitor = NWPathMonitor()
        monitor.pathUpdateHandler = { [weak self] path in
            let offline = path.status != .satisfied
            Task { @MainActor in self?.connectionChanged(offline: offline) }
        }
        monitor.start(queue: .global(qos: .utility))
        pathMonitor = monitor
    }

    private func connectionChanged(offline: Bool) {
        guard offline != isOffline else { return }
        isOffline = offline
        onStatusChange?()
        if !offline, case .failed = modelPhase { loadModel() }
    }

    private func setPhase(_ phase: ModelPhase) {
        // Late progress callbacks must not move a finished model back to "loading".
        if case .ready = modelPhase, phase != .ready { return }
        // The same goes for progress that arrives after a failure: the failure stays on screen
        // until a new attempt starts.
        if !modelLoadRunning, phase != .ready { return }
        // Downloads report thousands of tiny steps; the interface only needs whole percents.
        if case .downloading(let old) = modelPhase, case .downloading(let new) = phase, Int(old * 100) == Int(new * 100) { return }
        modelPhase = phase
        onStatusChange?()
    }

    func refreshPermissions() {
        let mic = AVCaptureDevice.authorizationStatus(for: .audio)
        let ax = AXIsProcessTrusted()
        let globe = settings.hotkey == .fn && GlobeKeySetting.conflicts
        // Accessibility was switched off while the app runs: the keyboard tap goes at once. An
        // active tap without the permission can stall every key press on the Mac. A dictation
        // in progress ends as if the key was released.
        if !ax, hotkeys.isRunning {
            hotkeys.stop()
            // A locked take has no key to stop it any more: it ends as if tapped.
            if gesture.isLocked { apply(gesture.end(at: ProcessInfo.processInfo.systemUptime), from: nil) }
        }
        // The key monitor starts by itself the moment trust arrives; no relaunch needed.
        if ax, !hotkeys.isRunning { hotkeys.start() }
        if ax, launchSettling { hotkeys.reviveIfDisabled() }
        if live, ax { pasteMemory.startWatching() }
        let tap = hotkeys.isWorking
        let waitedLong = !ax && accessibilityRequestedAt.map { Date().timeIntervalSince($0) >= SetupCheck.waitedLongAfter } ?? false
        let before = setup
        if mic != microphone || ax != accessibility || globe != globeKeyConflict || tap != eventTapWorks || waitedLong != accessibilityWaitedLong {
            microphone = mic
            accessibility = ax
            globeKeyConflict = globe
            eventTapWorks = tap
            accessibilityWaitedLong = waitedLong
        }
        if globe, !settings.globeKeySkipped, !globeKeyWasConflict { globeKeyWasConflict = true }
        if ax && tap { accessibilityRequestedAt = nil }
        // The microphone is prepared (not opened) once access exists, so a key press only starts it.
        if live, mic == .authorized, !recorderReady {
            recorderReady = true
            recorder.select(preferredUID: settings.microphoneUID)
        }
        if setup != before { onStatusChange?() }
    }

    func requestMicrophone() {
        if microphone == .notDetermined {
            AVCaptureDevice.requestAccess(for: .audio) { [weak self] _ in
                Task { @MainActor in self?.refreshPermissions() }
            }
        } else {
            NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Microphone")!)
        }
    }

    /// One click shows one thing. The first click asks macOS, which adds the app to the
    /// Accessibility list and shows its own alert with a button to System Settings. Later clicks
    /// open the Accessibility list directly.
    func requestAccessibility() {
        // Counted from the first click, so clicking again does not push the restart hint away.
        if accessibilityRequestedAt == nil { accessibilityRequestedAt = Date() }
        guard !accessibilityPrompted else {
            if !AXIsProcessTrusted() { Self.openAccessibilitySettings() }
            return
        }
        accessibilityPrompted = true
        let options = ["AXTrustedCheckOptionPrompt": true] as CFDictionary
        guard !AXIsProcessTrustedWithOptions(options) else { return }
        // macOS shows its alert only the first time an app asks. When it stays away (an earlier
        // launch already used it up), the click must still lead somewhere.
        Task {
            try? await Task.sleep(for: .milliseconds(700))
            if !AXIsProcessTrusted(), !Self.accessibilityAlertIsUp { Self.openAccessibilitySettings() }
        }
    }

    /// The system's "would like to control this computer" alert is its own small app.
    private static var accessibilityAlertIsUp: Bool {
        NSWorkspace.shared.runningApplications.contains { $0.bundleIdentifier == "com.apple.accessibility.universalAccessAuthWarn" }
    }

    private static func openAccessibilitySettings() {
        NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility")!)
    }

    /// Quits and opens this same app again. A fresh process is what clears a grant macOS made
    /// but has not yet handed to the running app.
    func relaunch() {
        let reopen = Process()
        reopen.executableURL = URL(fileURLWithPath: "/bin/sh")
        reopen.arguments = ["-c", "sleep 0.5; /usr/bin/open \"$0\"", Bundle.main.bundlePath]
        try? reopen.run()
        NSApp.terminate(nil)
    }

    // MARK: Settings actions

    func setHotkey(_ hotkey: Hotkey) {
        settings.hotkey = hotkey
        hotkeys.hotkey = hotkey
        refreshPermissions()
        onStatusChange?()
    }

    /// Setup's way out of the Globe key conflict for people who want to keep the system's Globe
    /// action: fn stays the shortcut and setup stops asking.
    func skipGlobeKey() {
        settings.globeKeySkipped = true
        refreshPermissions()
        onStatusChange?()
    }

    /// The newest dictation, for the menu: one click gets back words that found no text field.
    var lastDictation: String? { history.items.first?.text }

    func copyLastDictation() {
        guard let text = lastDictation else { return }
        // A plain copy, as if the user had copied it: it stays, and clipboard managers may keep it.
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(text, forType: .string)
    }

    /// Stops reacting to the shortcut while the recorder in Settings listens for a new one. A
    /// locked take ends first, transcribed as if tapped: while the recorder listens, the old
    /// shortcut and Escape belong to the recorder, so nothing could stop the take otherwise.
    func pauseHotkey(_ paused: Bool) {
        if paused, gesture.isLocked { apply(gesture.end(at: ProcessInfo.processInfo.systemUptime), from: nil) }
        hotkeys.isPaused = paused
    }

    func setLaunchAtLogin(_ on: Bool) {
        do {
            if on { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
        } catch {
            toast.show("Could not change Open at login.")
        }
        launchAtLogin = SMAppService.mainApp.status == .enabled
    }

    /// nil is Automatic: the system default input, whatever it is.
    func setMicrophone(_ uid: String?) {
        settings.microphoneUID = uid
        if recorderReady { recorder.select(preferredUID: uid) }
    }

    func addWord(_ entry: DictionaryEntry) { dictionary.add(entry); scheduleBoostUpdate() }
    func updateWord(_ entry: DictionaryEntry) { dictionary.update(entry); scheduleBoostUpdate() }
    func deleteWord(_ id: DictionaryEntry.ID) { dictionary.delete(id); scheduleBoostUpdate() }

    /// Rebuilds word boosting after edits settle, so typing in a field does not rebuild per letter.
    private func scheduleBoostUpdate(delay: Duration = .seconds(1)) {
        guard live, case .ready = modelPhase else { return }
        boostTask?.cancel()
        boostTask = Task {
            try? await Task.sleep(for: delay)
            guard !Task.isCancelled else { return }
            await transcriber.setBoostedWords(dictionary.entries)
        }
    }

    // MARK: Dictation

    /// The longest recording. At this length the take ends as if the key was released, so a
    /// missed key up cannot keep the microphone open indefinitely.
    static let maxRecording: Duration = .seconds(AudioRecorder.maxDuration)

    private func handle(_ event: HotkeyMonitor.Event) {
        let now = ProcessInfo.processInfo.systemUptime
        let action: TakeGesture.Action
        switch event {
        case .down:
            // This keyboard has an fn key that reaches macOS; the "no fn key?" hints can go.
            if settings.hotkey == .fn { settings.fnKeySeen = true }
            pressCount += 1
            let locked = gesture.isLocked
            action = gesture.keyDown(at: now)
            if TimingLog.isEnabled { pressNotes.down(at: now, locked: locked) }
        case .up:
            let locked = gesture.isLocked
            action = gesture.keyUp(at: now)
            if TimingLog.isEnabled, let line = pressNotes.up(at: now, action: action, wasLocked: locked) { TimingLog.note(line) }
        case .escape: action = gesture.escape()
        case .keyBetween:
            gesture.keyBetween()
            if TimingLog.isEnabled { pressNotes.unclean("between presses: \(hotkeys.lastReportedKey)") }
            action = .none
        case .otherKey:
            if TimingLog.isEnabled { pressNotes.unclean("during the press: \(hotkeys.lastReportedKey)") }
            action = gesture.otherKey(at: now)
            // A chord: the monitor forgets the hold too, so the key's release does nothing.
            if action == .cancel { hotkeys.endHold() }
        }
        apply(action, from: event)
    }

    /// `event` is nil when the app ends the take on its own (the cap, the keyboard monitor gone).
    private func apply(_ action: TakeGesture.Action, from event: HotkeyMonitor.Event?) {
        switch action {
        case .none: break
        case .start: beginRecording()
        case .finish(let duration): finishRecording(heldFor: duration)
        case .cancel: cancelRecording(byEscape: event == .escape, chord: event == .otherKey)
        case .lock: lockTake()
        }
    }

    /// The second press of a double-tap was released quickly: its take goes on with no key held.
    /// The monitor takes Escape for it from now on, and the pill closes its mark (also when it
    /// appears only after this, at the usual 150 ms after the key went down).
    private func lockTake() {
        guard isRecording else {
            // Nothing records (microphone or model not ready). A double-tap is deliberate, so it
            // gets the message a long hold would get.
            gesture = TakeGesture()
            explainNotRecording()
            return
        }
        isLocked = true
        hotkeys.isLocked = true
        pill.locked = true
        onStatusChange?()
        TimingLog.note("take locked hands free")
    }

    /// Every end of a take (paste, cancel, a microphone that gave up) passes here.
    private func endLock() {
        guard isLocked else { return }
        isLocked = false
        hotkeys.isLocked = false
        onStatusChange?()
    }

    /// Runs `action` once this same press has lasted past the chord window. Used for the
    /// "cannot dictate yet" messages, so a stray tap or an fn chord never raises one. The gesture
    /// keeps following the press although nothing records, so a chord still ends the hold.
    private func whenHoldIsReal(_ action: @escaping @MainActor () -> Void) {
        let press = pressCount
        Task {
            try? await Task.sleep(for: .seconds(HoldGesture.chordWindow))
            if hotkeys.isHolding, pressCount == press { action() }
        }
    }

    /// Says why a press cannot record: no microphone access or no model yet.
    private func explainNotRecording() {
        if microphone == .notDetermined {
            toast.show("Allow the microphone first.")
            requestMicrophone()
        } else if microphone != .authorized {
            toast.show("Microphone access is off. Turn it on in System Settings.", onClick: onOpenSetup)
        } else if modelPhase != .ready {
            toast.show(Self.modelNotReadyMessage(modelPhase), onClick: onOpenSetup)
        }
    }

    private func beginRecording() {
        let keyDown = CACurrentMediaTime()
        guard microphone == .authorized, case .ready = modelPhase else {
            whenHoldIsReal { [self] in explainNotRecording() }
            return
        }
        // Open the microphone first; the click and the pill wait until audio actually flows, so
        // everything said after the click is captured, even while a Bluetooth headset switches over.
        session += 1
        let current = session
        keyDownAt = keyDown
        announcedAt = nil
        holdConfirmed = false
        pill.locked = false
        gate.begin(at: keyDown)
        isRecording = true
        recorder.start(session: current) { [weak self] error in
            guard let error else { return }
            Task { @MainActor in
                guard let self, self.isRecording, self.session == current else { return }
                self.abandon(message: error.localizedDescription)
            }
        }
        Task { [weak self] in
            try? await Task.sleep(for: .seconds(StartGate.timeout))
            guard let self, self.session == current, self.isRecording, self.gate.timedOut(at: CACurrentMediaTime()) else { return }
            self.abandon(message: "The microphone did not start. Try again, or pick another one in Settings.")
        }
        // The click and the pill wait for a real hold. Until then this could be a tap on the
        // key or a quick chord, and those must make no sound and show nothing. A slower chord
        // (up to `HoldGesture.chordWindow`) is cancelled silently after the fact. The microphone
        // is already recording, so nothing said in this time is lost.
        Task { [weak self] in
            try? await Task.sleep(for: .seconds(HoldGesture.announceAfter))
            guard let self, self.session == current, self.isRecording else { return }
            self.holdConfirmed = true
            if self.gate.phase == .listening {
                self.announce()
            } else {
                // The microphone is slow to wake (a Bluetooth headset switching over): the pill
                // is there at once, dimmed and still. The click comes when audio flows.
                self.pill.showStarting()
            }
        }
        Task { [weak self] in
            try? await Task.sleep(for: Self.maxRecording)
            guard let self, self.session == current, self.isRecording else { return }
            self.cappedDictation = current
            // The monitor forgets the hold, so the key's real release later does nothing.
            self.hotkeys.endHold()
            self.apply(self.gesture.end(at: ProcessInfo.processInfo.systemUptime), from: nil)
        }
    }

    /// The first real audio of a dictation. If the hold is already real, the user now hears the
    /// click and sees the bars; otherwise that happens when the hold becomes real.
    private func audioFlowing(session: Int) {
        guard session == self.session, isRecording, gate.audioFlowing() else { return }
        if holdConfirmed { announce() }
    }

    /// The click and the live pill: from here on the user is being heard, and knows it.
    private func announce() {
        announcedAt = CACurrentMediaTime()
        if settings.playSounds { sounds?.playStart() }
        pill.show()
        if settings.showLiveText { startLivePreview() }
    }

    /// Live text for the take that was just announced. Read once per take: the switch, the
    /// languages and the text rules as they are now.
    private func startLivePreview() {
        let alphabets = LanguageSelection.decodes(for: settings.languages)
        // A cheap guess at the alphabet instead of the final text's choice, which decodes once per
        // alphabet: the only one selected, else the language of the last dictation with text,
        // else none (the model picks the alphabet freely).
        let hint = alphabets.count == 1 ? alphabets[0] : lastLanguage.map { $0.language }.flatMap { alphabets.contains($0) ? $0 : nil }
        let rules = PreviewRules(hint: hint, removeFillers: settings.removeFillers,
                                 removeVerbalFillers: settings.removeVerbalFillers, languages: settings.languages,
                                 entries: dictionary.entries)
        let live = preview ?? LivePreview()
        preview = live
        let take = session
        live.start(recorder: recorder, transcriber: transcriber, rules: rules) { [weak self] display in
            guard let self, self.session == take, self.isRecording else { return }
            // Nothing said into a password field is put on screen (the pill also checks on every
            // frame); an empty text is the preview having forgotten everything.
            guard !display.isEmpty, !SecureInputCheck.isPasswordContext() else { self.pill.hideLiveText(); return }
            self.pill.showLiveText(display)
        }
    }

    /// Gives up on a dictation whose microphone never delivered audio.
    private func abandon(message: String) {
        isRecording = false
        preview?.stop()
        endLock()
        _ = gate.end()
        gesture = TakeGesture()
        // The monitor forgets the hold too: Escape is not swallowed for a dictation that is gone,
        // and the key's release does nothing.
        hotkeys.endHold()
        pill.hide()
        toast.show(message)
        let keyDown = keyDownAt
        let languages = settings.languages
        recorder.cancel { timing in
            Task { @MainActor in TimingLog.dictation(keyDown: keyDown, keyUp: nil, announced: nil, timing: timing, languages: languages, result: "no audio, gave up") }
        }
    }

    private func finishRecording(heldFor duration: TimeInterval) {
        guard isRecording else { return }
        isRecording = false
        // The preview stops before anything else: from here the engine belongs to the paste.
        // Its text stays on screen until the pill goes.
        preview?.stop()
        endLock()
        let keyUp = CACurrentMediaTime()
        let keyDown = keyDownAt
        let announced = announcedAt
        // Read once at key up, so the log names the languages this dictation was transcribed with.
        let languages = settings.languages
        let dictation = session
        guard holdConfirmed else {
            // A tap on the key, shorter than the hold threshold: no click was played and no pill
            // shown, so it ends as quietly as it began.
            _ = gate.end()
            recorder.cancel { timing in
                Task { @MainActor in TimingLog.dictation(keyDown: keyDown, keyUp: keyUp, announced: nil, timing: timing, languages: languages, result: "tap, released before the hold threshold") }
            }
            return
        }
        guard gate.end() == .finish else {
            pill.hide()
            // Released before any audio arrived: there was no click, so nothing is lost silently.
            if duration >= HoldGesture.shortPress {
                toast.show("The microphone was not ready yet. " + (settings.playSounds ? "Wait for the click." : "Wait for the bars to light up."))
            }
            recorder.cancel { timing in
                Task { @MainActor in TimingLog.dictation(keyDown: keyDown, keyUp: keyUp, announced: nil, timing: timing, languages: languages, result: "released before audio") }
            }
            return
        }
        // From here until the paste the pill shows its dots instead of the bars.
        pill.showProcessing(dictation: dictation)
        // Reaching here means the hold was real and audio flowed, so the start click has played.
        if settings.playSounds { sounds?.playStop() }
        let released = Date()
        // Read the text around the cursor now, while the speech is transcribed.
        let probe = ContextProbe()
        // An earlier dictation still on its way pastes first, so what was just read around the
        // cursor will be out of date by the time this one pastes.
        let afterEarlier = pendingDictations > 0
        pendingDictations += 1
        let previous = pasteTail
        let recorder = self.recorder
        pasteTail = Task { [weak self] in
            let (recording, timing) = await withCheckedContinuation { continuation in
                recorder.stop { continuation.resume(returning: ($0, $1)) }
            }
            guard let self else { return }
            let outcome = await self.transcribeAndPaste(recording, heldFor: duration, released: released, probe: probe,
                                                        languages: languages, dictation: dictation,
                                                        after: previous, contextOutdated: afterEarlier)
            // One stamp for the log line and the kept audio, so the two can be matched.
            let stamp = TimingLog.stamp()
            TimingLog.dictation(keyDown: keyDown, keyUp: keyUp, announced: announced, timing: timing, languages: languages,
                                result: String(format: "%.2f s recorded", recording.duration) + " | " + outcome.log, stamp: stamp)
            if outcome.keepAudio { DebugAudio.save(recording.samples, stamp: stamp) }
            self.pendingDictations -= 1
        }
    }

    /// Returns what happened, for the timing log, and whether the audio may be kept for debugging
    /// (it reached the engine and no secure input was on). `earlier` is the dictation released
    /// before this one; its paste comes first. `contextOutdated`: that one had not pasted yet
    /// when the text around the cursor was read, so the read is not used.
    private func transcribeAndPaste(_ recording: AudioRecorder.Recording, heldFor duration: TimeInterval,
                                    released: Date, probe: ContextProbe, languages: [DictationLanguage], dictation: Int,
                                    after earlier: Task<Void, Never>?, contextOutdated: Bool) async -> (log: String, keepAudio: Bool) {
        // Whatever the outcome (nothing said, nothing to paste, an error), the dots must not stay.
        defer { pill.endProcessing(dictation: dictation) }
        guard HoldGesture.shouldTranscribe(duration: duration, voicedDuration: recording.voicedDuration) else { return ("too short", false) }
        // Where no paste tells, secure input is checked directly: a password field may be in front.
        let secureNow = { SecureInputCheck.read(focus: probe.focus, role: probe.focusedRole).verdict.isPasswordContext }
        do {
            // Transcription may overlap the earlier dictation's; only the paste waits for it.
            let result = try await transcriber.transcribe(recording.samples, languages: languages, previous: lastLanguage)
            await earlier?.value
            let raw = result.text
            let chosen = Self.describe(result)
            if let decision = result.decision, !raw.isEmpty { lastLanguage = (decision.language, Date()) }
            // The text rules for the languages this take may be in; a filler that is a word in one
            // of them stays. The live preview runs the same pipeline.
            let candidates = Fillers.candidates(selection: languages, decided: result.decision?.language)
            let tidy = TextPipeline.apply(raw, languages: candidates, removeFillers: settings.removeFillers,
                                          removeVerbalFillers: settings.removeVerbalFillers, entries: dictionary.entries)
            // Last: a finished statement the engine left open gets its full stop (see SentenceEnd).
            // Not in a terminal, where a dictation is usually a command.
            let language = result.decision?.language ?? (languages.count == 1 ? languages.first : nil)
            let text = probe.isTerminal ? tidy : SentenceEnd.close(tidy, language: language, candidates: candidates)
            guard !text.isEmpty else { return (chosen + "nothing to paste", !secureNow()) }
            // Join the text around the cursor: a space after earlier words, no forced capital in
            // the middle of a sentence, and one space after the dictation to go on typing.
            let context = contextOutdated ? .unknown : probe.context()
            let following = contextOutdated ? .unknown : probe.following()
            let join = Joiner.decide(context: context, following: following, app: probe.app,
                                     now: ProcessInfo.processInfo.systemUptime, last: pasteMemory.last,
                                     activity: pasteMemory.activity, text: text,
                                     keepCapitals: Set(dictionary.entries.map(\.written)))
            let pasted = Joiner.apply(join, to: text)
            // What the user reads as the dictation: History, the clipboard when pasting is
            // impossible, Copy Last Dictation and the setup check never carry the trailing space.
            let joined = Joiner.applyWithoutTrailingSpace(join, to: text)
            let source = context == .unknown ? "fallback" : "read"
            // The pill goes in the same moment the text arrives, never after it.
            pill.endProcessing(dictation: dictation)
            // One secure input reading for this take. Its password context decision governs
            // History and the kept audio; the paste is attempted whatever it says.
            let secureReading = SecureInputCheck.read(focus: probe.focus, role: probe.focusedRole)
            let secure = secureReading.verdict.isPasswordContext
            let outcome = paster.paste(pasted, clipboardText: joined, secureInputOn: secureReading.keepsTranscriptOnClipboard)
            if secureReading.facts.flagOn { TimingLog.note(secureReading.logNote(pasteAttempted: outcome == .pasted)) }
            switch outcome {
            case .pasted:
                pasteMemory.remember(app: probe.app, text: pasted)
                lastPastedText = joined.trimmingCharacters(in: .whitespacesAndNewlines)
                completedDictations += 1
                if probe.hasNoTextField {
                    // The paste was sent anyway, but what is in front takes no text. The words
                    // are in History; say where the one-click way back is.
                    toast.show("No text field in front? Your words are in the menu: Copy Last Dictation.")
                } else if cappedDictation == dictation {
                    toast.show("Stopped at 10 minutes.")
                }
            case .copiedOnly(let blocker):
                toast.show(blocker.message)
            }
            if TimingLog.isEnabled { NSLog("Release to paste: %.0f ms for %.1f s of audio", Date().timeIntervalSince(released) * 1000, recording.duration) }
            // Saved after the paste, so the paste never waits on the history. Whatever was said
            // in a password context (see SecureInput) is not kept.
            if !secure {
                history.add(joined.trimmingCharacters(in: .whitespaces))
            }
            return (chosen + "join (\(source)): \(join.reason)" + (join.space ? ", leading space" : "")
                + (join.lowercaseFirst ? ", first word lowered" : "") + (join.trailingSpace ? ", trailing space" : ""),
                    !secure)
        } catch {
            toast.show("Could not transcribe that. Try again.")
            NSLog("Transcription failed: \(error.localizedDescription)")
            return ("transcription failed", !secureNow())
        }
    }

    /// Something must still happen before the app may quit: a dictation to paste, or the user's
    /// clipboard to put back.
    var hasWorkBeforeQuit: Bool { isRecording || pendingDictations > 0 || paster.hasPendingRestore }

    /// Called when the app is asked to quit: a dictation in progress is finished and pasted
    /// first, with an upper limit so quitting can never hang, then the user's clipboard is put back.
    func finishBeforeQuit() async {
        if isRecording {
            // A locked take ends here too; the gesture forgets the lock and any press in progress.
            _ = gesture.end(at: ProcessInfo.processInfo.systemUptime)
            finishRecording(heldFor: HoldGesture.shortPress)
        }
        let deadline = Date().addingTimeInterval(4)
        while pendingDictations > 0, Date() < deadline {
            try? await Task.sleep(for: .milliseconds(50))
        }
        await paster.finishRestore()
    }

    /// The last moment before the process ends: history writes still queued reach the disk.
    func willTerminate() {
        history.waitForWrites()
    }

    /// `byEscape`: the user pressed Escape. `chord`: another key came within the chord window;
    /// the pill, if it is up already, goes without its fade, no stop click plays, and nothing is
    /// transcribed or pasted.
    private func cancelRecording(byEscape: Bool, chord: Bool = false) {
        guard isRecording else { return }
        isRecording = false
        preview?.stop()
        endLock()
        _ = gate.end()
        pill.hide(immediately: chord)
        // A long take that ends on purpose says so; without this a deliberate cancel and a crash
        // would look the same. Short ones go quietly.
        if byEscape, CACurrentMediaTime() - keyDownAt >= 5 { toast.show("Dictation cancelled.") }
        let keyDown = keyDownAt
        let announced = announcedAt
        let languages = settings.languages
        recorder.cancel { timing in
            Task { @MainActor in TimingLog.dictation(keyDown: keyDown, keyUp: nil, announced: announced, timing: timing, languages: languages, result: "cancelled") }
        }
    }

    /// The language choice for the timing log: winner, why, each candidate's score and what it cost.
    static func describe(_ result: Transcriber.Transcription) -> String {
        guard let decision = result.decision else { return "" }
        let scores = decision.scores.map { score in
            String(format: "%@ %.2f (confidence %.2f, real words %@)", score.language.rawValue, score.total, score.confidence,
                   score.realWords.map { String(format: "%.2f", $0) } ?? "-")
        }
        return "chose \(decision.language.rawValue) by \(decision.reason.rawValue): " + scores.joined(separator: ", ")
            + String(format: " | choice +%.0f ms, %d decodes | ", result.choiceMilliseconds, result.decodes)
    }

    static func modelNotReadyMessage(_ phase: ModelPhase) -> String {
        switch phase {
        case .downloading(let f): "The speech model is downloading (\(Int(f * 100))%)."
        case .failed: "The speech model is missing. Click the \(AppInfo.name) icon to fix it."
        default: "The speech model is still loading."
        }
    }

    /// Sets the visible state directly, for rendering screens without a microphone or model.
    /// `tapBroken`: trusted, but the key monitor cannot run. `globeSettled`: the Globe key was a
    /// step and is done.
    package func setPreviewState(microphone: AVAuthorizationStatus, accessibility: Bool, phase: ModelPhase,
                         globeKeyConflict: Bool = false, waitedLong: Bool = false, tapBroken: Bool = false,
                         globeSettled: Bool = false, offline: Bool = false, rightOptionShortcut: Bool = false,
                         fnKeySeen: Bool = true, liveText: Bool = false) {
        self.microphone = microphone
        self.accessibility = accessibility
        eventTapWorks = accessibility && !tapBroken
        accessibilityWaitedLong = waitedLong
        self.globeKeyConflict = globeKeyConflict
        globeKeyWasConflict = globeKeyConflict || globeSettled
        isOffline = offline
        if rightOptionShortcut { settings.hotkey = .rightOption }
        settings.fnKeySeen = fnKeySeen
        settings.showLiveText = liveText
        modelPhase = phase
        let builtIn = AudioDevices.Device(id: 0, uid: "preview", name: "MacBook Air Microphone", transport: "Built-in")
        microphoneInUse = builtIn
        inputDevices = [builtIn]
    }

    /// Raw readings behind the Accessibility and Globe key steps, for the launch line in the timing
    /// log: whether the tap exists at all (creation failed) or exists but is off, and the Globe
    /// setting as stored (unset reads as a conflict).
    var launchReadings: String {
        let tap = hotkeys.isRunning ? (hotkeys.isWorking ? "on" : "created but off") : "not created"
        let fn = GlobeKeySetting.usage.map(String.init) ?? "unset"
        return "trusted \(AXIsProcessTrusted() ? "yes" : "no"), tap \(tap), Fn usage \(fn), shortcut \(settings.hotkey.name)"
    }

    /// One line for the menu bar menu.
    var statusLine: String {
        if microphone != .authorized { return "Microphone access needed" }
        if !accessibility || !eventTapWorks { return "Accessibility access needed" }
        switch modelPhase {
        case .idle, .loading: return "Getting the speech model ready…"
        case .downloading(let f): return "Downloading speech model \(Int(f * 100))%"
        case .failed: return isOffline ? "Waiting for a connection" : "Speech model download failed"
        case .ready: break
        }
        if setup.needsAttention { return "Globe key needs a look" }
        if isLocked { return "Recording. Tap \(settings.hotkey.name) to stop." }
        return "Hold \(settings.hotkey.name) and speak"
    }
}

/// One timing log line per press of the shortcut, to see on real hardware why a double-tap did
/// or did not lock: hold length, gap since the previous release, whether another key came, and
/// what the gesture decided. Times are uptime seconds, the gesture's own clock.
struct PressNotes {
    private var downAt: Double?
    private var previousUp: Double?
    private var cause: String?
    private var lockedPress = false

    mutating func down(at time: Double, locked: Bool) {
        downAt = time
        lockedPress = locked
        // A key between the taps stays noted for this press.
    }

    mutating func unclean(_ what: String) {
        if cause == nil { cause = what }
    }

    mutating func up(at time: Double, action: TakeGesture.Action, wasLocked: Bool) -> String? {
        guard let down = downAt else { return nil }
        defer { downAt = nil; previousUp = time; cause = nil }
        let hold = Int(((time - down) * 1000).rounded())
        let gap = previousUp.map { "\(Int(((down - $0) * 1000).rounded())) ms" } ?? "none"
        let decision: String
        switch action {
        case .lock: decision = "locked"
        case .finish where wasLocked: decision = "stopped the locked take"
        case .finish where time - down <= TakeGesture.tapMax && cause == nil: decision = "first tap (can lock if the next press comes within \(Int(TakeGesture.gapMax * 1000)) ms)"
        case .finish: decision = "hold take"
        default: decision = lockedPress ? "ignored (chord while locked)" : "ignored"
        }
        return "press: held \(hold) ms, gap after previous release \(gap), " + (cause.map { "unclean (\($0))" } ?? "clean") + ", \(decision)"
    }
}
