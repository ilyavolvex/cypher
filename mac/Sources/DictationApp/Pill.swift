import AppKit
import Carbon.HIToolbox
import DictationCore
import QuartzCore

/// Geometry of the recording pill, in points. The paddings, the mark size and the bar width and
/// pitch are whole points so that every vertical edge is a pixel edge on a 1x display. Do not
/// tune by eye; render the proof sheet (`RenderScreens pillv4`) and look at the pixels.
package enum PillMetrics {
    /// Width follows from the content: 12 padding, 18 mark, 8 gap, 45 of bars, 12 padding.
    package static let size = CGSize(width: 95, height: 38)
    /// Not a capsule: a tight corner sits better next to the angular mark. 8, 10 and 12 were
    /// rendered side by side (the options sheet of `RenderScreens pillv4`).
    package static let cornerRadius: CGFloat = 10
    /// Bottom edge of the pill above the Dock (or the screen bottom when the Dock is hidden).
    static let bottomGap: CGFloat = 33
    /// Transparent room around the pill inside its window, so the soft shadow is not clipped.
    package static let margin: CGFloat = 10

    /// The mark is an 18 pt square, 12 pt from the left edge and centred vertically.
    static let markOrigin = CGPoint(x: 12, y: 10)
    package static let markSize: CGFloat = 18
    /// Small-size cut of the mark. The master artwork has a ring 3.8 pt thick
    /// and gaps of 0.6 pt at this size, which close up into a blob on a 1x display. Here the
    /// ring is a whole 4 pt, so the straight segments end on pixel edges, and the gaps are wide
    /// enough that all seven segments stay separate.
    static let markRing: CGFloat = 4
    static let markGap: CGFloat = 1.5

    /// Seven bars, one for each segment of the mark, 3 pt wide on a 7 pt pitch. The first starts
    /// 8 pt after the mark and the last ends 12 pt before the right edge, the same padding the
    /// mark has on the left.
    static let barCount = LevelMeter.barCount
    static let barsX: CGFloat = 38
    static let barWidth: CGFloat = 3
    static let barPitch: CGFloat = 7
    package static let minBarHeight = 4.0
    /// 16 and 20 were compared side by side in renders. At 20 a
    /// full bar stands 1 pt above and below the mark and 9 pt clear of the pill's edges, and a
    /// syllable has 16 pt to move in.
    package static let maxBarHeight = 20.0

    /// Fixed left edge of bar `index`. Only heights and brightness ever change, never x.
    static func barX(_ index: Int) -> CGFloat { barsX + CGFloat(index) * barPitch }
}

/// What the pill shows.
package enum PillContent: Equatable {
    /// Recording: bar heights in points, left to right. The mark is plain white.
    case bars([Double])
    /// Processing: the bars rest, dimmed, and a bright point travels around the mark. `wave` is
    /// its position in segments along the stroke of the C (fractional; 0 is the first segment,
    /// 7 is the opening, 8 is the first segment again).
    case processing(wave: Double)
    /// Starting: the key is held but the microphone has not delivered audio yet, as
    /// when a Bluetooth headset wakes up. Mark and bars rest at the dimmed level and nothing
    /// moves, so the pill is there at once and visibly not listening yet.
    case starting

    package static let resting = PillContent.bars(Array(repeating: PillMetrics.minBarHeight, count: PillMetrics.barCount))
}

