// Test list, written before the code:
// - levels map to heights: 0 is the resting height, 1 the maximum, linear between
// - heights are not snapped: a level between two pixels gives a height between two pixels
// - the tallest bar leaves clear padding inside the pill

import Testing
@testable import DictationApp

struct PillBarsTests {
    @Test func levelsMapToHeights() {
        #expect(PillBars.heights(levels: [0, 0.5, 1]) == [PillMetrics.minBarHeight, (PillMetrics.minBarHeight + PillMetrics.maxBarHeight) / 2, PillMetrics.maxBarHeight])
    }

    @Test func heightsAreContinuous() {
        let height = PillBars.heights(levels: [0.33])[0]
        #expect(height != height.rounded())
        #expect(abs(height - (PillMetrics.minBarHeight + 0.33 * (PillMetrics.maxBarHeight - PillMetrics.minBarHeight))) < 1e-9)
    }

    @Test func tallestBarKeepsPadding() {
        // At least 8 pt above and below.
        #expect((PillMetrics.size.height - PillMetrics.maxBarHeight) / 2 >= 8)
    }
}
