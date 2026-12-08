import Combine
import Foundation

#if os(iOS)
import DeviceActivity
import FamilyControls
import ManagedSettings

@MainActor
final class FocusModeController: ObservableObject {
    static let shared = FocusModeController()
    @Published private(set) var state = FocusSnapshotStore.loadState()
    @Published private(set) var authorization = AuthorizationCenter.shared.authorizationStatus
    @Published var message: String?
    private(set) var justUnlocked = false
    var selection: FamilyActivitySelection { FocusSnapshotStore.loadSelection() }

    func authorize() async {
        do { try await AuthorizationCenter.shared.requestAuthorization(for: .individual); refresh() }
        catch { message = "Screen Time access was not granted. \(error.localizedDescription)"; refresh() }
    }

    func configure(enabled: Bool, selection: FamilyActivitySelection? = nil) {
        guard state.canEditBlocks else { message = "Finish today's goal before changing blocked apps and sites."; return }
        if enabled {
            guard FocusSnapshotStore.authorized else {
                message = "Allow Screen Time access first."; return
            }
            let choice = selection ?? self.selection
            guard !(choice.applicationTokens.isEmpty && choice.webDomainTokens.isEmpty), choice.categoryTokens.isEmpty else {
                message = "Choose individual apps and websites, not whole categories. Leave PodTrackio and playback apps unselected."; return
            }
            do {
                try FocusSnapshotStore.saveSelection(choice)
                try startDailyMonitoring()
            } catch { message = "Could not activate daily blocking: \(error.localizedDescription)"; return }
        } else { DeviceActivityCenter().stopMonitoring([.podtrackioDaily]) }
        guard state.configure(enabled: enabled) else { return }
        persistAndApply()
    }

    func updateGoal(target: Double, localSeconds: Double, sharedSeconds: Double? = nil, owner: String?) {
        let locked = state.isLocked
        let before = state.creditedSeconds
        state.updateGoal(target: target, localSeconds: localSeconds, sharedSeconds: sharedSeconds, owner: owner)
        justUnlocked = locked && !state.isLocked
        if justUnlocked || Int(before / 15) != Int(state.creditedSeconds / 15) { checkpoint() }
    }

    func refresh() {
        authorization = AuthorizationCenter.shared.authorizationStatus
        // Monitoring can be dropped by a reinstall or OS update; without it nothing locks at 3 am.
        // Also re-registers schedules from older builds that still reset at midnight.
        if state.enabled, FocusSnapshotStore.authorized,
           DeviceActivityCenter().schedule(for: .podtrackioDaily)?.intervalStart.hour != LearningCalendar.dayStartHour {
            try? startDailyMonitoring()
        }
        persistAndApply()
    }

    private func startDailyMonitoring() throws {
        try DeviceActivityCenter().startMonitoring(.podtrackioDaily, during: DeviceActivitySchedule(
            intervalStart: DateComponents(hour: LearningCalendar.dayStartHour, minute: 0, second: 0),
            intervalEnd: DateComponents(hour: LearningCalendar.dayStartHour - 1, minute: 59, second: 59), repeats: true))
    }

    func checkpoint() { persistAndApply() }

    private func persistAndApply() {
        do { _ = try FocusSnapshotStore.readState(); try FocusSnapshotStore.saveState(state); FocusSnapshotStore.apply() }
        catch { message = "Focus progress could not be saved: \(error.localizedDescription)" }
    }
}
#else
import AppKit
import UniformTypeIdentifiers