/// Draws the whole pill with Core Graphics. The app's view and the development renderer both
/// call this, so the proof sheets show exactly the pixels the app puts on screen.
package enum PillArt {
    /// Near black, opaque.
    package static let fill = gray(13.0 / 255)

    /// A neutral sRGB colour. Not a device gray: that is converted on the way to the screen and
    /// comes out a couple of steps lighter than asked for.
    private static func gray(_ white: CGFloat, alpha: CGFloat = 1) -> CGColor {
        CGColor(srgbRed: white, green: white, blue: white, alpha: alpha)
    }

    /// Edge brightness as white alpha, top to bottom: brightest along the top, settling to a
    /// faint hairline from 15 pt down.
    private static let edgeStops: [(depth: CGFloat, alpha: CGFloat)] = [(0, 0.18), (4, 0.17), (12, 0.11), (15, 0.066), (38, 0.066)]

    /// Processing brightness: the level of everything at rest, how much the travelling point
    /// adds at its centre, and how many segments it reaches to either side. With a reach of 2
    /// one segment is white, its two neighbours are half way, and the rest are at rest; a hard
    /// single lit segment would read as a stepping spinner.
    static let restAlpha = 0.35
    static let peakAlpha = 0.65
    static let waveReach = 2.0
    /// Segments the bright point travels per second. The ring has eight positions (seven
    /// segments and the opening), so one lap takes a second.
    package static let waveSpeed = 8.0
    static let ringPositions = 8.0

    /// Where the bright point is this long after processing began. It starts on the first
    /// segment so even a very short wait shows a lit mark, and passes through the opening of the
    /// C between laps, which gives the loop its beat without a jump.
    package static func wave(after seconds: Double) -> Double {
        (seconds * waveSpeed).truncatingRemainder(dividingBy: ringPositions)
    }

    /// Brightness of one segment: the resting level plus a triangle that peaks where the wave
    /// is. Distance is measured around the ring, so the point leaving the last segment is
    /// already arriving at the first.
    static func segmentAlpha(index: Int, wave: Double) -> Double {
        let apart = abs(Double(index) - wave).truncatingRemainder(dividingBy: ringPositions)
        let distance = min(apart, ringPositions - apart)
        return restAlpha + peakAlpha * max(0, 1 - distance / waveReach)
    }

    /// The seven segments of the Cypher mark, each as its own path, in a square of `size` points
    /// with y pointing up. They come in the order a C is written: from the upper end of the
    /// opening, over the top, down the left side and around to the lower end.
    ///
    /// The mark is an octagonal ring whose eighth side, on the right, is left out. A segment is
    /// one side of the ring, cut back at both ends by half a gap measured across the gap.
    package static func markSegments(size: CGFloat, ring: CGFloat = PillMetrics.markRing, gap: CGFloat = PillMetrics.markGap) -> [CGPath] {
        (1...7).map { segment(position: $0, size: size, ring: ring, gap: gap) }
    }

    /// The sign of a take locked hands free: the eighth side, which fills the opening and closes
    /// the ring. Cut exactly like the seven, so the closed mark is an even octagon of eight
    /// segments. Static, in the space the mark already has: the pill keeps its size and layout.
    package static func lockSegment(size: CGFloat, ring: CGFloat = PillMetrics.markRing, gap: CGFloat = PillMetrics.markGap) -> CGPath {
        segment(position: 0, size: size, ring: ring, gap: gap)
    }

    /// One side of the octagonal ring; position 0 points right, at the opening, and each step
    /// turns an eighth of a circle anticlockwise.
    private static func segment(position: Int, size: CGFloat, ring: CGFloat, gap: CGFloat) -> CGPath {
        let outer = size / 2, inner = outer - ring
        let half = CGFloat.pi / 8
        // Half the length of a side at apothem 1, and the cut along the side that leaves half a gap.
        let side = tan(half), cut = gap / 2 / cos(half)
        // Built pointing right (the side the opening is on), then turned to its position.
        let points = [
            CGPoint(x: outer, y: -(outer * side - cut)), CGPoint(x: outer, y: outer * side - cut),
            CGPoint(x: inner, y: inner * side - cut), CGPoint(x: inner, y: -(inner * side - cut)),
        ]
        let turn = CGAffineTransform(translationX: outer, y: outer).rotated(by: CGFloat(position) * .pi / 4)
        let path = CGMutablePath()
        path.addLines(between: points, transform: turn)
        path.closeSubpath()
        return path
    }

    /// Draws the pill with its bottom left corner at the origin of `context` (y pointing up).
    /// `scale` is device pixels per point. `radius` is only passed by the renderer's option sheet.
    /// `locked`: the take records hands free; the mark closes its ring (not while processing).
    package static func draw(_ content: PillContent, in context: CGContext, scale: CGFloat, radius: CGFloat = PillMetrics.cornerRadius,
                             locked: Bool = false) {
        let size = PillMetrics.size
        drawPlate(in: context, size: size, radius: radius)

        // While processing, the bars rest at the dimmed level and only the mark moves.
        var wave: Double?
        // Starting: everything at the resting level, nothing lit.
        var dimmed = false
        var heights = Array(repeating: PillMetrics.minBarHeight, count: PillMetrics.barCount)
        switch content {
        case .bars(let given): heights = given
        case .processing(let position): wave = position
        case .starting: dimmed = true
        }

        context.saveGState()
        context.translateBy(x: PillMetrics.markOrigin.x, y: PillMetrics.markOrigin.y)
        for (index, segment) in markSegments(size: PillMetrics.markSize).enumerated() {
            context.setFillColor(gray(1, alpha: CGFloat(wave.map { segmentAlpha(index: index, wave: $0) } ?? (dimmed ? restAlpha : 1))))
            context.addPath(segment)
            context.fillPath()
        }
        if locked, wave == nil {
            context.setFillColor(gray(1, alpha: dimmed ? CGFloat(restAlpha) : 1))
            context.addPath(lockSegment(size: PillMetrics.markSize))
            context.fillPath()
        }
        context.restoreGState()

        context.setFillColor(gray(1, alpha: wave == nil && !dimmed ? 1 : CGFloat(restAlpha)))
        for (index, height) in heights.prefix(PillMetrics.barCount).enumerated() {
            let h = CGFloat(height)
            // Heights are fractional while the bars move (see `PillBars`); both ends are the
            // same distance from the centre line and are drawn antialiased.
            let bar = CGRect(x: PillMetrics.barX(index), y: (size.height - h) / 2, width: PillMetrics.barWidth, height: h)
            let cap = min(bar.width, bar.height) / 2
            context.addPath(CGPath(roundedRect: bar, cornerWidth: cap, cornerHeight: cap, transform: nil))
            context.fillPath()
        }
    }

    /// The pill's surface at any size, bottom left corner at the origin: shadow, near black fill
    /// and the hairline edge. The live text panel is drawn on the same surface.
    package static func drawPlate(in context: CGContext, size: CGSize, radius: CGFloat) {
        let rect = CGRect(origin: .zero, size: size)

        drawShadow(in: context, size: size, radius: radius)
        context.setFillColor(fill)
        context.addPath(CGPath(roundedRect: rect, cornerWidth: radius, cornerHeight: radius, transform: nil))
        context.fillPath()

        // The edge: a 1 pt ring just inside the outline, filled with the vertical gradient. The
        // stops are depths in points, so a taller surface keeps the pill's edge at its top and the
        // faint hairline below.
        context.saveGState()
        context.addPath(CGPath(roundedRect: rect, cornerWidth: radius, cornerHeight: radius, transform: nil))
        context.addPath(CGPath(roundedRect: rect.insetBy(dx: 1, dy: 1), cornerWidth: radius - 1, cornerHeight: radius - 1, transform: nil))
        context.clip(using: .evenOdd)
        let colors = edgeStops.map { gray(1, alpha: $0.alpha) } as CFArray
        let locations = edgeStops.map { min($0.depth / size.height, 1) }
        let gradient = CGGradient(colorsSpace: CGColorSpace(name: CGColorSpace.sRGB), colors: colors, locations: locations)!
        context.drawLinearGradient(gradient, start: CGPoint(x: 0, y: size.height), end: .zero, options: [])
        context.restoreGState()
    }

    /// The soft shadow under the pill, built from stacked outlines instead of a Core Graphics
    /// shadow: that one is specified in device space, so it would come out at a different size in
    /// the window (points) and in the renderer's bitmaps (pixels). 2 pt down, a blur of about
    /// 2 pt sigma, 0.65 black at full strength.
    private static func drawShadow(in context: CGContext, size: CGSize, radius: CGFloat) {
        let strength = 0.65, sigma = 2.0, drop: CGFloat = 2
        // Normal distribution quantiles for 12 equal steps, widest outline first.
        let quantiles = [1.732, 1.150, 0.812, 0.549, 0.319, 0.105, -0.105, -0.319, -0.549, -0.812, -1.150, -1.732]
        let base = CGRect(origin: CGPoint(x: 0, y: -drop), size: size)
        for (step, quantile) in quantiles.enumerated() {
            // Each outline adds what is needed to reach an even share of the full strength.
            let before = strength * Double(step) / Double(quantiles.count)
            let after = strength * Double(step + 1) / Double(quantiles.count)
            let grow = CGFloat(quantile * sigma)
            context.setFillColor(gray(0, alpha: CGFloat((after - before) / (1 - before))))
            context.addPath(CGPath(roundedRect: base.insetBy(dx: -grow, dy: -grow), cornerWidth: radius + grow, cornerHeight: radius + grow, transform: nil))
            context.fillPath()
        }
    }
}

