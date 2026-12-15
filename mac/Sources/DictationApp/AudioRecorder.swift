import AVFoundation
import AudioToolbox
import CoreAudio
import DictationCore
import QuartzCore
import os

/// Captures the microphone while the hotkey is held.
///
/// It uses one input-only HAL audio unit on the exact device rather than AVAudioEngine. Measured
/// on this Mac: preparing AVAudioEngine for input creates a "CADefaultDeviceAggregate" device that
/// also pulls in the output, and the engine stops itself whenever the hardware format changes,
/// which a Bluetooth headset does when its microphone opens. The input-only unit creates no
/// aggregate and never touches the output.
///
/// The unit is created and initialized ahead of time and only started on key down. An initialized
/// but stopped unit leaves the device closed (measured: the device does not report running), so
/// the microphone indicator is on only while recording. The capture format is the device's own
/// rate, mono, so opening forces no conversion or rate change on the device.
///
/// All unit calls run on one serial queue, so the main thread never waits for Core Audio.
package final class AudioRecorder: @unchecked Sendable {
    package struct Recording: Sendable {
        /// 16 kHz mono samples for the engine.
        var samples: [Float]
        package var duration: TimeInterval
        /// How much of the recording was louder than silence.
        var voicedDuration: TimeInterval
    }

    /// What happened while opening and recording, for the timing log. Times are
    /// CACurrentMediaTime seconds; zero means it did not happen.
    package struct Timing: Sendable {
        package var device = "none"
        package var transport = ""
        package var sampleRate = 0.0
        package var startCalled = 0.0
        package var startReturned = 0.0
        package var firstBuffer = 0.0
        /// First buffer with a non-zero sample: audio is actually flowing.
        package var flowing = 0.0
        /// First buffer above the silence level.
        package var firstVoice = 0.0
        package var stopped = 0.0
        package var startError: OSStatus = 0
        package var renderErrors = 0
        /// Device or format changes handled during the recording.
        package var deviceChanges = 0
        /// Where the input level sat: the level half of the take's audio buffers were at or
        /// below, and the one 95 percent were, in dBFS. Raw levels, before the pill's meter
        /// scales anything. Nil when no audio arrived.
        package var levelP50: Int?
        package var levelP95: Int?
    }

    enum Failure: LocalizedError {
        case noInput
        case start(OSStatus)
        var errorDescription: String? {
            switch self {
            case .noInput: "No microphone is available."
            case .start: "The microphone could not be opened."
            }
        }
    }

    /// Audio after key up that is still kept, so the last word is never cut.
    static let tail: TimeInterval = 0.15

    /// The longest recording. The app ends a take at this length as if the key was released.
    static let maxDuration: TimeInterval = 600

    /// Room reserved for one take's samples: the cap plus a few seconds for the tail and timer
    /// slack. Reserved off the real-time thread when a take starts, so the input callback only
    /// ever copies into memory that exists. The pages are touched only as audio arrives.
    static func reservedSamples(rate: Double) -> Int {
        Int(rate * (maxDuration + 5))
    }

    // The three steps every take's samples go through, as plain functions so a test can drive
    // them with known audio and no device: emptied and reserved at the start, appended to by the
    // input callback, converted and joined at the stop.

    /// Empties the take buffer and reserves room for a whole take at `rate`.
    static func beginTake(_ samples: inout [Float], rate: Double) {
        samples.removeAll(keepingCapacity: true)
        samples.reserveCapacity(reservedSamples(rate: rate))
    }

    /// Appends one callback's audio, only into room that is already reserved, so the real-time
    /// thread never allocates. Returns false, and drops the audio, when it would not fit.
    static func appendReserved(_ new: UnsafeBufferPointer<Float>, to samples: inout [Float]) -> Bool {
        guard samples.count + new.count <= samples.capacity else { return false }
        samples.append(contentsOf: new)
        return true
    }

    /// The take as the engine gets it: audio converted before a device change, then the rest
    /// converted from the current device's rate.
    static func handOff(earlier: [Float], samples: [Float], rate: Double) -> [Float] {
        earlier + resample(samples, from: rate)
    }

    private let queue = DispatchQueue(label: "dictation.audio", qos: .userInteractive)

    package init() {}

    // Owned by `queue`.
    private var unit: AudioUnit?
    private var context: RenderContext?
    private var device: AudioDevices.Device?
    private var deviceRate = 0.0
    private var preferredUID: String?
    private var running = false
    private var rateListener: (AudioDeviceID, AudioObjectPropertyListenerBlock)?
    private var systemListenersInstalled = false

    /// Shared with the real-time audio thread; guarded by `state`.
    fileprivate struct Capture {
        var session = 0
        var active = false
        var samples: [Float] = []
        var sampleRate: Double = 48_000
        /// Audio from before a device change, already converted to 16 kHz.
        var earlier: [Float] = []
        var earlierVoiced: TimeInterval = 0
        var voicedFrames = 0
        /// How many of `samples` the pill has already been given for its meter.
        var metered = 0
        /// How many of `samples` the live text preview has already taken.
        var previewed = 0
        /// Counts device changes in this take. `samples` starts again from empty at each, at the
        /// new device's rate, so the preview must not join audio across one.
        var deviceGeneration = 0
        /// Levels of the buffers of this take, for the two numbers in the timing log.
        var levels = LevelHistogram()
        var timing = Timing()
        var onFlowing: (@Sendable (Int) -> Void)?
    }
    private let state = OSAllocatedUnfairLock(initialState: Capture())
    private var onDeviceChange: (@Sendable (AudioDevices.Device?, [AudioDevices.Device]) -> Void)?

    /// `flowing` gets the session number when the first real audio of a dictation arrives (on the
    /// audio thread). `deviceChange` gets the device in use and all inputs whenever either changes.
    package func setHandlers(flowing: @escaping @Sendable (Int) -> Void,
                     deviceChange: @escaping @Sendable (AudioDevices.Device?, [AudioDevices.Device]) -> Void) {
        state.withLock { $0.onFlowing = flowing }
        queue.async { [self] in onDeviceChange = deviceChange }
    }

    /// Picks the microphone (nil means Automatic, the system default) and prepares it, so the next
    /// key press only has to start it. Also starts following device changes.
    package func select(preferredUID: String?) {
        queue.async { [self] in
            self.preferredUID = preferredUID
            installSystemListeners()
            reconfigure(force: true)
        }
    }

    /// The audio captured since the last call, for the pill's meter, with its sample rate. Nil
    /// when no new audio arrived, so the meter simply keeps its course.
    func takeNewAudio() -> (samples: [Float], sampleRate: Double)? {
        state.withLock { s in
            // After a device change `samples` starts again from empty.
            if s.metered > s.samples.count { s.metered = 0 }
            guard s.active, s.samples.count > s.metered else { return nil }
            // The meter is asked on every display frame, so this is a frame's worth. If the
            // display stalled, the newest tenth of a second is all the bars need.
            let start = max(s.metered, s.samples.count - Int(s.sampleRate / 10))
            s.metered = s.samples.count
            return (Array(s.samples[start...]), s.sampleRate)
        }
    }

    /// The audio captured since the preview's last call, at the device's rate. `generation`
    /// changes when the take moved to another device (or rate) since the previous call. Nil when
    /// nothing new arrived. Only the live text preview calls this, about once a second.
    func takePreviewAudio() -> (samples: [Float], sampleRate: Double, generation: Int)? {
        state.withLock { s in
            if s.previewed > s.samples.count { s.previewed = 0 }
            guard s.active, s.samples.count > s.previewed else { return nil }
            let new = Array(s.samples[s.previewed...])
            s.previewed = s.samples.count
            return (new, s.sampleRate, s.deviceGeneration)
        }
    }

    // MARK: Recording

    /// Opens the prepared microphone. Nothing else happens before the start call.
    package func start(session: Int, completion: @escaping @Sendable (Error?) -> Void) {
        queue.async { [self] in
            let called = CACurrentMediaTime()
            if unit == nil { prepare() }
            guard let unit, let device else {
                completion(Failure.noInput)
                return
            }
            let rate = deviceRate
            state.withLock { s in
                s.session = session
                Self.beginTake(&s.samples, rate: rate)
                s.sampleRate = rate
                s.earlier = []
                s.earlierVoiced = 0
                s.voicedFrames = 0
                s.metered = 0
                s.previewed = 0
                s.deviceGeneration = 0
                s.levels = LevelHistogram()
                s.timing = Timing(device: device.name, transport: device.transport, sampleRate: rate, startCalled: called)
                s.active = true
            }
            let status = AudioOutputUnitStart(unit)
            let returned = CACurrentMediaTime()
            state.withLock { s in
                s.timing.startReturned = returned
                s.timing.startError = status
                if status != noErr { s.active = false }
            }
            running = status == noErr
            completion(status == noErr ? nil : Failure.start(status))
        }
    }

    /// Keeps recording for a short tail, then stops and hands back the recording at 16 kHz.
    package func stop(completion: @escaping @Sendable (Recording, Timing) -> Void) {
        queue.async { [self] in
            // Sleeping on this serial queue (not asyncAfter) keeps the order: a new key press
            // queued meanwhile starts only after this recording is handed back.
            Thread.sleep(forTimeInterval: Self.tail)
            let capture = finish()
            let samples = Self.handOff(earlier: capture.earlier, samples: capture.samples, rate: capture.sampleRate)
            completion(Recording(samples: samples,
                                 duration: Double(samples.count) / 16_000,
                                 voicedDuration: capture.earlierVoiced + Double(capture.voicedFrames) / capture.sampleRate),
                       capture.timing)
        }
    }

    /// Stops and throws the audio away.
    func cancel(completion: @escaping @Sendable (Timing) -> Void) {
        queue.async { [self] in
            completion(finish().timing)
        }
    }

    private func finish() -> Capture {
        if running, let unit { AudioOutputUnitStop(unit) }
        running = false
        let now = CACurrentMediaTime()
        return state.withLock { s -> Capture in
            s.active = false
            s.timing.stopped = now
            s.timing.levelP50 = s.levels.percentile(0.5)
            s.timing.levelP95 = s.levels.percentile(0.95)
            let copy = s
            s.samples = []
            s.earlier = []
            return copy
        }
    }

    // MARK: Device

    /// Builds the unit for the device the policy picks, initialized but not started.
    private func prepare() {
        dispose()
        let inputs = AudioDevices.inputDevices()
        let uid = MicrophonePolicy.choose(preferredUID: preferredUID, connectedUIDs: inputs.map(\.uid),
                                          systemDefaultUID: AudioDevices.defaultInputUID())
        guard let chosen = inputs.first(where: { $0.uid == uid }), let made = Self.makeUnit(for: chosen.id) else {
            device = nil
            onDeviceChange?(nil, inputs)
            return
        }
        unit = made.unit
        context = made.context
        device = chosen
        deviceRate = made.rate
        made.context.state = state
        watchRate(of: chosen.id)
        onDeviceChange?(chosen, inputs)
    }

    private func dispose() {
        if let (id, block) = rateListener {
            var address = AudioDevices.address(kAudioDevicePropertyNominalSampleRate)
            AudioObjectRemovePropertyListenerBlock(id, &address, queue, block)
            rateListener = nil
        }
        if let unit {
            if running { AudioOutputUnitStop(unit) }
            AudioUnitUninitialize(unit)
            AudioComponentInstanceDispose(unit)
        }
        unit = nil
        context = nil
        running = false
    }

    /// Re-picks the device after a change: a device was plugged in or removed, the system default
    /// moved, or the device switched rate. A recording in progress continues on the new device;
    /// what was captured so far is kept.
    private func reconfigure(force: Bool = false) {
        let inputs = AudioDevices.inputDevices()
        let want = MicrophonePolicy.choose(preferredUID: preferredUID, connectedUIDs: inputs.map(\.uid),
                                           systemDefaultUID: AudioDevices.defaultInputUID())
        let sameDevice = want != nil && want == device?.uid
        let sameRate = device.map { AudioDevices.nominalRate($0.id) == deviceRate } ?? false
        if !force, unit != nil, sameDevice, sameRate {
            onDeviceChange?(device, inputs) // the list may still have changed
            return
        }
        let wasRunning = running
        if wasRunning, let unit {
            AudioOutputUnitStop(unit)
            running = false
            // Convert what the old device delivered before the rate can change underneath it.
            let (old, rate, voiced) = state.withLock { s in
                let taken = (s.samples, s.sampleRate, Double(s.voicedFrames) / s.sampleRate)
                s.samples.removeAll(keepingCapacity: true)
                s.voicedFrames = 0
                s.previewed = 0
                s.deviceGeneration += 1
                return taken
            }
            let converted = Self.resample(old, from: rate)
            state.withLock { s in
                s.earlier += converted
                s.earlierVoiced += voiced
                s.timing.deviceChanges += 1
            }
        }
        prepare()
        guard wasRunning, let unit, let device else { return }
        let rate = deviceRate
        state.withLock { s in
            // The new device may run at a higher rate; the room must hold the rest of the take.
            s.samples.reserveCapacity(Self.reservedSamples(rate: rate))
            s.sampleRate = rate
            s.timing.device += " then \(device.name)"
        }
        running = AudioOutputUnitStart(unit) == noErr
    }

    private func installSystemListeners() {
        guard !systemListenersInstalled else { return }
        systemListenersInstalled = true
        for selector in [kAudioHardwarePropertyDevices, kAudioHardwarePropertyDefaultInputDevice] {
            var address = AudioDevices.address(selector)
            AudioObjectAddPropertyListenerBlock(AudioObjectID(kAudioObjectSystemObject), &address, queue) { [weak self] _, _ in
                self?.reconfigure()
            }
        }
    }

    private func watchRate(of id: AudioDeviceID) {
        var address = AudioDevices.address(kAudioDevicePropertyNominalSampleRate)
        let block: AudioObjectPropertyListenerBlock = { [weak self] _, _ in self?.reconfigure() }
        if AudioObjectAddPropertyListenerBlock(id, &address, queue, block) == noErr {
            rateListener = (id, block)
        }
    }

    /// An input-only HAL unit on one device, delivering mono Float32 at the device's own rate.
    private static func makeUnit(for id: AudioDeviceID) -> (unit: AudioUnit, context: RenderContext, rate: Double)? {
        var description = AudioComponentDescription(componentType: kAudioUnitType_Output, componentSubType: kAudioUnitSubType_HALOutput,
                                                    componentManufacturer: kAudioUnitManufacturer_Apple, componentFlags: 0, componentFlagsMask: 0)
        guard let component = AudioComponentFindNext(nil, &description) else { return nil }
        var made: AudioUnit?
        guard AudioComponentInstanceNew(component, &made) == noErr, let unit = made else { return nil }
        func fail() -> (AudioUnit, RenderContext, Double)? {
            AudioComponentInstanceDispose(unit)
            return nil
        }
        var on: UInt32 = 1, off: UInt32 = 0
        var device = id
        let u32 = UInt32(MemoryLayout<UInt32>.size)
        guard AudioUnitSetProperty(unit, kAudioOutputUnitProperty_EnableIO, kAudioUnitScope_Input, 1, &on, u32) == noErr,
              AudioUnitSetProperty(unit, kAudioOutputUnitProperty_EnableIO, kAudioUnitScope_Output, 0, &off, u32) == noErr,
              AudioUnitSetProperty(unit, kAudioOutputUnitProperty_CurrentDevice, kAudioUnitScope_Global, 0,
                                   &device, UInt32(MemoryLayout<AudioDeviceID>.size)) == noErr else { return fail() }

        var hardware = AudioStreamBasicDescription()
        var size = UInt32(MemoryLayout<AudioStreamBasicDescription>.size)
        guard AudioUnitGetProperty(unit, kAudioUnitProperty_StreamFormat, kAudioUnitScope_Input, 1, &hardware, &size) == noErr,
              hardware.mSampleRate > 0, hardware.mChannelsPerFrame > 0 else { return fail() }
        // The device's own rate: the unit only mixes channels down, it never resamples.
        var client = AudioStreamBasicDescription(
            mSampleRate: hardware.mSampleRate, mFormatID: kAudioFormatLinearPCM,
            mFormatFlags: kAudioFormatFlagIsFloat | kAudioFormatFlagIsPacked | kAudioFormatFlagIsNonInterleaved,
            mBytesPerPacket: 4, mFramesPerPacket: 1, mBytesPerFrame: 4, mChannelsPerFrame: 1, mBitsPerChannel: 32, mReserved: 0)
        var maxFrames = UInt32(RenderContext.capacity)
        guard AudioUnitSetProperty(unit, kAudioUnitProperty_StreamFormat, kAudioUnitScope_Output, 1, &client, size) == noErr,
              AudioUnitSetProperty(unit, kAudioUnitProperty_MaximumFramesPerSlice, kAudioUnitScope_Global, 0, &maxFrames, u32) == noErr
        else { return fail() }

        let context = RenderContext(unit: unit)
        var callback = AURenderCallbackStruct(inputProc: RenderContext.inputProc,
                                              inputProcRefCon: Unmanaged.passUnretained(context).toOpaque())
        guard AudioUnitSetProperty(unit, kAudioOutputUnitProperty_SetInputCallback, kAudioUnitScope_Global, 0,
                                   &callback, UInt32(MemoryLayout<AURenderCallbackStruct>.size)) == noErr,
              AudioUnitInitialize(unit) == noErr else { return fail() }
        return (unit, context, hardware.mSampleRate)
    }

    /// Converts mono samples to 16 kHz with AVAudioConverter (high quality, a few ms for 30 s).
    static func resample(_ samples: [Float], from rate: Double) -> [Float] {
        let target = Double(16_000)
        guard !samples.isEmpty else { return [] }
        if rate == target { return samples }
        let inFormat = AVAudioFormat(standardFormatWithSampleRate: rate, channels: 1)!
        let outFormat = AVAudioFormat(standardFormatWithSampleRate: target, channels: 1)!
        guard let converter = AVAudioConverter(from: inFormat, to: outFormat),
              let input = AVAudioPCMBuffer(pcmFormat: inFormat, frameCapacity: AVAudioFrameCount(samples.count)) else { return [] }
        input.frameLength = AVAudioFrameCount(samples.count)
        samples.withUnsafeBufferPointer { input.floatChannelData![0].update(from: $0.baseAddress!, count: samples.count) }
        let capacity = AVAudioFrameCount(Double(samples.count) * target / rate) + 1024
        guard let output = AVAudioPCMBuffer(pcmFormat: outFormat, frameCapacity: capacity) else { return [] }
        var consumed = false
        var error: NSError?
        converter.convert(to: output, error: &error) { _, status in
            if consumed { status.pointee = .endOfStream; return nil }
            consumed = true
            status.pointee = .haveData
            return input
        }
        return Array(UnsafeBufferPointer(start: output.floatChannelData![0], count: Int(output.frameLength)))
    }
}

