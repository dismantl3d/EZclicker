import Cocoa
import ApplicationServices

struct Hotkey {
    var keyCode: Int
    var mouse: Int
    var mods: Int

    var text: String {
        var s = ""
        if mods & 1 != 0 { s += "Ctrl+" }
        if mods & 2 != 0 { s += "Shift+" }
        if mods & 4 != 0 { s += "Option+" }
        if mods & 8 != 0 { s += "Cmd+" }
        switch mouse {
        case 3: s += "Mouse 3 (Middle)"
        case 4: s += "Mouse 4 (Back)"
        case 5: s += "Mouse 5 (Forward)"
        default: s += keyName(keyCode)
        }
        return s
    }

    func serialize() -> String { return "\(keyCode),\(mouse),\(mods)" }

    static func parse(_ s: String) -> Hotkey? {
        let p = s.split(separator: ",").compactMap { Int($0) }
        if p.count != 3 { return nil }
        if p[0] < 0 && p[1] == 0 { return nil }
        return Hotkey(keyCode: p[0], mouse: p[1], mods: p[2])
    }
}

let keyNames: [Int: String] = [
    0: "A", 1: "S", 2: "D", 3: "F", 4: "H", 5: "G", 6: "Z", 7: "X", 8: "C", 9: "V", 11: "B", 12: "Q",
    13: "W", 14: "E", 15: "R", 16: "Y", 17: "T", 18: "1", 19: "2", 20: "3", 21: "4", 22: "6", 23: "5",
    24: "=", 25: "9", 26: "7", 27: "-", 28: "8", 29: "0", 30: "]", 31: "O", 32: "U", 33: "[", 34: "I",
    35: "P", 36: "Return", 37: "L", 38: "J", 39: "'", 40: "K", 41: ";", 42: "\\", 43: ",", 44: "/",
    45: "N", 46: "M", 47: ".", 48: "Tab", 49: "Space", 50: "`", 51: "Delete", 53: "Esc",
    54: "Right Cmd", 55: "Cmd", 56: "Shift", 57: "Caps Lock", 58: "Option", 59: "Control",
    60: "Right Shift", 61: "Right Option", 62: "Right Control",
    96: "F5", 97: "F6", 98: "F7", 99: "F3", 100: "F8", 101: "F9", 103: "F11", 109: "F10", 111: "F12",
    118: "F4", 120: "F2", 122: "F1", 123: "Left", 124: "Right", 125: "Down", 126: "Up",
]

func keyName(_ code: Int) -> String { return keyNames[code] ?? "Key \(code)" }

func modsFrom(_ f: CGEventFlags) -> Int {
    var m = 0
    if f.contains(.maskControl) { m |= 1 }
    if f.contains(.maskShift) { m |= 2 }
    if f.contains(.maskAlternate) { m |= 4 }
    if f.contains(.maskCommand) { m |= 8 }
    return m
}

func modifierFlag(_ code: Int) -> CGEventFlags? {
    switch code {
    case 54, 55: return .maskCommand
    case 56, 60: return .maskShift
    case 58, 61: return .maskAlternate
    case 59, 62: return .maskControl
    case 57: return .maskAlphaShift
    default: return nil
    }
}

func nowSec() -> Double { return Double(DispatchTime.now().uptimeNanoseconds) / 1_000_000_000.0 }

func cursorLocation() -> CGPoint { return CGEvent(source: nil)?.location ?? .zero }

struct MacroEvent {
    var t: Int
    var kind: Int
    var code: Int
    var x: Double
    var y: Double
}

final class Macro {
    var id = UUID().uuidString
    var name = "Macro"
    var key: Hotkey?
    var repeatCount = 1
    var speedPct = 100
    var usePos = true
    var events: [MacroEvent] = []

    func clone() -> Macro {
        let m = Macro()
        m.id = id; m.name = name; m.key = key; m.repeatCount = repeatCount
        m.speedPct = speedPct; m.usePos = usePos; m.events = events
        return m
    }
}

struct ActionRow {
    var time: String
    var text: String
    var indices: [Int]
}

func describeEvents(_ ev: [MacroEvent]) -> [ActionRow] {
    var rows: [ActionRow] = []
    var used = [Bool](repeating: false, count: ev.count)

    func inputName(_ e: MacroEvent) -> String {
        if e.kind < 2 { return keyName(e.code) }
        switch e.code {
        case 1: return "Left Click"
        case 2: return "Right Click"
        case 3: return "Middle Click"
        case 4: return "Mouse 4"
        default: return "Mouse 5"
        }
    }
    func dur(_ ms: Int) -> String {
        if ms < 1000 { return "\(ms) ms" }
        return String(format: "%.2f s", Double(ms) / 1000.0)
    }
    func row(_ t: Int, _ text: String, _ idx: [Int]) -> ActionRow {
        return ActionRow(time: String(format: "%.2fs", Double(t) / 1000.0), text: text, indices: idx)
    }

    for i in 0..<ev.count {
        if used[i] { continue }
        used[i] = true
        let e = ev[i]
        let isDown = (e.kind == 0 || e.kind == 2)
        if !isDown {
            rows.append(row(e.t, "Release " + inputName(e), [i]))
            continue
        }
        let upKind = e.kind + 1
        var j = -1
        var k = i + 1
        while k < ev.count {
            if !used[k] && ev[k].kind == upKind && ev[k].code == e.code { j = k; break }
            k += 1
        }
        if j < 0 {
            rows.append(row(e.t, "Press down " + inputName(e), [i]))
            continue
        }
        used[j] = true
        let d = ev[j].t - e.t
        let isHold = d >= 300
        var text: String
        if e.kind == 0 {
            text = isHold ? "Hold " + inputName(e) + " for " + dur(d) : "Press " + inputName(e)
        } else {
            text = (isHold ? "Hold " + inputName(e) + " for " + dur(d) : inputName(e)) + " at (\(Int(e.x)), \(Int(e.y)))"
        }
        rows.append(row(e.t, text, [i, j]))
    }
    return rows
}

enum Input {
    static let src = CGEventSource(stateID: .hidSystemState)

    static func key(_ code: Int, _ down: Bool, flags: CGEventFlags) {
        guard let e = CGEvent(keyboardEventSource: src, virtualKey: CGKeyCode(code), keyDown: down) else { return }
        if modifierFlag(code) != nil { e.type = .flagsChanged }
        e.flags = flags
        e.setIntegerValueField(.eventSourceUserData, value: Core.marker)
        e.post(tap: .cghidEventTap)
    }

    static func mouse(_ btn: Int, _ down: Bool, at loc: CGPoint) {
        let type: CGEventType
        let button: CGMouseButton
        switch btn {
        case 1: type = down ? .leftMouseDown : .leftMouseUp; button = .left
        case 2: type = down ? .rightMouseDown : .rightMouseUp; button = .right
        default:
            type = down ? .otherMouseDown : .otherMouseUp
            button = CGMouseButton(rawValue: UInt32(btn - 1)) ?? .center
        }
        guard let e = CGEvent(mouseEventSource: src, mouseType: type, mouseCursorPosition: loc, mouseButton: button) else { return }
        e.setIntegerValueField(.mouseEventClickState, value: 1)
        e.setIntegerValueField(.mouseEventButtonNumber, value: Int64(btn - 1))
        e.setIntegerValueField(.eventSourceUserData, value: Core.marker)
        e.post(tap: .cghidEventTap)
    }
}

struct Binding {
    var id: String
    var key: Hotkey
}

final class Core {
    static let shared = Core()
    static let marker: Int64 = 0xEA51C11C

    var bindings: [Binding] = []
    var captureMode = 0
    var masterOn = true
    var recording = false
    var mainFocused = false
    var tap: CFMachPort?

    var onCaptured: ((Hotkey) -> Void)?
    var onCancelled: (() -> Void)?
    var onHotkey: ((String) -> Void)?
    var onEmergency: (() -> Void)?
    var onRecordStop: (() -> Void)?

    private var keySwallowed = Set<Int>()
    private var mouseSwallowed = Set<Int>()
    private var lastEsc: TimeInterval = 0
    private var recEvents: [MacroEvent] = []
    private var recStart: Double = 0

    private let rectLock = NSLock()
    private var windowRect = CGRect.null
    func setWindowRect(_ r: CGRect) { rectLock.lock(); windowRect = r; rectLock.unlock() }
    func cursorOverWindow() -> Bool {
        rectLock.lock(); let r = windowRect; rectLock.unlock()
        if r.isNull { return false }
        return r.contains(cursorLocation())
    }

    func beginRecording() {
        recEvents = []
        recStart = nowSec()
        recording = true
    }

