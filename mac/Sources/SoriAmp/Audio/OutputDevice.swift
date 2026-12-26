import CoreAudio
import Foundation

/// 출력 장치 고르기, 샘플레이트 조절, 독점 모드
/// 장치 샘플레이트를 곡과 같게 맞추면 macOS가 중간에서 리샘플링하지 않아 원음이 그대로 나감
enum OutputDevice {
    private static let defaults = UserDefaults.standard

    /// 갑자기 꺼져 되돌리지 못한 샘플레이트와 기본 출력을 다음에 켤 때 되돌림
    static func recover() {
        if let uid = defaults.string(forKey: "restore.rateDevice"), let dev = device(uid) {
            write(defaults.double(forKey: "restore.rate"), to: dev)
        }
        if let uid = defaults.string(forKey: "restore.output"), let dev = device(uid) {
            setSystemDevice(kAudioHardwarePropertyDefaultOutputDevice, dev)
        }
        if let uid = defaults.string(forKey: "restore.system"), let dev = device(uid) {
            setSystemDevice(kAudioHardwarePropertyDefaultSystemOutputDevice, dev)
        }
        ["restore.rateDevice", "restore.rate", "restore.output", "restore.system"].forEach(defaults.removeObject(forKey:))
    }

    private static func device(_ uid: String) -> AudioDeviceID? { all.first { $0.uid == uid }?.id }
    private static func uid(_ id: AudioDeviceID?) -> String? { id.flatMap { string($0, kAudioDevicePropertyDeviceUID) } }

    /// 앱이 처음 바꾸기 전의 값. 종료할 때 되돌림
    private(set) static var originalRate: Double?
    private static var originalDevice: AudioDeviceID?

    struct Info {
        var id: AudioDeviceID
        var uid: String
        var name: String
    }

    /// 고른 장치의 UID. nil이면 시스템 기본 출력을 따라감
    static var selectedUID: String? {
        get { defaults.string(forKey: "outputDeviceUID") }
        set {
            defaults.set(newValue, forKey: "outputDeviceUID")
            defaults.set(all.first { $0.uid == newValue }?.name, forKey: "outputDeviceName")
        }
    }

    /// 고른 장치가 빠져 있으면 그 장치의 이름
    static var missingName: String? {
        guard let uid = selectedUID, device(uid) == nil else { return nil }
        return defaults.string(forKey: "outputDeviceName") ?? "고른 장치"
    }

    /// 실제로 소리를 낼 장치. 고른 장치가 빠져 있으면 시스템 기본 출력
    /// 독점 중에는 그 장치를 계속 씀. 장치를 독점하면 macOS가 다른 앱용 기본 출력을 딴 장치로 옮기는데,
    /// 그 변경을 따라가면 독점한 장치를 놓고 새 장치를 독점하는 일이 끝없이 되풀이됨
    static var target: AudioDeviceID? {
        if let uid = selectedUID, let d = device(uid) { return d }
        if let h = hoggedDevice, all.contains(where: { $0.id == h }) { return h }
        return defaultDevice
    }

    /// 출력 채널이 있는 장치 목록
    static var all: [Info] {
        var addr = AudioObjectPropertyAddress(mSelector: kAudioHardwarePropertyDevices,
                                              mScope: kAudioObjectPropertyScopeGlobal,
                                              mElement: kAudioObjectPropertyElementMain)
        var size = UInt32(0)
        let sys = AudioObjectID(kAudioObjectSystemObject)
        guard AudioObjectGetPropertyDataSize(sys, &addr, 0, nil, &size) == noErr, size > 0 else { return [] }
        var ids = [AudioDeviceID](repeating: 0, count: Int(size) / MemoryLayout<AudioDeviceID>.size)
        guard AudioObjectGetPropertyData(sys, &addr, 0, nil, &size, &ids) == noErr else { return [] }
        return ids.compactMap { id in
            // AVAudioEngine이 기본 출력을 따라가려고 앱 안에서만 만드는 장치는 고를 수 없게 뺌
            guard outputChannels(id) > 0, let uid = string(id, kAudioDevicePropertyDeviceUID),
                  !uid.hasPrefix("CADefaultDeviceAggregate") else { return nil }
            return Info(id: id, uid: uid, name: string(id, kAudioObjectPropertyName) ?? uid)
        }
    }

    private static func outputChannels(_ id: AudioDeviceID) -> Int {
        var addr = AudioObjectPropertyAddress(mSelector: kAudioDevicePropertyStreamConfiguration,
                                              mScope: kAudioDevicePropertyScopeOutput,
                                              mElement: kAudioObjectPropertyElementMain)
        var size = UInt32(0)
        guard AudioObjectGetPropertyDataSize(id, &addr, 0, nil, &size) == noErr, size > 0 else { return 0 }
        let raw = UnsafeMutableRawPointer.allocate(byteCount: Int(size), alignment: MemoryLayout<AudioBufferList>.alignment)
        defer { raw.deallocate() }
        guard AudioObjectGetPropertyData(id, &addr, 0, nil, &size, raw) == noErr else { return 0 }
        let list = UnsafeMutableAudioBufferListPointer(raw.assumingMemoryBound(to: AudioBufferList.self))
        return list.reduce(0) { $0 + Int($1.mNumberChannels) }
    }