@MainActor
final class FocusModeController: ObservableObject {
    static let shared = FocusModeController()
    @Published private(set) var state: FocusDayState
    @Published var message: String?
    private(set) var justUnlocked = false
    private var observer: NSObjectProtocol?
    private var wakeObserver: NSObjectProtocol?
    private var midnightTimer: Timer?
    private let defaults = UserDefaults.standard
    /// Sites the hard block blocks. YouTube is blocked in browsers only, so PodTrackio can still play it.
    @Published private(set) var blockedSites: [String]
    static let defaultBlockedSites = [
        "youtube.com", "youtu.be", "youtube-nocookie.com",
        "netflix.com", "nflxvideo.net", "nflximg.net", "nflxext.com", "nflxso.net",
        "crunchyroll.com", "hidive.com", "funimation.com",
        "hianime.to", "hianime.nz", "hianime.sx", "hianimez.to", "aniwatch.to", "aniwatchtv.to",
        "9anime.to", "9animetv.to", "aniwave.to", "aniwave.se", "animekai.to", "animekai.bz", "anikai.to",
        "gogoanime3.co", "gogoanime.by", "gogoanime.hu", "anitaku.to", "anitaku.pe", "anitaku.bz",
        "animepahe.ru", "animepahe.com", "animepahe.si", "kaido.to", "zoro.to", "miruro.tv", "miruro.to",
        "kickass-anime.ro", "kaa.mx", "allmanga.to", "allanime.to", "animesuge.to", "animeflv.net",
        "animixplay.to", "yugenanime.tv", "animeheaven.me",
    ]