    func endRecording() -> [MacroEvent] {
        recording = false
        var result = recEvents
        recEvents = []
        while let last = result.last, last.kind < 2, last.code == 53 { result.removeLast() }
        if let first = result.first?.t {
            for i in 0..<result.count { result[i].t -= first }
        }
        return result
    }

    private func recordKey(_ code: Int, _ down: Bool) {
        if mainFocused { return }
        let t = Int((nowSec() - recStart) * 1000)
        recEvents.append(MacroEvent(t: t, kind: down ? 0 : 1, code: code, x: 0, y: 0))
    }

    private func recordMouse(_ btn: Int, _ down: Bool, _ loc: CGPoint) {
        rectLock.lock(); let r = windowRect; rectLock.unlock()
        if !r.isNull && r.contains(loc) { return }
        let t = Int((nowSec() - recStart) * 1000)
        recEvents.append(MacroEvent(t: t, kind: down ? 2 : 3, code: btn, x: Double(loc.x), y: Double(loc.y)))
    }

    private func maskBit(_ t: CGEventType) -> CGEventMask { return CGEventMask(1) << CGEventMask(t.rawValue) }

    func installTapIfNeeded() {
        if tap != nil { return }
        var mask: CGEventMask = 0
        let types: [CGEventType] = [.keyDown, .keyUp, .flagsChanged, .leftMouseDown, .leftMouseUp,
                                    .rightMouseDown, .rightMouseUp, .otherMouseDown, .otherMouseUp]
        for t in types { mask |= maskBit(t) }
        guard let t = CGEvent.tapCreate(tap: .cgSessionEventTap, place: .headInsertEventTap,
                                        options: .defaultTap, eventsOfInterest: mask,
                                        callback: tapCallback, userInfo: nil) else { return }
        tap = t
        let src = CFMachPortCreateRunLoopSource(kCFAllocatorDefault, t, 0)
        CFRunLoopAddSource(CFRunLoopGetMain(), src, .commonModes)
        CGEvent.tapEnable(tap: t, enable: true)
    }

    private func matchBinding(keyCode: Int, mouse: Int, mods: Int) -> String? {
        for b in bindings {
            if b.key.mods != mods { continue }
            if mouse == 0 && b.key.mouse == 0 && b.key.keyCode == keyCode { return b.id }
            if mouse != 0 && b.key.mouse == mouse { return b.id }
        }
        return nil
    }

    func handle(type: CGEventType, event: CGEvent) -> Bool {
        switch type {
        case .keyDown:
            let code = Int(event.getIntegerValueField(.keyboardEventKeycode))
            let isRepeat = event.getIntegerValueField(.keyboardEventAutorepeat) != 0
            if recording && !isRepeat { recordKey(code, true) }

            if code == 53 && !isRepeat {
                let now = ProcessInfo.processInfo.systemUptime
                if lastEsc != 0 && now - lastEsc <= 0.5 {
                    lastEsc = 0
                    captureMode = 0
                    if recording {
                        recording = false
                        DispatchQueue.main.async { self.onRecordStop?() }
                    } else {
                        DispatchQueue.main.async { self.onEmergency?() }
                    }
                } else {
                    lastEsc = now
                }
            }

            if recording { return false }

            if captureMode != 0 {
                keySwallowed.insert(code)
                if !isRepeat {
                    let mode = captureMode
                    captureMode = 0
                    if code == 53 {
                        DispatchQueue.main.async { self.onCancelled?() }
                    } else {
                        let h = Hotkey(keyCode: code, mouse: 0, mods: mode == 1 ? modsFrom(event.flags) : 0)
                        DispatchQueue.main.async { self.onCaptured?(h) }
                    }
                }
                return true
            }

            if masterOn, let id = matchBinding(keyCode: code, mouse: 0, mods: modsFrom(event.flags)) {
                keySwallowed.insert(code)
                if !isRepeat { DispatchQueue.main.async { self.onHotkey?(id) } }
                return true
            }
            return false

        case .keyUp:
            let code = Int(event.getIntegerValueField(.keyboardEventKeycode))
            if recording { recordKey(code, false) }
            return keySwallowed.remove(code) != nil

        case .flagsChanged:
            if recording {
                let code = Int(event.getIntegerValueField(.keyboardEventKeycode))
                if let flag = modifierFlag(code) { recordKey(code, event.flags.contains(flag)) }
            }
            return false

        case .leftMouseDown, .leftMouseUp, .rightMouseDown, .rightMouseUp:
            if recording {
                let isLeft = (type == .leftMouseDown || type == .leftMouseUp)
                let down = (type == .leftMouseDown || type == .rightMouseDown)
                recordMouse(isLeft ? 1 : 2, down, event.location)
            }
            return false

        case .otherMouseDown:
            let btn = Int(event.getIntegerValueField(.mouseEventButtonNumber)) + 1
            if btn < 3 { return false }
            if recording { recordMouse(btn, true, event.location); return false }
            if captureMode == 1 {
                captureMode = 0
                mouseSwallowed.insert(btn)
                let h = Hotkey(keyCode: -1, mouse: btn, mods: modsFrom(event.flags))
                DispatchQueue.main.async { self.onCaptured?(h) }
                return true
            }
            if captureMode == 0, masterOn, let id = matchBinding(keyCode: -1, mouse: btn, mods: modsFrom(event.flags)) {
                mouseSwallowed.insert(btn)
                DispatchQueue.main.async { self.onHotkey?(id) }
                return true
            }
            return false

        case .otherMouseUp:
            let btn = Int(event.getIntegerValueField(.mouseEventButtonNumber)) + 1
            if recording { recordMouse(btn, false, event.location); return false }
            return mouseSwallowed.remove(btn) != nil

        default:
            return false
        }
    }
}

func tapCallback(proxy: CGEventTapProxy, type: CGEventType, event: CGEvent, refcon: UnsafeMutableRawPointer?) -> Unmanaged<CGEvent>? {
    let core = Core.shared
    if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
        if let t = core.tap { CGEvent.tapEnable(tap: t, enable: true) }
        return Unmanaged.passUnretained(event)
    }
    if event.getIntegerValueField(.eventSourceUserData) == Core.marker { return Unmanaged.passUnretained(event) }
    return core.handle(type: type, event: event) ? nil : Unmanaged.passUnretained(event)
}

final class Session {
    var initDone = false
    var stopRequested = false
    var phase = 0
    var startAt = 0.0
    var endAt = 0.0
    var count: Int64 = 0

    func reset() {
        initDone = false
        stopRequested = false
        phase = 0
        endAt = 0
    }

    func poll(_ now: Double, _ startDelayMs: Int, _ endDelayMs: Int, _ limitMode: Int, _ limitValue: Int64) -> Int {
        if !initDone {
            initDone = true
            startAt = now + Double(startDelayMs) / 1000.0
            endAt = 0
            count = 0
        }
        if now < startAt {
            if stopRequested { return 2 }
            phase = 1
            return 1
        }
        if endAt == 0 {
            let limit = (limitMode == 1 && count >= limitValue) || (limitMode == 2 && now - startAt >= Double(limitValue))
            if limit || stopRequested { endAt = now + Double(endDelayMs) / 1000.0 }
        }
        if endAt != 0 {
            phase = 2
            return now >= endAt ? 2 : 0
        }
        phase = 0
        return 0
    }

    func remaining() -> Double {
        let now = nowSec()
        if phase == 1 { return max(0, startAt - now) }
        if phase == 2 { return max(0, endAt - now) }
        return 0
    }
}

final class ClickerEngine {
    static let shared = ClickerEngine()
    var active = false
    var cps = 10
    var buttonIndex = 0
    var overWindow = false
    var startDelayMs = 0
    var endDelayMs = 0
    var limitMode = 0
    var limitValue: Int64 = 100
    var actual = 0.0
    let session = Session()

    func start() {
        let t = Thread { [unowned self] in self.loop() }
        t.qualityOfService = .userInteractive
        t.start()
    }

    func setActive(_ on: Bool) {
        if on { session.reset() }
        active = on
        if !on { session.phase = 0 }
    }

    func requestStop() {
        if !active { return }
        if session.phase == 1 || session.stopRequested || endDelayMs <= 0 { setActive(false); return }
        session.stopRequested = true
    }

    private func finish() {
        active = false
        overWindow = false
        session.phase = 0
    }