    private static func string(_ id: AudioDeviceID, _ selector: AudioObjectPropertySelector) -> String? {
        var value: Unmanaged<CFString>?
        var size = UInt32(MemoryLayout<Unmanaged<CFString>?>.size)
        var addr = AudioObjectPropertyAddress(mSelector: selector, mScope: kAudioObjectPropertyScopeGlobal,
                                              mElement: kAudioObjectPropertyElementMain)
        guard AudioObjectGetPropertyData(id, &addr, 0, nil, &size, &value) == noErr, let v = value else { return nil }
        return v.takeRetainedValue() as String
    }

    // MARK: 독점 모드

    /// 앱이 장치를 독점하고 있는 장치(다른 앱 소리가 섞이지 않음)
    private(set) static var hoggedDevice: AudioDeviceID?

    private static func hogOwner(_ id: AudioDeviceID) -> pid_t {
        var pid = pid_t(-1)
        var size = UInt32(MemoryLayout<pid_t>.size)
        var addr = AudioObjectPropertyAddress(mSelector: kAudioDevicePropertyHogMode,
                                              mScope: kAudioObjectPropertyScopeGlobal,
                                              mElement: kAudioObjectPropertyElementMain)
        return AudioObjectGetPropertyData(id, &addr, 0, nil, &size, &pid) == noErr ? pid : -1
    }

    /// 장치를 독점함. 다른 앱이 이미 독점 중이면 false
    @discardableResult
    static func hog(_ id: AudioDeviceID) -> Bool {
        if hoggedDevice == id, hogOwner(id) == getpid() { return true }
        releaseHog()
        let owner = hogOwner(id)
        if owner == getpid() { hoggedDevice = id; return true }
        guard owner == -1 else { return false }
        // 독점하면 macOS가 다른 앱용 기본 출력을 딴 장치로 옮기고, 풀어도 돌려놓지 않으므로 지금 값을 기억해 둠
        if defaultsBeforeHog == nil {
            defaultsBeforeHog = (systemDevice(kAudioHardwarePropertyDefaultOutputDevice),
                                 systemDevice(kAudioHardwarePropertyDefaultSystemOutputDevice))
            defaults.set(uid(defaultsBeforeHog?.output), forKey: "restore.output")
            defaults.set(uid(defaultsBeforeHog?.system), forKey: "restore.system")
        }
        var pid = getpid()
        var addr = AudioObjectPropertyAddress(mSelector: kAudioDevicePropertyHogMode,
                                              mScope: kAudioObjectPropertyScopeGlobal,
                                              mElement: kAudioObjectPropertyElementMain)
        guard AudioObjectSetPropertyData(id, &addr, 0, nil, UInt32(MemoryLayout<pid_t>.size), &pid) == noErr,
              hogOwner(id) == getpid() else { return false }
        hoggedDevice = id
        return true
    }

    private static var defaultsBeforeHog: (output: AudioDeviceID?, system: AudioDeviceID?)?

    /// 독점을 풀고 macOS가 옮겨 둔 기본 출력을 원래 장치로 돌려놓음. 종료할 때도 부름
    static func releaseHog() {
        guard let id = hoggedDevice else { return }
        hoggedDevice = nil
        if hogOwner(id) == getpid() {
            // 독점한 프로세스가 같은 값을 다시 쓰면 풀림
            var pid = pid_t(-1)
            var addr = AudioObjectPropertyAddress(mSelector: kAudioDevicePropertyHogMode,
                                                  mScope: kAudioObjectPropertyScopeGlobal,
                                                  mElement: kAudioObjectPropertyElementMain)
            AudioObjectSetPropertyData(id, &addr, 0, nil, UInt32(MemoryLayout<pid_t>.size), &pid)
        }
        guard let before = defaultsBeforeHog else { return }
        defaultsBeforeHog = nil
        defaults.removeObject(forKey: "restore.output")
        defaults.removeObject(forKey: "restore.system")
        let present = Set(all.map(\.id))
        if let d = before.output, present.contains(d) { setSystemDevice(kAudioHardwarePropertyDefaultOutputDevice, d) }
        if let d = before.system, present.contains(d) { setSystemDevice(kAudioHardwarePropertyDefaultSystemOutputDevice, d) }
    }

