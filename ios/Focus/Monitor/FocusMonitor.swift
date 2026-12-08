import DeviceActivity
import Foundation

final class FocusMonitor: DeviceActivityMonitor {
    /// 03:00 — a new learning day has no credit yet, so this locks without PodTrackio being opened.
    override func intervalDidStart(for activity: DeviceActivityName) {
        FocusSnapshotStore.apply(fromExtension: true)
    }

    /// 02:59:59 — evaluate for the coming day so the lock is already in place at 3 am,
    /// even if iOS delivers the next intervalDidStart late.
    override func intervalDidEnd(for activity: DeviceActivityName) {
        FocusSnapshotStore.apply(on: Date().addingTimeInterval(60), fromExtension: true)
    }
}
