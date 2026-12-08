import Foundation

struct DailyLearningActivity: Identifiable, Codable, Hashable, Sendable {
    var dateKey: String
    var watchedSeconds: Double = 0
    var sessions: Int = 0
    var goalMinutes: Double
    var goalCompleted = false
    var xpEarned = 0
    var completedPodcastIDs: Set<UUID> = []
    var xpAwardedMinutes = 0
    var dailyGoalXPAwarded = false
    var weeklyGoalXPAwarded = false

    var id: String { dateKey }
    var qualifiesForStreak: Bool { watchedSeconds >= 300 }
}

struct HabitSettings: Codable, Equatable, Sendable {
    var adaptiveBuildUpEnabled = true
    var currentDailyGoalMinutes: Double = 5
    var startingDailyGoalMinutes: Double = 5
    var targetDailyGoalMinutes: Double = 60
    var buildUpStepMinutes: Double = 1
    var minimumQualifyingSessionMinutes: Double = 5
    var lastEvaluatedWeekKey: String?
    var lastWeeklyGoalAwardKey: String?
}

enum LearningCalendar {
    /// A learning day runs 03:00–03:00 local time (IST), so late-night listening counts toward the day before
    /// and the Focus lock, goals and streaks all reset at 3 am instead of midnight.
    static let dayStartHour = 3

    /// Moves `date` back by the day-start offset so plain calendar math lands on the learning day.
    static func learningDate(_ date: Date, calendar: Calendar = .current) -> Date {
        calendar.date(byAdding: .hour, value: -dayStartHour, to: date) ?? date
    }

    static func dateKey(for date: Date, calendar: Calendar = .current) -> String {
        let components = calendar.dateComponents([.year, .month, .day], from: learningDate(date, calendar: calendar))
        return String(format: "%04d-%02d-%02d", components.year ?? 0, components.month ?? 0, components.day ?? 0)
    }

    static func weekKey(for date: Date, calendar: Calendar = .current) -> String {
        let components = calendar.dateComponents([.yearForWeekOfYear, .weekOfYear], from: learningDate(date, calendar: calendar))
        return String(format: "%04d-W%02d", components.yearForWeekOfYear ?? 0, components.weekOfYear ?? 0)
    }

    /// The moment the learning day `key` starts (03:00 local).
    static func date(from key: String, calendar: Calendar = .current) -> Date? {
        let values = key.split(separator: "-").compactMap { Int($0) }
        guard values.count == 3 else { return nil }
        return calendar.date(from: DateComponents(year: values[0], month: values[1], day: values[2], hour: dayStartHour))
    }

    /// When the next learning day begins.
    static func nextDayStart(after date: Date = Date(), calendar: Calendar = .current) -> Date {
        let start = Self.date(from: dateKey(for: date, calendar: calendar), calendar: calendar) ?? date
        return calendar.date(byAdding: .day, value: 1, to: start) ?? date.addingTimeInterval(86400)
    }
}
