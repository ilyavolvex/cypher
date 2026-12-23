import DictationCore
import DictationEngine
import SwiftUI

struct GeneralPane: View {
    @Bindable var model: AppModel
    @Bindable var settings: Settings
    @Binding var scrolled: Bool
    let preview: WindowPreview
    /// Why the shortcut recorder just turned a key down; shown in the Shortcut row until the
    /// next key it accepts.
    @State private var shortcutRefusal: String?
    @State private var scroll = ScrollPosition()

    init(model: AppModel, scrolled: Binding<Bool>, preview: WindowPreview = WindowPreview()) {
        self.model = model
        settings = model.settings
        _scrolled = scrolled
        self.preview = preview
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 28) {
                // One place that says something is missing and leads to the window that fixes
                // it. Permissions are not repeated here.
                if model.setup.needsWindow {
                    Card {
                        SettingRow(title: "\(AppInfo.name) is not ready", detail: "A setup step is still open.") {
                            Button("Finish Setup…") { model.onOpenSetup?() }
                                .buttonStyle(InkButtonStyle())
                        }
                    }
                }
                group("Dictation") {
                    SettingRow(title: "Shortcut", detail: "Hold to talk. Double-tap to keep recording, tap again to stop. Press Escape to cancel.",
                               notice: preview.shortcutRefusal ?? shortcutRefusal) {
                        HotkeyRecorder(hotkey: settings.hotkey, onChange: model.setHotkey, onListening: model.pauseHotkey,
                                       onRefusal: { shortcutRefusal = $0 },
                                       previewListening: preview.recorderListening)
                    }
                    if model.globeKeyConflict {
                        RowDivider()
                        GlobeKeyNote()
                    }
                    // Until fn has reached the app once, this keyboard may not have one that
                    // macOS sees (most third party keyboards do not). Gone after the first press.
                    if settings.hotkey == .fn, !settings.fnKeySeen {
                        RowDivider()
                        FnKeyNote { model.setHotkey(.rightOption) }
                    }
                    RowDivider()
                    SettingRow(title: "Languages you speak", detail: languageLine) {
                        LanguagePicker(selection: $settings.languages)
                    }
                    RowDivider()
                    SettingRow(title: "Remove fillers and repeats",
                               detail: "Drops hesitation sounds and accidental repeated words like \u{201C}I I\u{201D}. Your phrasing stays as spoken.") {
                        Toggle("Remove fillers and repeats", isOn: $settings.removeFillers)
                    }
                    RowDivider()
                    SettingRow(title: "Remove verbal fillers",
                               detail: "Drops punctuated crutches like \u{201C}you know\u{201D}, \u{201C}I mean\u{201D} and \u{201C}, like,\u{201D}.") {
                        Toggle("Remove verbal fillers", isOn: $settings.removeVerbalFillers)
                    }
                    RowDivider()
                    SettingRow(title: "Show text while speaking",
                               detail: "Your words appear above the pill as you talk. What is pasted stays the same.") {
                        Toggle("Show text while speaking", isOn: $settings.showLiveText)
                    }
                }

                group("Sound") {
                    SettingRow(title: "Microphone", detail: microphoneLine) {
                        InkPopup(label: "Microphone", options: microphoneOptions, selected: settings.microphoneUID) { uid in
                            model.setMicrophone(uid)
                            settings.microphoneName = model.inputDevices.first { $0.uid == uid }?.name
                        }
                    }
                    RowDivider()
                    SettingRow(title: "Play sounds") {
                        Toggle("Play sounds", isOn: $settings.playSounds)
                    }
                }

                group("System") {
                    SettingRow(title: "Open at login") {
                        Toggle("Open at login", isOn: Binding(get: { model.launchAtLogin }, set: model.setLaunchAtLogin))
                    }
                }

                // Attribution the model's CC BY 4.0 licence asks for.
                Text("Speech by NVIDIA Parakeet (CC BY 4.0) via FluidAudio.")
                    .font(.system(size: 11))
                    .foregroundStyle(Ink.tertiary)
                    .padding(.top, -8)
            }
            .toggleStyle(InkToggleStyle())
            .padding(.top, 4)
            .padding(.bottom, 32)
            .column()
        }
        .onScrollGeometryChange(for: Bool.self) { $0.contentOffset.y + $0.contentInsets.top > 0.5 } action: { _, now in
            scrolled = now
        }
        .inkScroller($scroll, previewVisible: preview.scrollerVisible)
        // A choice made before the name was stored gets its name the first time it is seen connected.
        .onAppear {
            if let uid = settings.microphoneUID, let device = model.inputDevices.first(where: { $0.uid == uid }) {
                settings.microphoneName = device.name
            }
        }
    }

    private func group(_ title: String, @ViewBuilder rows: () -> some View) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            SectionLabel(title: title)
            Card(content: rows)
        }
    }

    /// What ticking languages does, in one quiet line.
    private var languageLine: String {
        settings.languages.count == 1
            ? "Tick every language you dictate in."
            : "Speak any of them. Each dictation is written in the language \(AppInfo.name) hears."
    }

    /// Automatic, then every connected microphone. A chosen microphone that is unplugged stays
    /// in the list under its own name, marked as not connected, so the choice is never a riddle.
    private var microphoneOptions: [PopupOption<String?>] {
        var options = [PopupOption<String?>(id: nil, title: "Automatic")]
        for (index, device) in model.inputDevices.enumerated() {
            options.append(PopupOption(id: device.uid, title: device.name, separated: index == 0))
        }
        if let uid = settings.microphoneUID, !model.inputDevices.contains(where: { $0.uid == uid }) {
            let title = settings.microphoneName.map { "\($0) (not connected)" } ?? "Not connected"
            options.append(PopupOption(id: uid, title: title, separated: model.inputDevices.isEmpty))
        }
        return options
    }

    /// Which microphone is actually used, in one quiet line.
    private var microphoneLine: String {
        guard let device = model.microphoneInUse else {
            return model.microphone == .authorized ? "No microphone found." : "Shown once microphone access is allowed."
        }
        return "Using \(device.name)."
    }
}