    private func loop() {
        var start = 0.0
        var sent: Int64 = 0
        var lastPeriod = -1.0
        var wasActive = false
        var rateStart = 0.0
        var rateCount: Int64 = 0

        while true {
            if !active { wasActive = false; overWindow = false; actual = 0; usleep(4000); continue }

            let now = nowSec()
            let s = session.poll(now, startDelayMs, endDelayMs, limitMode, limitValue)
            if s == 2 { finish(); continue }
            if s == 1 { wasActive = false; overWindow = false; usleep(2000); continue }

            let period = 1.0 / Double(max(1, cps))
            if !wasActive || period != lastPeriod {
                start = now; sent = 0; lastPeriod = period; wasActive = true
                rateStart = now; rateCount = 0; actual = 0
            }

            let due = Int64((now - start) / period) + 1
            var n = due - sent

            if Core.shared.cursorOverWindow() {
                overWindow = true
                sent = due
                usleep(10000)
                continue
            }
            overWindow = false

            if n > 0 {
                if n > 64 { sent = due - 64; n = 64 }
                if session.endAt == 0 && limitMode == 1 {
                    let remain = limitValue - session.count
                    if n > remain { n = remain }
                }
                if n > 0 {
                    let slack = start + Double(sent + 1) * period - nowSec()
                    sendClicks(Int(n), slack)
                    sent += n
                    session.count += n
                    rateCount += n
                }
            }

            let after = nowSec()
            if after - rateStart >= 1.0 {
                actual = Double(rateCount) / (after - rateStart)
                rateStart = after
                rateCount = 0
            }

            let untilNext = start + Double(sent) * period - nowSec()
            if untilNext > 0.003 { usleep(1000) }
            else if untilNext <= 0 { sched_yield() }
        }
    }

    private func sendClicks(_ n: Int, _ slack: Double) {
        let btn = buttonIndex == 1 ? 2 : (buttonIndex == 2 ? 3 : 1)
        let loc = cursorLocation()
        for _ in 0..<n {
            Input.mouse(btn, true, at: loc)
            if n == 1 && slack > 0.0004 {
                let end = nowSec() + min(0.001, slack * 0.3)
                while nowSec() < end {}
            }
            Input.mouse(btn, false, at: loc)
        }
    }
}

final class KeyEngine {
    static let shared = KeyEngine()
    var active = false
    var paused = false
    var keyCode = -1
    var mode = 0
    var cps = 10
    var downMs = 20
    var holdMs = 1000
    var pauseMs = 100
    var startDelayMs = 0
    var endDelayMs = 0
    var limitMode = 0
    var limitValue: Int64 = 100
    var onFinished: (() -> Void)?
    var actual = 0.0
    let session = Session()
    private var held = -1
    private var rateStart = 0.0
    private var rateCount: Int64 = 0

    func start() {
        let t = Thread { [unowned self] in self.loop() }
        t.qualityOfService = .userInteractive
        t.start()
    }

    func shutdown() {
        active = false
        if held >= 0 { Input.key(held, false, flags: []); held = -1 }
    }

    func setActive(_ on: Bool) {
        if on { session.reset(); actual = 0; rateStart = 0; rateCount = 0 }
        active = on
        if !on { paused = false; session.phase = 0 }
    }

    func requestStop() {
        if !active { return }
        if session.phase == 1 || session.stopRequested || endDelayMs <= 0 { setActive(false); return }
        session.stopRequested = true
    }

    private func finish() {
        active = false
        paused = false
        session.phase = 0
        DispatchQueue.main.async { self.onFinished?() }
    }

    private func down(_ code: Int) { held = code; Input.key(code, true, flags: []) }
    private func up(_ code: Int) { Input.key(code, false, flags: []); held = -1 }

    private func pollSession() -> Int {
        return session.poll(nowSec(), startDelayMs, endDelayMs, limitMode, limitValue)
    }

    private func waitUntil(_ target: Double) -> Bool {
        while true {
            if !active { return false }
            if Core.shared.mainFocused { return false }
            if pollSession() == 2 { finish(); return false }
            let r = target - nowSec()
            if r <= 0 { return true }
            if r > 0.003 { usleep(1000) }
        }
    }

    private func loop() {
        while true {
            if !active { usleep(4000); continue }
            if Core.shared.mainFocused {
                paused = true
                if pollSession() == 2 { finish(); continue }
                usleep(20000)
                continue
            }
            paused = false
            let code = keyCode
            if code < 0 { finish(); continue }
            if mode == 0 { runClick(code) } else { runHold(code) }
        }
    }

    private func runClick(_ code: Int) {
        var period = -1.0
        var start = 0.0
        var k: Int64 = 0
        while active {
            let s = pollSession()
            if s == 2 { finish(); return }
            if s == 1 {
                period = -1
                usleep(2000)
                if Core.shared.mainFocused { return }
                continue
            }
            let p = 1.0 / Double(max(1, cps))
            if p != period { period = p; start = nowSec(); k = 0 }
            if !waitUntil(start + Double(k) * period) { return }
            if session.endAt == 0 && limitMode == 1 && session.count >= limitValue { continue }

            down(code)
            let holdSec = min(Double(downMs) / 1000.0, period * 0.5)
            var ok = true
            if holdSec > 0 { ok = waitUntil(nowSec() + holdSec) }
            up(code)
            session.count += 1
            let t = nowSec()
            if rateStart == 0 { rateStart = t }
            rateCount += 1
            if t - rateStart >= 1.0 { actual = Double(rateCount) / (t - rateStart); rateStart = t; rateCount = 0 }
            if !ok { return }
            k += 1
        }
    }

    private func runHold(_ code: Int) {
        while active {
            let s = pollSession()
            if s == 2 { finish(); return }
            if s == 1 {
                usleep(2000)
                if Core.shared.mainFocused { return }
                continue
            }
            down(code)
            let ok = waitUntil(nowSec() + (holdMs <= 0 ? 1e9 : Double(holdMs) / 1000.0))
            up(code)
            session.count += 1
            if !ok { return }
            if pauseMs > 0 && !waitUntil(nowSec() + Double(pauseMs) / 1000.0) { return }
        }
    }
}

final class MacroPlayer {
    static let shared = MacroPlayer()
    var running = false
    var waiting = false
    var currentId: String?
    var onFinished: (() -> Void)?
    private var stopFlag = false

    func play(_ source: Macro) {
        if running { return }
        let m = source.clone()
        running = true
        waiting = false
        stopFlag = false
        currentId = m.id
        let t = Thread { [unowned self] in self.run(m) }
        t.qualityOfService = .userInteractive
        t.start()
    }

    func stop() { stopFlag = true }

    private func until(_ target: Double) -> Bool {
        while true {
            if stopFlag { return false }
            let r = target - nowSec()
            if r <= 0 { return true }
            if r > 0.003 { usleep(1000) }
        }
    }

    private func run(_ m: Macro) {
        var heldKeys = Set<Int>()
        var heldBtns = Set<Int>()
        var blockedKeys = Set<Int>()
        var blockedBtns = Set<Int>()
        var heldFlags: CGEventFlags = []

        waiting = true
        while !stopFlag && Core.shared.mainFocused { usleep(20000) }
        waiting = false

        var loops = 0
        outer: while !stopFlag {
            let t0 = nowSec()
            let scale = 100.0 / Double(max(10, m.speedPct))
            for e in m.events {
                if !until(t0 + Double(e.t) / 1000.0 * scale) { break outer }
                switch e.kind {
                case 0:
                    if Core.shared.mainFocused { blockedKeys.insert(e.code); continue }
                    if let f = modifierFlag(e.code) { heldFlags.insert(f) }
                    Input.key(e.code, true, flags: heldFlags)
                    heldKeys.insert(e.code)
                case 1:
                    if blockedKeys.remove(e.code) != nil { continue }
                    if let f = modifierFlag(e.code) { heldFlags.remove(f) }
                    Input.key(e.code, false, flags: heldFlags)
                    heldKeys.remove(e.code)
                default:
                    let loc = CGPoint(x: e.x, y: e.y)
                    if m.usePos { CGWarpMouseCursorPosition(loc) }
                    let at = m.usePos ? loc : cursorLocation()
                    if e.kind == 2 {
                        if Core.shared.cursorOverWindow() { blockedBtns.insert(e.code); continue }
                        Input.mouse(e.code, true, at: at)
                        heldBtns.insert(e.code)
                    } else {
                        if blockedBtns.remove(e.code) != nil { continue }
                        Input.mouse(e.code, false, at: at)
                        heldBtns.remove(e.code)
                    }
                }
            }
            loops += 1
            if m.repeatCount != 0 && loops >= m.repeatCount { break }
            if m.events.isEmpty { break }
        }

        for k in heldKeys { Input.key(k, false, flags: []) }
        for b in heldBtns { Input.mouse(b, false, at: cursorLocation()) }
        running = false
        waiting = false
        currentId = nil
        DispatchQueue.main.async { self.onFinished?() }
    }
}

