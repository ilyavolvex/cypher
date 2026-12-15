import Foundation

/// Decides what the setup window lists and when it has to open. The window shows every step with
/// its state, so the list never changes length while the user works through it.
public struct SetupCheck: Equatable, Sendable {
    public enum Permission: Equatable, Sendable { case granted, notAsked, denied }

    public enum Accessibility: Equatable, Sendable {
        case granted
        /// Not switched on yet.
        case needed
        /// Still not switched on a good while after the user opened System Settings. The grant may
        /// have been made without reaching this process, so a restart is offered next to the button.
        case waitedLong
        /// macOS reports trust but the key monitor cannot run. Usually an outdated permission
        /// entry for an older build; only a restart helps.
        case broken
    }

    public enum ModelStatus: Equatable, Sendable {
        case ready
        /// Loading an already downloaded model; nothing the user must act on.
        case loading
        case downloading(Double)
        /// `offline`: there is no connection, and the download starts again by itself once there is.
        case failed(offline: Bool)
    }

    public enum Globe: Equatable, Sendable {
        /// Fn is not the shortcut, or the system never reacted to the Globe key.
        case notInvolved
        /// Fn is the shortcut and the system also reacts to the Globe key.
        case conflict
        /// Was in conflict earlier in this run and is settled now, so the step shows as done
        /// instead of vanishing under the pointer.
        case settled
    }

    public enum Step: Equatable, Sendable {
        case microphone(Permission)
        case accessibility(Accessibility)
        case globeKey(done: Bool)
        case model(ModelStatus)

        public var isDone: Bool {
            switch self {
            case .microphone(let permission): permission == .granted
            case .accessibility(let state): state == .granted
            case .globeKey(let done): done
            case .model(let status): status == .ready
            }
        }
    }

    /// How long after "Open System Settings" a still-missing Accessibility grant counts as stuck.
    /// Long enough to find the app in the list, flip the switch and authenticate.
    public static let waitedLongAfter: TimeInterval = 30

    public var microphone: Permission
    public var accessibilityTrusted: Bool
    public var eventTapWorks: Bool
    public var accessibilityWaitedLong: Bool
    public var model: ModelStatus
    public var globe: Globe

    public init(microphone: Permission, accessibilityTrusted: Bool, eventTapWorks: Bool,
                accessibilityWaitedLong: Bool, model: ModelStatus, globe: Globe) {
        self.microphone = microphone
        self.accessibilityTrusted = accessibilityTrusted
        self.eventTapWorks = eventTapWorks
        self.accessibilityWaitedLong = accessibilityWaitedLong
        self.model = model
        self.globe = globe
    }

    public var accessibility: Accessibility {
        if accessibilityTrusted { return eventTapWorks ? .granted : .broken }
        return accessibilityWaitedLong ? .waitedLong : .needed
    }

    /// Every step, in a fixed order. The model comes last because it is the one the user waits for.
    public var steps: [Step] {
        var steps: [Step] = [.microphone(microphone), .accessibility(accessibility)]
        if globe != .notInvolved { steps.append(.globeKey(done: globe == .settled)) }
        steps.append(.model(model))
        return steps
    }

    public var remaining: Int { steps.count { !$0.isDone } }

    /// Dictation works: every step is done, the model included.
    public var isComplete: Bool { remaining == 0 }

    /// Whether the setup window has to open by itself. A model that is only loading from disk
    /// does not open it (returning users get a quiet start), everything else that is not done does.
    public var needsWindow: Bool {
        steps.contains { !$0.isDone && $0 != .model(.loading) }
    }

    /// Whether the app is waiting for the user: a permission, the Globe key, or a failed download.
    /// A running download is not; it finishes on its own. Drives the menu bar icon.
    public var needsAttention: Bool {
        steps.contains { step in
            switch step {
            case .model(let status): status == .failed(offline: true) || status == .failed(offline: false)
            default: !step.isDone
            }
        }
    }
}