/// What the real-time input callback needs: the unit to pull audio from, a buffer to pull it
/// into, and the shared capture state. One per unit; it lives as long as the unit.
private final class RenderContext: @unchecked Sendable {
    /// Largest slice the unit is allowed to deliver (set as its maximum frames per slice).
    static let capacity = 8192

    let unit: AudioUnit
    let buffer = UnsafeMutablePointer<Float>.allocate(capacity: RenderContext.capacity)
    var state: OSAllocatedUnfairLock<AudioRecorder.Capture>?

    init(unit: AudioUnit) { self.unit = unit }
    deinit { buffer.deallocate() }

    static let inputProc: AURenderCallback = { refCon, flags, timeStamp, bus, frames, _ in
        let context = Unmanaged<RenderContext>.fromOpaque(refCon).takeUnretainedValue()
        guard Int(frames) <= capacity else { return kAudioUnitErr_TooManyFramesToProcess }
        var list = AudioBufferList(mNumberBuffers: 1,
                                   mBuffers: AudioBuffer(mNumberChannels: 1, mDataByteSize: frames * 4, mData: context.buffer))
        let status = AudioUnitRender(context.unit, flags, timeStamp, bus, frames, &list)
        context.receive(frames: Int(frames), status: status)
        return noErr
    }

    /// Runs on the real-time audio thread: copy samples, measure the level, note the first audio.
    /// Never allocates: the room for a whole take is reserved when it starts, and audio beyond
    /// that room (only possible past the length cap) is dropped rather than grown into.
    private func receive(frames: Int, status: OSStatus) {
        let now = CACurrentMediaTime()
        let samples = UnsafeBufferPointer(start: buffer, count: frames)
        var sum: Float = 0
        var nonZero = false
        for s in samples {
            sum += s * s
            if s != 0 { nonZero = true }
        }
        let db = LevelMeter.decibels(rms: (sum / Float(max(frames, 1))).squareRoot())
        // Unchecked: the buffer pointer is only used inside the lock, on this thread.
        let flowed: (Int, @Sendable (Int) -> Void)? = state?.withLockUnchecked { s in
            guard s.active else { return nil }
            if s.timing.firstBuffer == 0 { s.timing.firstBuffer = now }
            guard status == noErr else {
                s.timing.renderErrors += 1
                return nil
            }
            guard AudioRecorder.appendReserved(samples, to: &s.samples) else { return nil }
            if db > LevelMeter.silenceDecibels {
                s.voicedFrames += frames
                if s.timing.firstVoice == 0 { s.timing.firstVoice = now }
            }
            // The zeros a device delivers before its audio starts would only drag the numbers down.
            if nonZero || s.timing.flowing != 0 { s.levels.add(decibels: db) }
            guard nonZero, s.timing.flowing == 0 else { return nil }
            s.timing.flowing = now
            return s.onFlowing.map { (s.session, $0) }
        } ?? nil
        // Once per dictation, outside the lock.
        if let (session, notify) = flowed { notify(session) }
    }
}