/// For keyboards that never send fn: says so and offers a shortcut every keyboard has. Built like
/// the Globe key note below, so the two read as the same kind of thing.
struct FnKeyNote: View {
    let useRightOption: () -> Void

    var body: some View {
        HStack(alignment: .center, spacing: 10) {
            Image(systemName: "info.circle")
                .font(.system(size: 12, weight: .medium))
                .foregroundStyle(Ink.tertiary)
                .accessibilityHidden(true)
            Text("No fn key on this keyboard? Click the shortcut and press another key.")
                .font(.system(size: 12))
                .foregroundStyle(Ink.secondary)
                .lineSpacing(1.5)
                .fixedSize(horizontal: false, vertical: true)
                .frame(maxWidth: .infinity, alignment: .leading)
            Button("Use Right Option", action: useRightOption)
                .buttonStyle(InkButtonStyle())
        }
        .padding(.horizontal, Grid.rowInset)
        .padding(.vertical, 10)
        .background(Ink.white(0.025))
    }
}

/// One line telling the user how to stop the Globe key from also opening the emoji picker.
struct GlobeKeyNote: View {
    var body: some View {
        HStack(alignment: .center, spacing: 10) {
            Image(systemName: "info.circle")
                .font(.system(size: 12, weight: .medium))
                .foregroundStyle(Ink.tertiary)
                .accessibilityHidden(true)
            Text("In Keyboard settings, set \u{201C}Press Globe key to\u{201D} to Do Nothing so fn only dictates.")
                .font(.system(size: 12))
                .foregroundStyle(Ink.secondary)
                .lineSpacing(1.5)
                .fixedSize(horizontal: false, vertical: true)
                .frame(maxWidth: .infinity, alignment: .leading)
            Button("Keyboard Settings…", action: GlobeKeySetting.openKeyboardSettings)
                .buttonStyle(InkButtonStyle())
        }
        .padding(.horizontal, Grid.rowInset)
        .padding(.vertical, 10)
        // A note about the row above, so it sits on a slightly different surface than a setting.
        .background(Ink.white(0.025))
    }
}
