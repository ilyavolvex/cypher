import DictationApp
import CoreAudio
import Foundation
import QuartzCore

/// Development tool: opens one microphone through the app's own recorder a few times and prints
/// the start timings, the same numbers the app writes to timing.log. It also checks that the
/// device is closed (not running) between recordings, which is what keeps the microphone
/// indicator off. Never point it at a Bluetooth headset someone is listening on: opening its
/// microphone switches it to call audio.
///
///     RenderScreens mictest "MacBook Air Microphone" ["Other input to switch to mid recording"]
enum MicCheck {
    static func run(deviceName: String, switchTo: String? = nil) {
        guard let device = AudioDevices.inputDevices().first(where: { $0.name == deviceName }) else {
            print("no input named \(deviceName); inputs: \(AudioDevices.inputDevices().map(\.name))")
            exit(1)
        }
        let recorder = AudioRecorder()
        let flowed = DispatchSemaphore(value: 0)
        recorder.setHandlers(flowing: { _ in flowed.signal() }, deviceChange: { _, _ in })
        recorder.select(preferredUID: device.uid)
        Thread.sleep(forTimeInterval: 0.5)
        print(String(format: "%@ (%@): prepared; device running while idle: %@", device.name, device.transport,
                     isRunning(device.id) ? "yes" : "no"))
        for round in 1...4 {
            let keyDown = CACurrentMediaTime()
            recorder.start(session: round) { error in if let error { print("start failed: \(error)") } }
            _ = flowed.wait(timeout: .now() + 3)
            Thread.sleep(forTimeInterval: 0.8)
            let running = isRunning(device.id)
            let done = DispatchSemaphore(value: 0)
            let keyUp = CACurrentMediaTime()
            recorder.stop { recording, t in
                func ms(_ v: Double) -> String { v > 0 ? String(format: "%.0f", (v - keyDown) * 1000) : "-" }
                print("round \(round): start returned \(ms(t.startReturned)) ms, first buffer \(ms(t.firstBuffer)) ms, "
                      + "audio flowing \(ms(t.flowing)) ms, stopped \(String(format: "%.0f", (t.stopped - keyUp) * 1000)) ms after key up, "
                      + String(format: "%.2f s recorded, running while recording: %@", recording.duration, running ? "yes" : "no"))
                done.signal()
            }
            done.wait()
            Thread.sleep(forTimeInterval: 0.3)
            print("  running after stop: \(isRunning(device.id) ? "yes" : "no")")
        }
        // With a second name: switch to it in the middle of a recording, as when AirPods
        // connect mid dictation, and check that the recording continues.
        if let other = switchTo, let second = AudioDevices.inputDevices().first(where: { $0.name == other }) {
            let done = DispatchSemaphore(value: 0)
            recorder.start(session: 99) { _ in }
            Thread.sleep(forTimeInterval: 1)
            recorder.select(preferredUID: second.uid)
            Thread.sleep(forTimeInterval: 1.5)
            recorder.stop { recording, t in
                print(String(format: "switch mid recording: %.2f s recorded over 2.5 s, devices %@, changes %d, render errors %d",
                             recording.duration, t.device, t.deviceChanges, t.renderErrors))
                done.signal()
            }
            done.wait()
        }
        exit(0)
    }

    private static func isRunning(_ id: AudioDeviceID) -> Bool {
        var value = UInt32(0)
        var size = UInt32(MemoryLayout<UInt32>.size)
        var address = AudioDevices.address(kAudioDevicePropertyDeviceIsRunningSomewhere)
        return AudioObjectGetPropertyData(id, &address, 0, nil, &size, &value) == noErr && value != 0
    }
}