final class FlippedView: NSView {
    override var isFlipped: Bool { return true }
}

final class CaptureField: NSObject {
    static weak var current: CaptureField?
    let button = NSButton(title: "(none)", target: nil, action: nil)
    var value: Hotkey?
    let mode: Int
    var onChange: (() -> Void)?

    init(mode: Int) {
        self.mode = mode
        super.init()
        button.bezelStyle = .rounded
        button.target = self
        button.action = #selector(begin)
    }

    func set(_ h: Hotkey?) { value = h; show() }

    func show() { button.title = value?.text ?? "(none)" }

    @objc func begin() {
        CaptureField.current?.show()
        CaptureField.current = self
        let core = Core.shared
        button.title = mode == 2 ? "Press a key..." : "Press a key or mouse button..."
        core.onCaptured = { [weak self] h in
            guard let s = self else { return }
            s.value = h
            s.show()
            CaptureField.current = nil
            s.onChange?()
        }
        core.onCancelled = { [weak self] in
            self?.show()
            CaptureField.current = nil
        }
        core.captureMode = mode
    }

    static func cancelAll() {
        Core.shared.captureMode = 0
        current?.show()
        current = nil
    }
}

final class NumField: NSObject, NSTextFieldDelegate {
    let field = NSTextField(string: "")
    let stepper = NSStepper()
    let minV: Int
    var maxV: Int
    var onChange: (() -> Void)?
    private(set) var value: Int

    init(min: Int, max: Int, value: Int, step: Int = 1) {
        minV = min; maxV = max; self.value = value
        super.init()
        field.delegate = self
        field.stringValue = "\(value)"
        stepper.minValue = Double(min)
        stepper.maxValue = Double(max)
        stepper.increment = Double(step)
        stepper.integerValue = value
        stepper.target = self
        stepper.action = #selector(stepped)
    }

    func place(_ parent: NSView, x: CGFloat, y: CGFloat, w: CGFloat) {
        field.frame = NSRect(x: x, y: y, width: w, height: 22)
        stepper.frame = NSRect(x: x + w + 2, y: y, width: 16, height: 22)
        parent.addSubview(field)
        parent.addSubview(stepper)
    }

    func set(_ v: Int, notify: Bool = true) {
        let c = Swift.min(maxV, Swift.max(minV, v))
        value = c
        stepper.integerValue = c
        if field.stringValue != "\(c)" { field.stringValue = "\(c)" }
        if notify { onChange?() }
    }

    @objc func stepped() { set(stepper.integerValue) }

    func setMax(_ m: Int) {
        maxV = m
        stepper.maxValue = Double(m)
        if value > m { set(m) }
    }

    func setEnabled(_ e: Bool) {
        field.isEnabled = e
        stepper.isEnabled = e
    }

    func controlTextDidChange(_ obj: Notification) {
        if let v = Int(field.stringValue), v >= minV, v <= maxV {
            value = v
            stepper.integerValue = v
            onChange?()
        }
    }

    func controlTextDidEndEditing(_ obj: Notification) {
        set(Int(field.stringValue) ?? value)
    }
}

final class MacroListView: NSView {
    override var isFlipped: Bool { return true }
    let rowH: CGFloat = 38
    var items: [Macro] = []
    var runningId: String?
    var onPlay: ((Macro) -> Void)?
    var onEdit: ((Macro) -> Void)?
    var onDelete: ((Macro) -> Void)?
    var hoverRow = -1
    var hoverIcon = -1
    private var area: NSTrackingArea?

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let a = area { removeTrackingArea(a) }
        let a = NSTrackingArea(rect: bounds, options: [.mouseMoved, .mouseEnteredAndExited, .activeAlways, .inVisibleRect],
                               owner: self, userInfo: nil)
        addTrackingArea(a)
        area = a
    }

    func iconRect(_ row: Int, _ icon: Int) -> NSRect {
        let size: CGFloat = 24, gap: CGFloat = 4
        let startX = bounds.width - 8 - (3 * size + 2 * gap)
        return NSRect(x: startX + CGFloat(icon) * (size + gap), y: CGFloat(row) * rowH + (rowH - size) / 2, width: size, height: size)
    }

    func iconAt(_ row: Int, _ p: NSPoint) -> Int {
        for i in 0..<3 where iconRect(row, i).contains(p) { return i }
        return -1
    }

    override func mouseMoved(with event: NSEvent) {
        let p = convert(event.locationInWindow, from: nil)
        var row = Int(p.y / rowH)
        if row < 0 || row >= items.count { row = -1 }
        let icon = row >= 0 ? iconAt(row, p) : -1
        if row != hoverRow || icon != hoverIcon {
            hoverRow = row
            hoverIcon = icon
            switch icon {
            case 0: toolTip = (row >= 0 && items[row].id == runningId) ? "Stop" : "Start"
            case 1: toolTip = "Edit"
            case 2: toolTip = "Delete"
            default: toolTip = nil
            }
            needsDisplay = true
        }
    }

    override func mouseExited(with event: NSEvent) {
        hoverRow = -1
        hoverIcon = -1
        needsDisplay = true
    }

    override func mouseDown(with event: NSEvent) {
        let p = convert(event.locationInWindow, from: nil)
        let row = Int(p.y / rowH)
        if row < 0 || row >= items.count { return }
        let m = items[row]
        switch iconAt(row, p) {
        case 0: onPlay?(m)
        case 1: onEdit?(m)
        case 2: onDelete?(m)
        default: break
        }
    }

    override func draw(_ dirtyRect: NSRect) {
        NSColor.textBackgroundColor.setFill()
        bounds.fill()
        let green = NSColor(calibratedRed: 0.16, green: 0.63, blue: 0.27, alpha: 1)
        let red = NSColor(calibratedRed: 0.80, green: 0.20, blue: 0.20, alpha: 1)
        let nameAttrs: [NSAttributedString.Key: Any] = [.font: NSFont.boldSystemFont(ofSize: 13), .foregroundColor: NSColor.labelColor]
        let subAttrs: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 10.5), .foregroundColor: NSColor.secondaryLabelColor]

        for (i, m) in items.enumerated() {
            let y = CGFloat(i) * rowH
            if i == hoverRow {
                NSColor.selectedContentBackgroundColor.withAlphaComponent(0.15).setFill()
                NSRect(x: 0, y: y, width: bounds.width, height: rowH).fill()
            }
            let running = (m.id == runningId)
            if running {
                green.setFill()
                NSRect(x: 0, y: y, width: 4, height: rowH).fill()
            }
            (m.name as NSString).draw(at: NSPoint(x: 12, y: y + 3), withAttributes: nameAttrs)
            let sub = (m.key?.text ?? "no hotkey") + "  -  \(describeEvents(m.events).count) actions"
            (sub as NSString).draw(at: NSPoint(x: 12, y: y + 21), withAttributes: subAttrs)
            NSColor.separatorColor.setFill()
            NSRect(x: 0, y: y + rowH - 1, width: bounds.width, height: 1).fill()

            if i == hoverRow {
                for k in 0..<3 {
                    let r = iconRect(i, k)
                    if k == hoverIcon {
                        NSColor.selectedContentBackgroundColor.withAlphaComponent(0.25).setFill()
                        NSBezierPath(ovalIn: r).fill()
                    }
                    drawIcon(k, r, running, green, red)
                }
            }
        }
    }

    private func drawIcon(_ icon: Int, _ r: NSRect, _ running: Bool, _ green: NSColor, _ red: NSColor) {
        if icon == 0 {
            if running {
                red.setFill()
                NSRect(x: r.minX + 7, y: r.minY + 7, width: 10, height: 10).fill()
            } else {
                green.setFill()
                let p = NSBezierPath()
                p.move(to: NSPoint(x: r.minX + 8, y: r.minY + 5))
                p.line(to: NSPoint(x: r.minX + 8, y: r.minY + 19))
                p.line(to: NSPoint(x: r.minX + 19, y: r.minY + 12))
                p.close()
                p.fill()
            }
        } else if icon == 1 {
            NSColor.secondaryLabelColor.setStroke()
            NSColor.secondaryLabelColor.setFill()
            let p = NSBezierPath()
            p.lineWidth = 3
            p.move(to: NSPoint(x: r.minX + 8, y: r.minY + 16))
            p.line(to: NSPoint(x: r.minX + 17, y: r.minY + 7))
            p.stroke()
            let t = NSBezierPath()
            t.move(to: NSPoint(x: r.minX + 6, y: r.minY + 19))
            t.line(to: NSPoint(x: r.minX + 6, y: r.minY + 15))
            t.line(to: NSPoint(x: r.minX + 10, y: r.minY + 18))
            t.close()
            t.fill()
        } else {
            red.setStroke()
            let p = NSBezierPath()
            p.lineWidth = 2
            p.move(to: NSPoint(x: r.minX + 6, y: r.minY + 8))
            p.line(to: NSPoint(x: r.minX + 18, y: r.minY + 8))
            p.appendRect(NSRect(x: r.minX + 10, y: r.minY + 5, width: 4, height: 3))
            p.appendRect(NSRect(x: r.minX + 8, y: r.minY + 8, width: 8, height: 11))
            p.stroke()
        }
    }
}

