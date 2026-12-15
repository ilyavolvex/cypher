import AppKit
import DictationCore
import QuartzCore

/// Geometry of the previous recording pill (88 x 40, seven bars, no mark). The app no longer
/// shows it; it stays here because the `motion` and `screens` renders draw it as their reference.
/// The pill the app shows is `PillMetrics` and `PillArt` in the app module.
struct PillStyle {
    var width: CGFloat
    var height: CGFloat
    /// Distance above the Dock (or the bottom edge when the Dock is hidden or in full screen).
    var bottomGap: CGFloat
    var barWidth: CGFloat = 3
    var barGap: CGFloat = 4
    /// Smallest bar height; the silent dots.
    var restHeight: CGFloat

    static let baseline = PillStyle(width: 88, height: 40, bottomGap: 14, restHeight: 2)
    static let proposal = PillStyle(width: 72, height: 30, bottomGap: 12, restHeight: 3)
}

/// The previous pill's view (see `PillStyle`). The bars inside the pill, drawn with plain layers: no shadow, no gradient, no fading.
/// Heights arrive already snapped to whole device pixels; x and width are whole points, so every
/// edge stays crisp while the bars move.
final class PillView: NSView {
    let style: PillStyle
    private var bars: [CALayer] = []
    private(set) var heights: [Double] = Array(repeating: Build11LevelMeter.minHeight, count: Build11LevelMeter.barCount)

    init(style: PillStyle) {
        self.style = style
        super.init(frame: NSRect(x: 0, y: 0, width: style.width, height: style.height))
        wantsLayer = true
        layer?.backgroundColor = NSColor.black.cgColor
        layer?.cornerRadius = style.height / 2
        layer?.cornerCurve = .continuous
        for _ in 0..<Build11LevelMeter.barCount {
            let bar = CALayer()
            bar.backgroundColor = NSColor.white.cgColor
            bar.cornerRadius = style.barWidth / 2
            layer?.addSublayer(bar)
            bars.append(bar)
        }
        apply(heights, scale: 2)
    }

    required init?(coder: NSCoder) { fatalError() }

    func apply(_ newHeights: [Double], scale: CGFloat) {
        heights = newHeights
        let total = CGFloat(bars.count) * style.barWidth + CGFloat(bars.count - 1) * style.barGap
        var x = ((style.width - total) / 2).rounded()
        CATransaction.begin()
        CATransaction.setDisableActions(true) // the meter does the motion; layers must not add their own
        for (bar, h) in zip(bars, newHeights) {
            let height = max(CGFloat(h), style.restHeight)
            // Centre vertically, then snap the bottom edge to a device pixel.
            let y = (((style.height - height) / 2) * scale).rounded(.down) / scale
            bar.contentsScale = scale
            bar.frame = CGRect(x: x, y: y, width: style.barWidth, height: height)
            bar.cornerRadius = min(style.barWidth, height) / 2
            x += style.barWidth + style.barGap
        }
        CATransaction.commit()
    }
}