    private static func systemDevice(_ selector: AudioObjectPropertySelector) -> AudioDeviceID? {
        var id = AudioDeviceID(0)
        var size = UInt32(MemoryLayout<AudioDeviceID>.size)
        var addr = AudioObjectPropertyAddress(mSelector: selector, mScope: kAudioObjectPropertyScopeGlobal,
                                              mElement: kAudioObjectPropertyElementMain)
        let st = AudioObjectGetPropertyData(AudioObjectID(kAudioObjectSystemObject), &addr, 0, nil, &size, &id)
        return st == noErr && id != 0 ? id : nil
    }

    private static func setSystemDevice(_ selector: AudioObjectPropertySelector, _ id: AudioDeviceID) {
        guard systemDevice(selector) != id else { return }
        var v = id
        var addr = AudioObjectPropertyAddress(mSelector: selector, mScope: kAudioObjectPropertyScopeGlobal,
                                              mElement: kAudioObjectPropertyElementMain)
        AudioObjectSetPropertyData(AudioObjectID(kAudioObjectSystemObject), &addr, 0, nil,
                                   UInt32(MemoryLayout<AudioDeviceID>.size), &v)
    }

    static var defaultDevice: AudioDeviceID? { systemDevice(kAudioHardwarePropertyDefaultOutputDevice) }

    static var deviceName: String {
        guard let dev = target else { return "알 수 없음" }
        return string(dev, kAudioObjectPropertyName) ?? "알 수 없음"
    }

    static var currentRate: Double { target.map(rate(of:)) ?? 0 }

    static var availableRates: [AudioValueRange] {
        guard let dev = target else { return [] }
        var addr = AudioObjectPropertyAddress(mSelector: kAudioDevicePropertyAvailableNominalSampleRates,
                                              mScope: kAudioObjectPropertyScopeGlobal,
                                              mElement: kAudioObjectPropertyElementMain)
        var size = UInt32(0)
        guard AudioObjectGetPropertyDataSize(dev, &addr, 0, nil, &size) == noErr, size > 0 else { return [] }
        var ranges = [AudioValueRange](repeating: AudioValueRange(), count: Int(size) / MemoryLayout<AudioValueRange>.size)
        guard AudioObjectGetPropertyData(dev, &addr, 0, nil, &size, &ranges) == noErr else { return [] }
        return ranges
    }

    static func supports(_ rate: Double) -> Bool {
        availableRates.contains { rate >= $0.mMinimum - 0.5 && rate <= $0.mMaximum + 0.5 }
    }

    /// 장치가 지원하는 값일 때만 바꿈. 바꿨거나 이미 같으면 true
    @discardableResult
    static func setRate(_ rate: Double) -> Bool {
        guard let dev = target, rate > 0 else { return false }
        if abs(currentRate - rate) < 0.5 { return true }
        guard supports(rate) else { return false }
        if originalDevice != dev {
            // 다른 장치로 옮겼으면 앞 장치부터 원래대로 돌려놓음
            restoreOriginal()
            originalRate = currentRate
            originalDevice = dev
            defaults.set(originalRate, forKey: "restore.rate")
            defaults.set(uid(dev), forKey: "restore.rateDevice")
        }
        return write(rate, to: dev)
    }

    private static func rate(of dev: AudioDeviceID) -> Double {
        var rate = Float64(0)
        var size = UInt32(MemoryLayout<Float64>.size)
        var addr = AudioObjectPropertyAddress(mSelector: kAudioDevicePropertyNominalSampleRate,
                                              mScope: kAudioObjectPropertyScopeGlobal,
                                              mElement: kAudioObjectPropertyElementMain)
        return AudioObjectGetPropertyData(dev, &addr, 0, nil, &size, &rate) == noErr ? rate : 0
    }

    @discardableResult
    private static func write(_ rate: Double, to dev: AudioDeviceID) -> Bool {
        var r = Float64(rate)
        var addr = AudioObjectPropertyAddress(mSelector: kAudioDevicePropertyNominalSampleRate,
                                              mScope: kAudioObjectPropertyScopeGlobal,
                                              mElement: kAudioObjectPropertyElementMain)
        let st = AudioObjectSetPropertyData(dev, &addr, 0, nil, UInt32(MemoryLayout<Float64>.size), &r)
        guard st == noErr else { return false }
        // 장치가 실제로 바뀔 때까지 잠깐 기다림(대개 수십 ms)
        for _ in 0..<40 where abs(self.rate(of: dev) - rate) >= 0.5 { usleep(10_000) }
        return abs(self.rate(of: dev) - rate) < 0.5
    }

    /// 앱이 바꿔 둔 장치 샘플레이트를 원래대로 돌려놓음. 장치가 빠졌으면 아무것도 하지 않음
    static func restoreOriginal() {
        defer {
            originalRate = nil
            originalDevice = nil
            defaults.removeObject(forKey: "restore.rate")
            defaults.removeObject(forKey: "restore.rateDevice")
        }
        guard let r = originalRate, let dev = originalDevice, all.contains(where: { $0.id == dev }) else { return }
        if abs(rate(of: dev) - r) >= 0.5 { write(r, to: dev) }
    }
}