/// Turns the level meter's output into the seven bar heights.
///
/// Heights are not snapped to pixels. A bar grows from the vertical centre, so a snapped bar
/// changes by two pixels at a time on a 1x display, and that stepping is what makes moving bars
/// look like twitching pixels. With fractional heights the antialiased ends glide. Only the
/// heights are fractional: x positions and widths stay whole points, so nothing moves sideways.
package enum PillBars {
    /// Heights in points for the meter's levels (0 at rest, 1 at full height).
    package static func heights(levels: [Double]) -> [Double] {
        levels.map { PillMetrics.minBarHeight + $0 * (PillMetrics.maxBarHeight - PillMetrics.minBarHeight) }
    }
}

/// The pill as a view: one drawing pass, no sublayers, so nothing can animate on its own.
package final class RecordingPillView: NSView {
    package var content = PillContent.resting {
        didSet { if content != oldValue { needsDisplay = true } }
    }
    /// The take records hands free (double-tap): the mark's ring is closed.
    package var locked = false {
        didSet { if locked != oldValue { needsDisplay = true } }
    }

    package init() {
        let m = PillMetrics.margin
        super.init(frame: NSRect(x: 0, y: 0, width: PillMetrics.size.width + 2 * m, height: PillMetrics.size.height + 2 * m))
    }

    package required init?(coder: NSCoder) { fatalError() }

    package override var isOpaque: Bool { false }

    package override func draw(_ dirtyRect: NSRect) {
        guard let context = NSGraphicsContext.current?.cgContext else { return }
        context.translateBy(x: PillMetrics.margin, y: PillMetrics.margin)
        PillArt.draw(content, in: context, scale: window?.backingScaleFactor ?? 2, locked: locked)
    }
}