final class AppDelegate: NSObject, NSApplicationDelegate, NSWindowDelegate, NSTabViewDelegate,
                         NSTableViewDataSource, NSTableViewDelegate {
    let core = Core.shared
    let clicker = ClickerEngine.shared
    let keys = KeyEngine.shared
    let player = MacroPlayer.shared

    var window: NSWindow!
    var root = FlippedView(frame: NSRect(x: 0, y: 0, width: 350, height: 446))
    var tabView = NSTabView()
    var activity: NSObjectProtocol?

    let clickHot = CaptureField(mode: 1)
    var cpsField = NumField(min: 1, max: 999, value: 10)
    let cLimitPopup = NSPopUpButton(frame: .zero, pullsDown: false)
    let cLimitVal = NumField(min: 1, max: 9999999, value: 100, step: 10)
    let cStartDelay = NumField(min: 0, max: 99999, value: 0, step: 100)
    let cEndDelay = NumField(min: 0, max: 99999, value: 0, step: 100)
    let presetPopup = NSPopUpButton(frame: .zero, pullsDown: false)
    let buttonPopup = NSPopUpButton(frame: .zero, pullsDown: false)
    let startBtn = NSButton(title: "Start", target: nil, action: nil)
    let stopBtn = NSButton(title: "Stop", target: nil, action: nil)
    var applyingPreset = false

    let keysHot = CaptureField(mode: 1)
    let keyField = CaptureField(mode: 2)
    let modePopup = NSPopUpButton(frame: .zero, pullsDown: false)
    let clickPanel = FlippedView(frame: NSRect(x: 12, y: 134, width: 310, height: 56))
    let holdPanel = FlippedView(frame: NSRect(x: 12, y: 134, width: 310, height: 56))
    let kRate = NumField(min: 1, max: 999, value: 10)
    let kDown = NumField(min: 0, max: 60000, value: 20, step: 5)
    let hDur = NumField(min: 0, max: 3600000, value: 1000, step: 50)
    let hPause = NumField(min: 0, max: 60000, value: 100, step: 10)
    let kLimitPopup = NSPopUpButton(frame: .zero, pullsDown: false)
    let kLimitVal = NumField(min: 1, max: 9999999, value: 100, step: 10)
    let kStartDelay = NumField(min: 0, max: 99999, value: 0, step: 100)
    let kEndDelay = NumField(min: 0, max: 99999, value: 0, step: 100)
    let kStart = NSButton(title: "Start", target: nil, action: nil)
    let kStop = NSButton(title: "Stop", target: nil, action: nil)

    let macroList = MacroListView()
    let listScroll = NSScrollView()
    let macrosHeader = NSTextField(labelWithString: "Your macros")
    let newBtn = NSButton(title: "+", target: nil, action: nil)
    let editPanel = FlippedView(frame: NSRect(x: 0, y: 0, width: 334, height: 302))
    let nameField = NSTextField(string: "")
    let macroHot = CaptureField(mode: 1)
    let mRepeat = NumField(min: 0, max: 999999, value: 1)
    let mSpeed = NumField(min: 10, max: 1000, value: 100, step: 10)
    let usePosCheck = NSButton(checkboxWithTitle: "Move cursor to recorded click positions", target: nil, action: nil)
    let recordBtn = NSButton(title: "Record", target: nil, action: nil)
    let recStatus = NSTextField(labelWithString: "Records keys and mouse buttons")
    let table = NSTableView()
    let tableScroll = NSScrollView()
    var actionRows: [ActionRow] = []
    var macros: [Macro] = []
    var editing: Macro?
    var editingNew = false
    var recordingActive = false

    let masterBtn = NSButton(title: "", target: nil, action: nil)
    let statusLabel = NSTextField(labelWithString: "")
    var emergency = false

    func applicationDidFinishLaunching(_ n: Notification) {
        activity = ProcessInfo.processInfo.beginActivity(
            options: [.userInitiatedAllowingIdleSystemSleep, .latencyCritical], reason: "Auto clicking")

        buildMenu()
        buildWindow()
        loadAll()
        wireCore()
        rebuildBindings()
        refreshMacroList()

        let opts = [kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: true] as CFDictionary
        _ = AXIsProcessTrustedWithOptions(opts)
        core.installTapIfNeeded()
        clicker.start()
        keys.start()

        Timer.scheduledTimer(withTimeInterval: 0.15, repeats: true) { [weak self] _ in
            self?.core.installTapIfNeeded()
            self?.updateWindowRect()
            self?.refresh()
        }
        refresh()
        NSApp.activate(ignoringOtherApps: true)
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { return true }

    func applicationWillTerminate(_ n: Notification) {
        saveAll()
        clicker.active = false
        player.stop()
        keys.shutdown()
        usleep(120000)
    }

    func windowDidBecomeKey(_ n: Notification) { core.mainFocused = true }

    func windowDidResignKey(_ n: Notification) {
        core.mainFocused = false
        CaptureField.cancelAll()
    }

    func tabView(_ tabView: NSTabView, didSelect tabViewItem: NSTabViewItem?) {
        CaptureField.cancelAll()
        window.makeFirstResponder(nil)
    }

    func buildMenu() {
        let main = NSMenu()
        let appItem = NSMenuItem()
        main.addItem(appItem)
        let appMenu = NSMenu()
        appMenu.addItem(withTitle: "Quit EZclicker", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        appItem.submenu = appMenu
        NSApp.mainMenu = main
    }

    func add(_ v: NSView, to parent: NSView, _ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat) {
        v.frame = NSRect(x: x, y: y, width: w, height: h)
        parent.addSubview(v)
    }

    func label(_ s: String, _ parent: NSView, _ x: CGFloat, _ y: CGFloat) {
        let l = NSTextField(labelWithString: s)
        l.frame = NSRect(x: x, y: y, width: 320, height: 17)
        parent.addSubview(l)
    }

    func button(_ b: NSButton, _ parent: NSView, _ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat, _ action: Selector) {
        b.bezelStyle = .rounded
        b.target = self
        b.action = action
        add(b, to: parent, x, y, w, h)
    }

    func buildWindow() {
        window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 350, height: 446),
                          styleMask: [.titled, .closable, .miniaturizable], backing: .buffered, defer: false)
        window.title = "EZclicker"
        window.delegate = self
        window.isReleasedWhenClosed = false
        window.acceptsMouseMovedEvents = true
        window.contentView = root
        window.center()

        tabView.frame = NSRect(x: 4, y: 4, width: 342, height: 340)
        tabView.delegate = self
        root.addSubview(tabView)

        let clickerPage = FlippedView(frame: NSRect(x: 0, y: 0, width: 334, height: 302))
        let macrosPage = FlippedView(frame: NSRect(x: 0, y: 0, width: 334, height: 302))
        let keysPage = FlippedView(frame: NSRect(x: 0, y: 0, width: 334, height: 302))
        for (title, page) in [("Clicker", clickerPage), ("Macros", macrosPage), ("Keys", keysPage)] {
            let item = NSTabViewItem(identifier: title)
            item.label = title
            item.view = page
            tabView.addTabViewItem(item)
        }

        buildClickerPage(clickerPage)
        buildKeysPage(keysPage)
        buildMacrosPage(macrosPage)

        button(masterBtn, root, 12, 352, 326, 28, #selector(masterTapped))

        statusLabel.alignment = .center
        statusLabel.font = NSFont.boldSystemFont(ofSize: 12)
        add(statusLabel, to: root, 12, 388, 326, 18)

        let hint = NSTextField(labelWithString: "Double-tap Esc = emergency shut-off / stop recording.\nInput is paused while this window is in use.")
        hint.font = NSFont.systemFont(ofSize: 10)
        hint.textColor = .secondaryLabelColor
        hint.alignment = .center
        add(hint, to: root, 6, 410, 338, 30)

        window.makeKeyAndOrderFront(nil)
        core.mainFocused = true
    }

    func buildClickerPage(_ p: NSView) {
        label("Hotkey (click box, then press key / mouse button):", p, 12, 8)
        add(clickHot.button, to: p, 12, 28, 236, 26)
        let clear = NSButton(title: "Clear", target: self, action: #selector(clearClickHot))
        button(clear, p, 254, 28, 60, 26, #selector(clearClickHot))
        clickHot.onChange = { [weak self] in self?.rebuildBindings() }

        label("Clicks/sec (1-999):", p, 12, 70)
        cpsField.place(p, x: 124, y: 67, w: 44)
        cpsField.onChange = { [weak self] in
            guard let s = self else { return }
            s.applyClickerParams()
            if !s.applyingPreset { s.presetPopup.selectItem(at: 0) }
        }

        label("Preset:", p, 12, 104)
        presetPopup.addItems(withTitles: ["Custom", "BedWars (150 CPS)"])
        presetPopup.target = self
        presetPopup.action = #selector(presetChanged)
        add(presetPopup, to: p, 124, 100, 196, 26)

        label("Mouse button to click:", p, 12, 138)
        buttonPopup.addItems(withTitles: ["Left", "Right", "Middle"])
        buttonPopup.target = self
        buttonPopup.action = #selector(buttonChanged)
        add(buttonPopup, to: p, 190, 134, 130, 26)

        addRunRows(p, 174, "Clicks", cLimitPopup, cLimitVal, cStartDelay, cEndDelay) { [weak self] in
            self?.updateLimit(self?.cLimitPopup, self?.cLimitVal)
            self?.applyClickerParams()
        }

        button(startBtn, p, 12, 252, 150, 36, #selector(startTapped))
        button(stopBtn, p, 170, 252, 150, 36, #selector(stopTapped))
    }

    func addRunRows(_ p: NSView, _ y: CGFloat, _ countWord: String, _ popup: NSPopUpButton, _ val: NumField,
                    _ start: NumField, _ end: NumField, _ onChange: @escaping () -> Void) {
        label("Stop after:", p, 12, y + 4)
        popup.addItems(withTitles: ["Never", countWord, "Seconds"])
        popup.target = self
        popup.action = #selector(limitChanged)
        add(popup, to: p, 124, y, 100, 26)
        val.place(p, x: 232, y: y + 2, w: 66)
        val.setEnabled(false)

        label("Start delay (ms):", p, 12, y + 38)
        start.place(p, x: 118, y: y + 36, w: 46)
        label("End delay (ms):", p, 192, y + 38)
        end.place(p, x: 270, y: y + 36, w: 36)

        for f in [val, start, end] { f.onChange = onChange }
    }

    @objc func limitChanged() {
        updateLimit(cLimitPopup, cLimitVal)
        updateLimit(kLimitPopup, kLimitVal)
        applyClickerParams()
        applyKeyParams()
    }

    func updateLimit(_ popup: NSPopUpButton?, _ val: NumField?) {
        guard let popup = popup, let val = val else { return }
        val.setEnabled(popup.indexOfSelectedItem != 0)
        val.setMax(popup.indexOfSelectedItem == 2 ? 86400 : 9999999)
    }

    func applyClickerParams() {
        clicker.cps = cpsField.value
        clicker.limitMode = cLimitPopup.indexOfSelectedItem
        clicker.limitValue = Int64(cLimitVal.value)
        clicker.startDelayMs = cStartDelay.value
        clicker.endDelayMs = cEndDelay.value
    }

    func buildKeysPage(_ p: NSView) {
        label("Start/stop hotkey (click box, then press key / mouse button):", p, 12, 8)
        add(keysHot.button, to: p, 12, 28, 236, 26)
        let clear = NSButton(title: "Clear", target: self, action: #selector(clearKeysHot))
        button(clear, p, 254, 28, 60, 26, #selector(clearKeysHot))
        keysHot.onChange = { [weak self] in self?.rebuildBindings() }

        label("Key to press:", p, 12, 70)
        add(keyField.button, to: p, 124, 66, 196, 26)
        keyField.onChange = { [weak self] in self?.applyKeyParams() }

        label("Mode:", p, 12, 104)
        modePopup.addItems(withTitles: ["Click (tap the key)", "Hold (keep it down)"])
        modePopup.target = self
        modePopup.action = #selector(modeChanged)
        add(modePopup, to: p, 124, 100, 196, 26)

        p.addSubview(clickPanel)
        label("Presses/sec (1-999):", clickPanel, 0, 2)
        kRate.place(clickPanel, x: 210, y: 0, w: 56)
        label("Key down time (ms):", clickPanel, 0, 30)
        kDown.place(clickPanel, x: 210, y: 28, w: 56)

        p.addSubview(holdPanel)
        holdPanel.isHidden = true
        label("Hold duration (ms, 0 = until stopped):", holdPanel, 0, 2)
        hDur.place(holdPanel, x: 210, y: 0, w: 56)
        label("Pause between holds (ms):", holdPanel, 0, 30)
        hPause.place(holdPanel, x: 210, y: 28, w: 56)

        for f in [kRate, kDown, hDur, hPause] {
            f.onChange = { [weak self] in self?.applyKeyParams() }
        }

        addRunRows(p, 196, "Presses", kLimitPopup, kLimitVal, kStartDelay, kEndDelay) { [weak self] in
            self?.updateLimit(self?.kLimitPopup, self?.kLimitVal)
            self?.applyKeyParams()
        }

        button(kStart, p, 12, 266, 150, 34, #selector(startKeysTapped))
        button(kStop, p, 170, 266, 150, 34, #selector(stopKeysTapped))
    }

    func buildMacrosPage(_ p: NSView) {
        add(macrosHeader, to: p, 12, 10, 200, 17)
        newBtn.font = NSFont.boldSystemFont(ofSize: 15)
        button(newBtn, p, 270, 4, 50, 28, #selector(newMacroTapped))

        listScroll.hasVerticalScroller = true
        listScroll.borderType = .bezelBorder
        listScroll.documentView = macroList
        add(listScroll, to: p, 12, 38, 310, 258)
        macroList.frame = NSRect(x: 0, y: 0, width: 290, height: 258)
        macroList.onPlay = { [weak self] m in self?.togglePlay(m) }
        macroList.onEdit = { [weak self] m in self?.openEditor(m) }
        macroList.onDelete = { [weak self] m in self?.deleteMacro(m) }

        p.addSubview(editPanel)
        editPanel.isHidden = true
        let e = editPanel

        label("Name:", e, 12, 12)
        add(nameField, to: e, 76, 8, 244, 24)

        label("Hotkey:", e, 12, 44)
        add(macroHot.button, to: e, 76, 40, 184, 26)
        let clear = NSButton(title: "Clear", target: self, action: #selector(clearMacroHot))
        button(clear, e, 266, 40, 54, 26, #selector(clearMacroHot))

        label("Repeat (0 = loop):", e, 12, 80)
        mRepeat.place(e, x: 124, y: 77, w: 48)
        label("Speed %:", e, 200, 80)
        mSpeed.place(e, x: 258, y: 77, w: 40)

        usePosCheck.state = .on
        add(usePosCheck, to: e, 12, 104, 310, 20)

        button(recordBtn, e, 12, 130, 100, 28, #selector(toggleRecord))
        recStatus.textColor = .secondaryLabelColor
        recStatus.font = NSFont.systemFont(ofSize: 11)
        add(recStatus, to: e, 120, 136, 204, 16)

        let c1 = NSTableColumn(identifier: NSUserInterfaceItemIdentifier("time"))
        c1.title = "Time"
        c1.width = 60
        let c2 = NSTableColumn(identifier: NSUserInterfaceItemIdentifier("action"))
        c2.title = "Action"
        c2.width = 230
        table.addTableColumn(c1)
        table.addTableColumn(c2)
        table.allowsMultipleSelection = true
        table.dataSource = self
        table.delegate = self
        tableScroll.documentView = table
        tableScroll.hasVerticalScroller = true
        tableScroll.borderType = .bezelBorder
        add(tableScroll, to: e, 12, 166, 310, 100)

        let del = NSButton(title: "Delete action", target: self, action: #selector(deleteSelectedActions))
        button(del, e, 12, 272, 110, 26, #selector(deleteSelectedActions))
        let save = NSButton(title: "Save", target: self, action: #selector(saveEditor))
        button(save, e, 170, 272, 72, 26, #selector(saveEditor))
        let cancel = NSButton(title: "Cancel", target: self, action: #selector(cancelEditor))
        button(cancel, e, 248, 272, 72, 26, #selector(cancelEditor))
    }

    func numberOfRows(in tableView: NSTableView) -> Int { return actionRows.count }

    func tableView(_ tableView: NSTableView, objectValueFor tableColumn: NSTableColumn?, row: Int) -> Any? {
        if row < 0 || row >= actionRows.count { return nil }
        return tableColumn?.identifier.rawValue == "time" ? actionRows[row].time : actionRows[row].text
    }

    func wireCore() {
        core.onHotkey = { [weak self] id in self?.handleHotkey(id) }
        core.onEmergency = { [weak self] in self?.emergencyStop() }
        core.onRecordStop = { [weak self] in
            guard let s = self else { return }
            if s.recordingActive { s.finishRecording() }
        }
        keys.onFinished = { [weak self] in self?.refresh() }
        player.onFinished = { [weak self] in self?.refresh() }
    }

    @objc func clearClickHot() { CaptureField.cancelAll(); clickHot.set(nil); rebuildBindings() }
    @objc func clearKeysHot() { CaptureField.cancelAll(); keysHot.set(nil); rebuildBindings() }
    @objc func clearMacroHot() { CaptureField.cancelAll(); macroHot.set(nil) }

    @objc func startTapped() { setClicking(true) }
    @objc func stopTapped() { clicker.requestStop(); refresh() }
    @objc func buttonChanged() { clicker.buttonIndex = buttonPopup.indexOfSelectedItem }

    @objc func presetChanged() {
        if presetPopup.indexOfSelectedItem == 1 {
            applyingPreset = true
            cpsField.set(150)
            applyingPreset = false
        }
    }

    @objc func masterTapped() { setMaster(!core.masterOn) }

    @objc func modeChanged() { updateKeyPanels(); applyKeyParams() }
    @objc func startKeysTapped() { startKeys() }
    @objc func stopKeysTapped() { keys.requestStop(); refresh() }

    func updateKeyPanels() {
        let click = modePopup.indexOfSelectedItem == 0
        clickPanel.isHidden = !click
        holdPanel.isHidden = click
    }

    func applyKeyParams() {
        keys.keyCode = keyField.value?.keyCode ?? -1
        keys.mode = modePopup.indexOfSelectedItem
        keys.cps = kRate.value
        keys.downMs = kDown.value
        keys.holdMs = hDur.value
        keys.pauseMs = hPause.value
        keys.limitMode = kLimitPopup.indexOfSelectedItem
        keys.limitValue = Int64(kLimitVal.value)
        keys.startDelayMs = kStartDelay.value
        keys.endDelayMs = kEndDelay.value
    }

    func startKeys() {
        if !core.masterOn { return }
        if keyField.value == nil {
            let a = NSAlert()
            a.messageText = "Pick a key first"
            a.informativeText = "Click the 'Key to press' box, then press the key."
            a.beginSheetModal(for: window, completionHandler: nil)
            return
        }
        applyKeyParams()
        keys.setActive(true)
        refresh()
    }

    func rebuildBindings() {
        var l: [Binding] = []
        if let h = clickHot.value { l.append(Binding(id: "clicker", key: h)) }
        if let h = keysHot.value { l.append(Binding(id: "keys", key: h)) }
        for m in macros { if let h = m.key { l.append(Binding(id: "macro:" + m.id, key: h)) } }
        core.bindings = l
    }

    func handleHotkey(_ id: String) {
        if id == "clicker" {
            if clicker.active { clicker.requestStop(); refresh() } else { setClicking(true) }
        } else if id == "keys" {
            if keys.active { keys.requestStop(); refresh() } else { startKeys() }
        } else if id.hasPrefix("macro:") {
            let mid = String(id.dropFirst(6))
            if let m = macros.first(where: { $0.id == mid }) { togglePlay(m) }
        }
    }

    func setClicking(_ on: Bool) {
        if on && !core.masterOn { return }
        if on { emergency = false; applyClickerParams() }
        clicker.setActive(on)
        refresh()
    }

    func setMaster(_ on: Bool) {
        core.masterOn = on
        if !on { stopEverything() } else { emergency = false }
        refresh()
    }

    func stopEverything() {
        clicker.setActive(false)
        keys.setActive(false)
        player.stop()
    }

    func emergencyStop() {
        emergency = true
        core.masterOn = false
        stopEverything()
        window.makeFirstResponder(nil)
        refresh()
    }

    func togglePlay(_ m: Macro) {
        if !core.masterOn || recordingActive { return }
        if player.running {
            if player.currentId == m.id { player.stop() }
            return
        }
        if m.events.isEmpty { return }
        player.play(m)
        refresh()
    }

    func refreshMacroList() {
        macroList.items = macros
        let h = max(CGFloat(macros.count) * macroList.rowH, listScroll.contentSize.height)
        macroList.frame = NSRect(x: 0, y: 0, width: listScroll.contentSize.width, height: h)
        macroList.needsDisplay = true
    }

    func deleteMacro(_ m: Macro) {
        let a = NSAlert()
        a.messageText = "Delete macro \"\(m.name)\"?"
        a.addButton(withTitle: "Delete")
        a.addButton(withTitle: "Cancel")
        a.alertStyle = .warning
        if a.runModal() != .alertFirstButtonReturn { return }
        if player.running && player.currentId == m.id { player.stop() }
        macros.removeAll { $0.id == m.id }
        saveMacros()
        rebuildBindings()
        refreshMacroList()
    }

    @objc func newMacroTapped() { openEditor(nil) }

    func openEditor(_ m: Macro?) {
        editingNew = (m == nil)
        if let m = m { editing = m.clone() }
        else {
            let n = Macro()
            n.name = "Macro \(macros.count + 1)"
            editing = n
        }
        guard let ed = editing else { return }
        nameField.stringValue = ed.name
        macroHot.set(ed.key)
        mRepeat.set(ed.repeatCount, notify: false)
        mSpeed.set(ed.speedPct, notify: false)
        usePosCheck.state = ed.usePos ? .on : .off
        recStatus.stringValue = "Records keys and mouse buttons"
        recordBtn.title = "Record"
        refreshActions()
        listScroll.isHidden = true
        newBtn.isHidden = true
        macrosHeader.isHidden = true
        editPanel.isHidden = false
        window.makeFirstResponder(nil)
    }

    func refreshActions() {
        actionRows = describeEvents(editing?.events ?? [])
        table.reloadData()
    }

    @objc func deleteSelectedActions() {
        guard let ed = editing else { return }
        var remove = Set<Int>()
        for r in table.selectedRowIndexes where r < actionRows.count {
            for i in actionRows[r].indices { remove.insert(i) }
        }
        if remove.isEmpty { return }
        var keep: [MacroEvent] = []
        for (i, e) in ed.events.enumerated() where !remove.contains(i) { keep.append(e) }
        ed.events = keep
        refreshActions()
    }

    @objc func toggleRecord() {
        guard let ed = editing else { return }
        if recordingActive { finishRecording(); return }
        if !ed.events.isEmpty {
            let a = NSAlert()
            a.messageText = "Recording replaces the current actions. Continue?"
            a.addButton(withTitle: "Record")
            a.addButton(withTitle: "Cancel")
            if a.runModal() != .alertFirstButtonReturn { return }
        }
        player.stop()
        recordingActive = true
        recordBtn.title = "Stop recording"
        recStatus.stringValue = "Recording... double-tap Esc to stop"
        core.beginRecording()
        window.makeFirstResponder(nil)
    }

    func finishRecording() {
        recordingActive = false
        guard let ed = editing else { _ = core.endRecording(); return }
        ed.events = core.endRecording()
        recordBtn.title = "Record"
        recStatus.stringValue = "\(ed.events.count) events recorded"
        refreshActions()
    }

    @objc func saveEditor() {
        if recordingActive { finishRecording() }
        guard let ed = editing else { return }
        var name = nameField.stringValue.trimmingCharacters(in: .whitespaces)
        if name.isEmpty { name = "Macro \(macros.count + 1)" }
        ed.name = name
        ed.key = macroHot.value
        ed.repeatCount = mRepeat.value
        ed.speedPct = mSpeed.value
        ed.usePos = usePosCheck.state == .on
        if editingNew { macros.append(ed) }
        else if let i = macros.firstIndex(where: { $0.id == ed.id }) { macros[i] = ed }
        saveMacros()
        rebuildBindings()
        closeEditor()
    }

    @objc func cancelEditor() {
        if recordingActive { recordingActive = false; _ = core.endRecording() }
        closeEditor()
    }

    func closeEditor() {
        editPanel.isHidden = true
        listScroll.isHidden = false
        newBtn.isHidden = false
        macrosHeader.isHidden = false
        editing = nil
        refreshMacroList()
        window.makeFirstResponder(nil)
    }

    func updateWindowRect() {
        if window.isMiniaturized || !window.isVisible { core.setWindowRect(.null); return }
        let f = window.frame
        let primaryH = NSScreen.screens.first?.frame.height ?? 0
        core.setWindowRect(CGRect(x: f.minX, y: primaryH - f.maxY, width: f.width, height: f.height))
    }

    func refresh() {
        let master = core.masterOn
        masterBtn.title = master ? "Master switch: ON  (click to turn everything OFF)" : "Master switch: OFF  (click to turn ON)"
        startBtn.isEnabled = master && !clicker.active
        stopBtn.isEnabled = clicker.active
        kStart.isEnabled = master && !keys.active
        kStop.isEnabled = keys.active
        newBtn.isEnabled = !recordingActive

        let running = player.running ? player.currentId : nil
        if macroList.runningId != running { macroList.runningId = running; macroList.needsDisplay = true }

        if core.tap == nil {
            statusLabel.textColor = .systemOrange
            statusLabel.stringValue = "Grant Accessibility / Input Monitoring access..."
            return
        }
        if !master {
            statusLabel.textColor = .systemRed
            statusLabel.stringValue = emergency ? "EMERGENCY STOP - turned OFF" : "OFF - hotkeys and automation disabled"
            return
        }
        if recordingActive {
            statusLabel.textColor = .systemOrange
            statusLabel.stringValue = "RECORDING - double-tap Esc to stop"
            return
        }

        var parts: [String] = []
        if clicker.active {
            parts.append(phaseText("Clicker", clicker.session.phase, clicker.session.remaining(),
                                   clicker.overWindow ? "paused" : rateText(clicker.cps, clicker.actual)))
        }
        if keys.active {
            parts.append(phaseText("Keys", keys.session.phase, keys.session.remaining(),
                                   keys.paused ? "paused" : (keys.mode == 0 ? rateText(keys.cps, keys.actual) : "holding")))
        }
        if player.running {
            let nm = macros.first(where: { $0.id == player.currentId })?.name ?? "Macro"
            parts.append(player.waiting ? "Macro waiting (switch windows)" : nm + " playing")
        }
        if parts.isEmpty {
            statusLabel.textColor = .labelColor
            statusLabel.stringValue = "Idle"
        } else {
            statusLabel.textColor = .systemGreen
            statusLabel.stringValue = parts.joined(separator: "  |  ")
        }
    }

    func rateText(_ set: Int, _ actual: Double) -> String {
        if actual > 0 && actual < Double(set) * 0.9 { return String(format: "%.0f", actual) + " of \(set)/s (slow input)" }
        return "\(set)/s"
    }

    func phaseText(_ name: String, _ phase: Int, _ remaining: Double, _ running: String) -> String {
        if phase == 1 { return name + " starts in " + String(format: "%.1f", remaining) + "s" }
        if phase == 2 { return name + " stops in " + String(format: "%.1f", remaining) + "s" }
        return name + " " + running
    }

    func loadAll() {
        let d = UserDefaults.standard
        if d.object(forKey: "cps") != nil { cpsField.set(d.integer(forKey: "cps"), notify: false) }
        let cm = d.integer(forKey: "climode")
        if cm >= 0 && cm <= 2 { cLimitPopup.selectItem(at: cm) }
        updateLimit(cLimitPopup, cLimitVal)
        if d.object(forKey: "clival") != nil { cLimitVal.set(d.integer(forKey: "clival"), notify: false) }
        if d.object(forKey: "cstart") != nil { cStartDelay.set(d.integer(forKey: "cstart"), notify: false) }
        if d.object(forKey: "cend") != nil { cEndDelay.set(d.integer(forKey: "cend"), notify: false) }
        let b = d.integer(forKey: "button")
        if b >= 0 && b <= 2 { buttonPopup.selectItem(at: b); clicker.buttonIndex = b }
        if let s = d.string(forKey: "clickhot") { clickHot.set(Hotkey.parse(s)) }
        if let s = d.string(forKey: "keyshot") { keysHot.set(Hotkey.parse(s)) }
        if let s = d.string(forKey: "keykey"), let h = Hotkey.parse(s), h.mouse == 0 { keyField.set(h) }
        let mode = d.integer(forKey: "kmode")
        if mode == 0 || mode == 1 { modePopup.selectItem(at: mode) }
        if d.object(forKey: "krate") != nil { kRate.set(d.integer(forKey: "krate"), notify: false) }
        if d.object(forKey: "kdown") != nil { kDown.set(d.integer(forKey: "kdown"), notify: false) }
        if d.object(forKey: "hdur") != nil { hDur.set(d.integer(forKey: "hdur"), notify: false) }
        if d.object(forKey: "hpause") != nil { hPause.set(d.integer(forKey: "hpause"), notify: false) }
        let km = d.integer(forKey: "klimode")
        if km >= 0 && km <= 2 { kLimitPopup.selectItem(at: km) }
        updateLimit(kLimitPopup, kLimitVal)
        if d.object(forKey: "klival") != nil { kLimitVal.set(d.integer(forKey: "klival"), notify: false) }
        if d.object(forKey: "kstart") != nil { kStartDelay.set(d.integer(forKey: "kstart"), notify: false) }
        if d.object(forKey: "kend") != nil { kEndDelay.set(d.integer(forKey: "kend"), notify: false) }
        presetPopup.selectItem(at: 0)
        updateKeyPanels()
        applyKeyParams()
        applyClickerParams()
        loadMacros()
    }

    func saveAll() {
        let d = UserDefaults.standard
        d.set(cpsField.value, forKey: "cps")
        d.set(cLimitPopup.indexOfSelectedItem, forKey: "climode")
        d.set(cLimitVal.value, forKey: "clival")
        d.set(cStartDelay.value, forKey: "cstart")
        d.set(cEndDelay.value, forKey: "cend")
        d.set(buttonPopup.indexOfSelectedItem, forKey: "button")
        if let h = clickHot.value { d.set(h.serialize(), forKey: "clickhot") } else { d.removeObject(forKey: "clickhot") }
        if let h = keysHot.value { d.set(h.serialize(), forKey: "keyshot") } else { d.removeObject(forKey: "keyshot") }
        if let h = keyField.value { d.set(h.serialize(), forKey: "keykey") } else { d.removeObject(forKey: "keykey") }
        d.set(modePopup.indexOfSelectedItem, forKey: "kmode")
        d.set(kRate.value, forKey: "krate")
        d.set(kDown.value, forKey: "kdown")
        d.set(hDur.value, forKey: "hdur")
        d.set(hPause.value, forKey: "hpause")
        d.set(kLimitPopup.indexOfSelectedItem, forKey: "klimode")
        d.set(kLimitVal.value, forKey: "klival")
        d.set(kStartDelay.value, forKey: "kstart")
        d.set(kEndDelay.value, forKey: "kend")
        saveMacros()
    }

    func saveMacros() {
        var arr: [[String: Any]] = []
        for m in macros {
            var evs: [[Double]] = []
            for e in m.events { evs.append([Double(e.t), Double(e.kind), Double(e.code), e.x, e.y]) }
            arr.append([
                "id": m.id,
                "name": m.name,
                "key": m.key?.serialize() ?? "",
                "repeat": m.repeatCount,
                "speed": m.speedPct,
                "pos": m.usePos,
                "events": evs,
            ])
        }
        UserDefaults.standard.set(arr, forKey: "macros")
    }

    func loadMacros() {
        macros = []
        guard let arr = UserDefaults.standard.array(forKey: "macros") as? [[String: Any]] else { return }
        for dict in arr {
            let m = Macro()
            m.id = dict["id"] as? String ?? UUID().uuidString
            m.name = dict["name"] as? String ?? "Macro"
            if let k = dict["key"] as? String, !k.isEmpty { m.key = Hotkey.parse(k) }
            m.repeatCount = dict["repeat"] as? Int ?? 1
            m.speedPct = dict["speed"] as? Int ?? 100
            m.usePos = dict["pos"] as? Bool ?? true
            if let evs = dict["events"] as? [[Double]] {
                for v in evs where v.count == 5 {
                    m.events.append(MacroEvent(t: Int(v[0]), kind: Int(v[1]), code: Int(v[2]), x: v[3], y: v[4]))
                }
            }
            macros.append(m)
        }
    }
}

let app = NSApplication.shared
app.setActivationPolicy(.regular)
let delegate = AppDelegate()
app.delegate = delegate
app.run()