    private init() {
        state = defaults.data(forKey: "podtrackio.focus.v1").flatMap { try? JSONDecoder().decode(FocusDayState.self, from: $0) } ?? FocusDayState()
        blockedSites = defaults.stringArray(forKey: "podtrackio.hardblock.sites.v1") ?? Self.defaultBlockedSites
        observer = NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didActivateApplicationNotification,
            object: nil, queue: .main) { [weak self] _ in Task { @MainActor in self?.enforce() } }
        wakeObserver = NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didWakeNotification,
            object: nil, queue: .main) { [weak self] _ in Task { @MainActor in self?.refresh() } }
        scheduleMidnightCheck()
    }

    func chooseApps() {
        guard state.canEditBlocks else { message = "Finish today's goal before changing blocked apps."; return }
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.applicationBundle]
        panel.allowsMultipleSelection = true
        panel.directoryURL = URL(fileURLWithPath: "/Applications")
        panel.message = "Add distracting apps. PodTrackio stays available. While you're blocked, the hard block quits them."
        guard panel.runModal() == .OK else { return }
        let bundles = panel.urls.compactMap(Bundle.init(url:)).filter { $0.bundleIdentifier != Bundle.main.bundleIdentifier }
        for bundle in bundles {
            guard let id = bundle.bundleIdentifier, !state.selectedBundleIDs.contains(id) else { continue }
            state.selectedBundleIDs.append(id)
            state.selectedNames.append((bundle.object(forInfoDictionaryKey: "CFBundleDisplayName") as? String)
                ?? (bundle.object(forInfoDictionaryKey: "CFBundleName") as? String) ?? bundle.bundleURL.deletingPathExtension().lastPathComponent)
        }
        checkpoint()
    }

    func removeApp(at index: Int) {
        guard state.canEditBlocks, state.selectedBundleIDs.indices.contains(index) else { return }
        state.selectedBundleIDs.remove(at: index)
        if state.selectedNames.indices.contains(index) { state.selectedNames.remove(at: index) }
        if state.selectedBundleIDs.isEmpty, state.enabled { _ = state.configure(enabled: false) }
        checkpoint()
    }

    /// Accepts "https://www.example.com/path" or "example.com" and stores "example.com".
    func addSite(_ raw: String) {
        guard state.canEditBlocks else { message = "Finish today's goal before changing blocked sites."; return }
        var site = raw.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if let host = URL(string: site.contains("://") ? site : "https://\(site)")?.host() { site = host }
        if site.hasPrefix("www.") { site.removeFirst(4) }
        guard site.contains("."), site.range(of: "^[a-z0-9.-]+$", options: .regularExpression) != nil else {
            message = "Enter a site like netflix.com."; return
        }
        guard !blockedSites.contains(site) else { return }
        blockedSites.append(site); saveSites()
    }

    func removeSite(_ site: String) {
        guard state.canEditBlocks else { return }
        blockedSites.removeAll { $0 == site }; saveSites()
    }

    private func saveSites() {
        message = nil
        defaults.set(blockedSites, forKey: "podtrackio.hardblock.sites.v1")
        publishHardBlockStatus()
    }

    func configure(enabled: Bool) {
        guard state.canEditBlocks else { message = "Finish today's goal before changing Focus Mode."; return }
        guard !enabled || !state.selectedBundleIDs.isEmpty else { message = "Choose at least one distracting app first."; return }
        guard state.configure(enabled: enabled) else { message = "Complete today's target before changing Focus Mode."; return }
        refresh()
    }

    func updateGoal(target: Double, localSeconds: Double, sharedSeconds: Double? = nil, owner: String?) {
        let locked = state.isLocked
        let before = state.creditedSeconds
        state.updateGoal(target: target, localSeconds: localSeconds, sharedSeconds: sharedSeconds, owner: owner)
        justUnlocked = locked && !state.isLocked
        if justUnlocked || Int(before / 15) != Int(state.creditedSeconds / 15) { checkpoint() }
        publishHardBlockStatus()
    }

    func checkpoint() {
        do { defaults.set(try JSONEncoder().encode(state), forKey: "podtrackio.focus.v1") }
        catch { message = "Focus progress could not be saved: \(error.localizedDescription)" }
        publishHardBlockStatus()
    }

    /// The root hard-block daemon (blocker/) reads this file. It blocks `sites` and quits `apps` every learning day
    /// until `completedDay` equals today, and only adopts list changes once the day is complete.
    /// Missing or stale file means blocked.
    static let hardBlockDaemonPlist = "/Library/LaunchDaemons/com.tangenix.podtrackio.hardblock.plist"
    var hardBlockInstalled: Bool { FileManager.default.fileExists(atPath: Self.hardBlockDaemonPlist) }
    private var publishedStatus: Data?

    private func publishHardBlockStatus() {
        #if !APP_STORE
        let today = LearningCalendar.dateKey(for: Date())
        let done = state.targetSeconds != nil && state.day == today && state.remainingSeconds() == 0
        let apps = state.selectedBundleIDs.compactMap { id in
            NSWorkspace.shared.urlForApplication(withBundleIdentifier: id).flatMap(Bundle.init(url:))?
                .object(forInfoDictionaryKey: "CFBundleExecutable") as? String
        }
        let payload: [String: Any] = ["version": 2, "completedDay": done ? today : "", "sites": blockedSites, "apps": apps]
        guard let body = try? JSONSerialization.data(withJSONObject: payload, options: .sortedKeys), body != publishedStatus else { return }
        guard let directory = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first?
            .appendingPathComponent("PodTrackio", isDirectory: true) else { return }
        do {
            try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
            try body.write(to: directory.appendingPathComponent("hard-block.json"), options: .atomic)
            publishedStatus = body
        } catch { message = "Hard block status could not be saved: \(error.localizedDescription)" }
        #endif
    }

    func refresh() { checkpoint(); enforce(); scheduleMidnightCheck() }

    private func scheduleMidnightCheck() {
        midnightTimer?.invalidate()
        let tomorrow = LearningCalendar.nextDayStart()
        midnightTimer = Timer.scheduledTimer(withTimeInterval: max(1, tomorrow.timeIntervalSinceNow + 0.25), repeats: false) { [weak self] _ in
            Task { @MainActor in self?.refresh(); AppViewModel.shared.refreshCloudData() }
        }
    }

    private func enforce() {
        guard state.isLocked, let application = NSWorkspace.shared.frontmostApplication,
              let id = application.bundleIdentifier, state.selectedBundleIDs.contains(id) else { return }
        let hidden = application.hide()
        message = hidden ? "\(state.remainingMinutes) learning minutes first. Your app is still running safely."
            : "macOS could not hide this app. The Mac gate is best effort."
        NotificationCenter.default.post(name: .showFocusLearningGate, object: nil)
    }
}

extension Notification.Name { static let showFocusLearningGate = Notification.Name("showFocusLearningGate") }
#endif
