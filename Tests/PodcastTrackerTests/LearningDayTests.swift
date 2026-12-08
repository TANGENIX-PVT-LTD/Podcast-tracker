import Foundation
import Testing
@testable import PodcastTracker

/// Learning days run 3 am to 3 am IST.
struct LearningDayTests {
    private let calendar: Calendar = { var c = Calendar(identifier: .gregorian); c.timeZone = TimeZone(identifier: "Asia/Kolkata")!; return c }()
    private func at(_ day: Int, _ hour: Int, _ minute: Int = 0) -> Date {
        calendar.date(from: DateComponents(year: 2026, month: 12, day: day, hour: hour, minute: minute))!
    }

    @Test func dayRollsOverAtThreeAM() {
        #expect(LearningCalendar.dateKey(for: at(9, 1, 30), calendar: calendar) == "2026-12-08")
        #expect(LearningCalendar.dateKey(for: at(9, 2, 59), calendar: calendar) == "2026-12-08")
        #expect(LearningCalendar.dateKey(for: at(9, 3, 0), calendar: calendar) == "2026-12-09")
        #expect(LearningCalendar.dateKey(for: at(9, 23, 0), calendar: calendar) == "2026-12-09")
    }

    @Test func keyRoundTripsAndNextStartIsThreeAM() {
        #expect(LearningCalendar.date(from: "2026-12-09", calendar: calendar) == at(9, 3))
        #expect(LearningCalendar.dateKey(for: LearningCalendar.date(from: "2026-12-09", calendar: calendar)!, calendar: calendar) == "2026-12-09")
        #expect(LearningCalendar.nextDayStart(after: at(9, 1), calendar: calendar) == at(9, 3))
        #expect(LearningCalendar.nextDayStart(after: at(9, 15), calendar: calendar) == at(10, 3))
    }

    @Test func weekStartsAtThreeAMNotMidnight() {
        // This Gregorian calendar starts weeks on Sunday; 2026-12-06 is a Sunday.
        #expect(LearningCalendar.weekKey(for: at(6, 2), calendar: calendar) == LearningCalendar.weekKey(for: at(5, 12), calendar: calendar))
        #expect(LearningCalendar.weekKey(for: at(6, 3), calendar: calendar) != LearningCalendar.weekKey(for: at(5, 12), calendar: calendar))
    }
}

struct BlockEditingTests {
    @Test func blockedAppsAndSitesUnlockOnlyAfterTodaysGoal() {
        var state = FocusDayState()
        state.updateGoal(target: 600, localSeconds: 300, owner: nil)
        #expect(state.canEditBlocks == false)
        state.updateGoal(target: 600, localSeconds: 600, owner: nil)
        #expect(state.canEditBlocks)
        #expect(state.remainingSeconds(on: Date().addingTimeInterval(86400)) > 0) // tomorrow starts locked again
    }
}