/// A borderless panel that never takes focus and lets clicks through. It shows the bars while
/// recording and the travelling mark from key up until the text is pasted.
@MainActor
package final class PillPanel {
    private enum Phase: Equatable {
        case hidden
        /// Key held, microphone not delivering audio yet.
        case starting
        case recording
        /// Waiting for the text of the dictation with this number.
        case processing(dictation: Int)
    }

    private let panel: NSPanel
    private let view = RecordingPillView()
    private var phase = Phase.hidden
    private var meter = LevelMeter()
    /// Where the last dictation left the meter's windows. The next one starts from them, so its
    /// first word is already drawn at the right size. Not saved: a guess is fine after a launch.
    private var windows = LevelMeter.Windows.typical
    private var displayLink: CADisplayLink?
    private var lastTick: CFTimeInterval = 0
    private var processingSince: CFTimeInterval = 0
    /// An earlier dictation still being transcribed while a newer recording took the pill over.
    /// If the newer one ends without text of its own (released early, cancelled, a chord), the
    /// pill goes back to showing this one instead of vanishing while it is still on its way.
    private var background: (dictation: Int, since: CFTimeInterval)?
    /// Supplies the audio captured since the previous frame.
    var audioSource: (() -> (samples: [Float], sampleRate: Double)?)?
    /// The live text above the pill. Made on first use, so with the switch off it never exists.
    private var liveText: LiveTextPanel?

    /// The take on screen records hands free. Shown while recording and starting; the processing
    /// mark ignores it.
    var locked: Bool {
        get { view.locked }
        set { view.locked = newValue }
    }

    init() {
        panel = NSPanel(contentRect: view.frame, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: true)
        panel.contentView = view
        panel.isOpaque = false
        panel.backgroundColor = .clear
        // The window shadow would follow the square window; the pill draws its own.
        panel.hasShadow = false
        panel.ignoresMouseEvents = true
        panel.isReleasedWhenClosed = false
        panel.hidesOnDeactivate = false
        // Above normal windows and full-screen apps, on every Space, never in the window cycle.
        panel.level = .statusBar
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        panel.animationBehavior = .none
    }

    /// Shows the pill with the bars. Also takes over a pill that is still processing the
    /// previous dictation, so a new recording is never hidden behind an old one.
    func show() {
        keepProcessingInBackground()
        // Text of an earlier take that is still on its way to the paste belongs to that take.
        if phase != .recording { liveText?.hide(immediately: true) }
        phase = .recording
        meter = LevelMeter(windows: windows)
        view.content = .bars(PillBars.heights(levels: meter.levels))
        present()
        lastTick = CACurrentMediaTime()
        startDisplayLink()
    }

    private func startDisplayLink() {
        guard displayLink == nil else { return }
        let link = view.displayLink(target: self, selector: #selector(frame(_:)))
        link.add(to: .main, forMode: .common)
        displayLink = link
    }

    private func keepProcessingInBackground() {
        if case .processing(let dictation) = phase { background = (dictation, processingSince) }
    }

    /// Key released, text on its way: the bars rest and the mark starts to travel. Only drawing
    /// changes here, so this adds nothing to the time between release and paste.
    func showProcessing(dictation: Int) {
        guard phase == .recording else { return }
        phase = .processing(dictation: dictation)
        processingSince = CACurrentMediaTime()
        view.content = .processing(wave: 0)
    }

    /// The dictation is done (pasted, empty or failed): the pill goes at once. Does nothing when
    /// the pill has moved on to a newer dictation in the meantime.
    func endProcessing(dictation: Int) {
        if background?.dictation == dictation { background = nil }
        guard phase == .processing(dictation: dictation) else { return }
        hide()
    }

    /// Hides the pill, or goes back to an earlier dictation that is still processing. The short
    /// fade starts at once, so it still goes in the same moment the text arrives. `immediately`
    /// skips the fade, for a chord: the pill was a mistake and must not linger.
    func hide(immediately: Bool = false) {
        // The live text goes with the take it belongs to, in the same moment as the pill.
        liveText?.hide(immediately: immediately)
        if let background {
            self.background = nil
            phase = .processing(dictation: background.dictation)
            processingSince = background.since
            view.content = .processing(wave: PillArt.wave(after: CACurrentMediaTime() - background.since))
            present()
            startDisplayLink()
            return
        }
        phase = .hidden
        displayLink?.invalidate()
        displayLink = nil
        dismiss(immediately: immediately)
    }

    /// Shows the take's text so far above the pill (live text switch on). Only while this take
    /// is recording; after key up the last text stays until the pill goes.
    func showLiveText(_ display: LiveTextState.Display) {
        guard phase == .recording, panel.isVisible, !display.isEmpty else { return }
        let text = liveText ?? LiveTextPanel()
        liveText = text
        let m = PillMetrics.margin
        text.show(display, abovePill: panel.frame.insetBy(dx: m, dy: m))
    }

    /// Takes the live text away while the pill stays (secure input came on mid-take).
    func hideLiveText() {
        liveText?.hide(immediately: true)
    }

    // MARK: Starting state, entry and exit
    // Kept apart from the drawing and the bar motion above: these only decide when the panel is
    // on screen and how it arrives and leaves.

    /// Entry and exit lengths in seconds. Opacity only: the pill never moves, so the fades are
    /// the same with Reduce Motion on.
    private static let fadeIn = 0.12, fadeOut = 0.09
    /// Counts presentations and dismissals, so a fade out that was overtaken by a new recording
    /// does not take the panel off screen.
    private var presentation = 0

    /// Shows the pill at once in its dimmed, still state while the microphone is not delivering
    /// audio yet. `show()` switches it to the live bars when audio flows. No display link: nothing
    /// in this state moves.
    func showStarting() {
        guard phase != .recording else { return }
        keepProcessingInBackground()
        liveText?.hide(immediately: true)
        phase = .starting
        view.content = .starting
        present()
    }

    /// Puts the panel on screen with a quick fade. A panel that is already fully up (taking over
    /// from the previous dictation, or the starting state turning live) just stays.
    private func present() {
        presentation += 1
        panel.setFrameOrigin(Self.origin(on: Self.activeScreen()))
        if panel.isVisible, panel.alphaValue == 1 { return }
        if !panel.isVisible { panel.alphaValue = 0 }
        panel.orderFrontRegardless()
        NSAnimationContext.runAnimationGroup { context in
            context.duration = Self.fadeIn
            context.timingFunction = CAMediaTimingFunction(name: .easeOut)
            panel.animator().alphaValue = 1
        }
    }

    private func dismiss(immediately: Bool = false) {
        presentation += 1
        let current = presentation
        guard panel.isVisible else { return }
        if immediately {
            panel.alphaValue = 0
            panel.orderOut(nil)
            return
        }
        Task { [panel] in
            await NSAnimationContext.runAnimationGroup { context in
                context.duration = Self.fadeOut
                panel.animator().alphaValue = 0
            }
            if self.presentation == current { panel.orderOut(nil) }
        }
    }

    @objc private func frame(_ link: CADisplayLink) {
        let now = CACurrentMediaTime()
        switch phase {
        case .hidden, .starting:
            break
        case .recording:
            if let audio = audioSource?() { meter.input(samples: audio.samples, sampleRate: audio.sampleRate) }
            meter.tick(dt: now - lastTick)
            windows = meter.windows
            view.content = .bars(PillBars.heights(levels: meter.levels))
            // A password context can begin between two preview ticks: the text goes at the next frame.
            if let liveText, liveText.isVisible, SecureInputCheck.isPasswordContext() { liveText.hide(immediately: true) }
        case .processing:
            view.content = .processing(wave: PillArt.wave(after: now - processingSince))
        }
        lastTick = now
    }

    /// The screen with keyboard focus; the one the user is looking at.
    static func activeScreen() -> NSScreen? {
        NSScreen.main ?? NSScreen.screens.first
    }

    /// Window origin that puts the pill at the bottom centre of the usable area: above the Dock
    /// wherever it is, and near the bottom edge when the Dock is hidden or an app is in full screen.
    static func origin(on screen: NSScreen?) -> NSPoint {
        guard let screen else { return .zero }
        return origin(in: screen.visibleFrame)
    }

    /// The same for a screen's usable area, so the renderer can place the pill on any screen size.
    nonisolated package static func origin(in area: NSRect) -> NSPoint {
        // The window is larger than the pill by the shadow margin on every side.
        let x = (area.midX - PillMetrics.size.width / 2).rounded() - PillMetrics.margin
        return NSPoint(x: x, y: (area.minY + PillMetrics.bottomGap).rounded() - PillMetrics.margin)
    }
}
