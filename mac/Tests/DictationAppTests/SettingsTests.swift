// Test list, written before the code:
// - a fresh install: "Remove fillers and repeats" is on, "Remove verbal fillers" is off
// - both switches are remembered under their keys

import Foundation
import Testing
@testable import DictationApp

@MainActor
struct SettingsTests {
    private func freshDefaults() -> UserDefaults {
        let name = "cypher-settings-test-\(UUID().uuidString)"
        let defaults = UserDefaults(suiteName: name)!
        defaults.removePersistentDomain(forName: name)
        return defaults
    }

    @Test func textSwitchDefaults() {
        let settings = Settings(defaults: freshDefaults())
        #expect(settings.removeFillers)
        #expect(!settings.removeVerbalFillers)
    }

    @Test func textSwitchesAreRemembered() {
        let defaults = freshDefaults()
        let settings = Settings(defaults: defaults)
        settings.removeVerbalFillers = true
        settings.removeFillers = false
        let again = Settings(defaults: defaults)
        #expect(again.removeVerbalFillers)
        #expect(!again.removeFillers)
    }
}