/// Input devices from Core Audio.
package enum AudioDevices {
    package struct Device: Identifiable, Hashable, Sendable {
        package let id: AudioDeviceID
        package let uid: String
        package let name: String
        /// "Built-in", "Bluetooth", "USB" and so on, for the settings line and the timing log.
        package let transport: String
    }

    package static func inputDevices() -> [Device] {
        allDeviceIDs().compactMap { id in
            guard inputChannels(id) > 0, let uid = string(id, kAudioDevicePropertyDeviceUID),
                  let name = string(id, kAudioObjectPropertyName) else { return nil }
            return Device(id: id, uid: uid, name: name, transport: transport(id))
        }
    }

    static func defaultInputUID() -> String? {
        var id = AudioDeviceID(0)
        var size = UInt32(MemoryLayout<AudioDeviceID>.size)
        var address = address(kAudioHardwarePropertyDefaultInputDevice)
        let status = AudioObjectGetPropertyData(AudioObjectID(kAudioObjectSystemObject), &address, 0, nil, &size, &id)
        guard status == noErr, id != 0 else { return nil }
        return string(id, kAudioDevicePropertyDeviceUID)
    }

    static func nominalRate(_ id: AudioDeviceID) -> Double {
        var rate = Float64(0)
        var size = UInt32(MemoryLayout<Float64>.size)
        var address = address(kAudioDevicePropertyNominalSampleRate)
        return AudioObjectGetPropertyData(id, &address, 0, nil, &size, &rate) == noErr ? rate : 0
    }

    package static func address(_ selector: AudioObjectPropertySelector,
                        scope: AudioObjectPropertyScope = kAudioObjectPropertyScopeGlobal) -> AudioObjectPropertyAddress {
        AudioObjectPropertyAddress(mSelector: selector, mScope: scope, mElement: kAudioObjectPropertyElementMain)
    }

    private static func transport(_ id: AudioDeviceID) -> String {
        var value = UInt32(0)
        var size = UInt32(MemoryLayout<UInt32>.size)
        var address = address(kAudioDevicePropertyTransportType)
        guard AudioObjectGetPropertyData(id, &address, 0, nil, &size, &value) == noErr else { return "Unknown" }
        switch value {
        case kAudioDeviceTransportTypeBuiltIn: return "Built-in"
        case kAudioDeviceTransportTypeBluetooth, kAudioDeviceTransportTypeBluetoothLE: return "Bluetooth"
        case kAudioDeviceTransportTypeUSB: return "USB"
        case kAudioDeviceTransportTypeVirtual: return "Virtual"
        case kAudioDeviceTransportTypeAggregate: return "Aggregate"
        case kAudioDeviceTransportTypeContinuityCaptureWired, kAudioDeviceTransportTypeContinuityCaptureWireless: return "iPhone"
        default: return "Other"
        }
    }

    private static func allDeviceIDs() -> [AudioDeviceID] {
        var address = address(kAudioHardwarePropertyDevices)
        var size: UInt32 = 0
        guard AudioObjectGetPropertyDataSize(AudioObjectID(kAudioObjectSystemObject), &address, 0, nil, &size) == noErr else { return [] }
        var ids = [AudioDeviceID](repeating: 0, count: Int(size) / MemoryLayout<AudioDeviceID>.size)
        guard AudioObjectGetPropertyData(AudioObjectID(kAudioObjectSystemObject), &address, 0, nil, &size, &ids) == noErr else { return [] }
        return ids
    }

    private static func inputChannels(_ id: AudioDeviceID) -> Int {
        var address = address(kAudioDevicePropertyStreamConfiguration, scope: kAudioDevicePropertyScopeInput)
        var size: UInt32 = 0
        guard AudioObjectGetPropertyDataSize(id, &address, 0, nil, &size) == noErr, size > 0 else { return 0 }
        let raw = UnsafeMutableRawPointer.allocate(byteCount: Int(size), alignment: MemoryLayout<AudioBufferList>.alignment)
        defer { raw.deallocate() }
        guard AudioObjectGetPropertyData(id, &address, 0, nil, &size, raw) == noErr else { return 0 }
        let list = UnsafeMutableAudioBufferListPointer(raw.assumingMemoryBound(to: AudioBufferList.self))
        return list.reduce(0) { $0 + Int($1.mNumberChannels) }
    }

    private static func string(_ id: AudioDeviceID, _ selector: AudioObjectPropertySelector) -> String? {
        var address = address(selector)
        var value: Unmanaged<CFString>?
        var size = UInt32(MemoryLayout<Unmanaged<CFString>?>.size)
        guard AudioObjectGetPropertyData(id, &address, 0, nil, &size, &value) == noErr, let value else { return nil }
        return value.takeRetainedValue() as String
    }
}
