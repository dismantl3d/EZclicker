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
}

let keyNames: [Int: String] = [
    0: "A", 1: "S", 2: "D", 3: "F", 4: "H", 5: "G", 6: "Z", 7: "X", 8: "C", 9: "V", 11: "B", 12: "Q",
    13: "W", 14: "E", 15: "R", 16: "Y", 17: "T", 18: "1", 19: "2", 20: "3", 21: "4", 22: "6", 23: "5",
    24: "=", 25: "9", 26: "7", 27: "-", 28: "8", 29: "0", 30: "]", 31: "O", 32: "U", 33: "[", 34: "I",
    35: "P", 36: "Return", 37: "L", 38: "J", 39: "'", 40: "K", 41: ";", 42: "\\", 43: ",", 44: "/",
    45: "N", 46: "M", 47: ".", 48: "Tab", 49: "Space", 50: "`", 51: "Delete",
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


final class Core {
    static let shared = Core()
    static let marker: Int64 = 0xEA51C11C

    var bound: Hotkey?
    var capturing = false
    var masterOn = true
    var clicking = false
    var cps = 10
    var delayMs = 0
    var buttonIndex = 0
    var overWindow = false
    var tap: CFMachPort?

    var onCaptured: ((Hotkey) -> Void)?
    var onCancelled: (() -> Void)?
    var onToggle: (() -> Void)?
    var onEmergency: (() -> Void)?

    private var keySwallowed = Set<Int>()
    private var mouseSwallowed = Set<Int>()
    private var lastEsc: TimeInterval = 0

    private let rectLock = NSLock()
    private var windowRect = CGRect.null
    func setWindowRect(_ r: CGRect) { rectLock.lock(); windowRect = r; rectLock.unlock() }
    private func getWindowRect() -> CGRect { rectLock.lock(); defer { rectLock.unlock() }; return windowRect }


    func installTapIfNeeded() {
        if tap != nil { return }
        let mask: CGEventMask =
            (1 << CGEventType.keyDown.rawValue) | (1 << CGEventType.keyUp.rawValue) |
            (1 << CGEventType.otherMouseDown.rawValue) | (1 << CGEventType.otherMouseUp.rawValue)
        guard let t = CGEvent.tapCreate(tap: .cgSessionEventTap, place: .headInsertEventTap,
                                        options: .defaultTap, eventsOfInterest: mask,
                                        callback: tapCallback, userInfo: nil) else { return }
        tap = t
        let src = CFMachPortCreateRunLoopSource(kCFAllocatorDefault, t, 0)
        CFRunLoopAddSource(CFRunLoopGetMain(), src, .commonModes)
        CGEvent.tapEnable(tap: t, enable: true)
    }

    func handle(type: CGEventType, event: CGEvent) -> Bool {
        switch type {
        case .keyDown:
            let code = Int(event.getIntegerValueField(.keyboardEventKeycode))
            let isRepeat = event.getIntegerValueField(.keyboardEventAutorepeat) != 0

            if code == 53 && !isRepeat {
                let now = ProcessInfo.processInfo.systemUptime
                if lastEsc != 0 && now - lastEsc <= 0.5 {
                    lastEsc = 0
                    capturing = false
                    DispatchQueue.main.async { self.onEmergency?() }
                } else {
                    lastEsc = now
                }
            }

            if capturing {
                keySwallowed.insert(code)
                if !isRepeat {
                    capturing = false
                    if code == 53 {
                        DispatchQueue.main.async { self.onCancelled?() }
                    } else {
                        let h = Hotkey(keyCode: code, mouse: 0, mods: modsFrom(event.flags))
                        DispatchQueue.main.async { self.onCaptured?(h) }
                    }
                }
                return true
            }

            if masterOn, let h = bound, h.mouse == 0, h.keyCode == code, h.mods == modsFrom(event.flags) {
                keySwallowed.insert(code)
                if !isRepeat { DispatchQueue.main.async { self.onToggle?() } }
                return true
            }
            return false

        case .keyUp:
            let code = Int(event.getIntegerValueField(.keyboardEventKeycode))
            return keySwallowed.remove(code) != nil

        case .otherMouseDown:
            let btn = Int(event.getIntegerValueField(.mouseEventButtonNumber)) + 1
            if btn < 3 { return false }
            if capturing {
                capturing = false
                mouseSwallowed.insert(btn)
                let h = Hotkey(keyCode: -1, mouse: btn, mods: modsFrom(event.flags))
                DispatchQueue.main.async { self.onCaptured?(h) }
                return true
            }
            if masterOn, let h = bound, h.mouse == btn, h.mods == modsFrom(event.flags) {
                mouseSwallowed.insert(btn)
                DispatchQueue.main.async { self.onToggle?() }
                return true
            }
            return false

        case .otherMouseUp:
            let btn = Int(event.getIntegerValueField(.mouseEventButtonNumber)) + 1
            return mouseSwallowed.remove(btn) != nil

        default:
            return false
        }
    }


    func startClickThread() {
        let t = Thread { [unowned self] in self.clickLoop() }
        t.qualityOfService = .userInteractive
        t.start()
    }

    private func nowSec() -> Double { return Double(DispatchTime.now().uptimeNanoseconds) / 1_000_000_000.0 }

    private func cursorOverWindow() -> Bool {
        let r = getWindowRect()
        if r.isNull { return false }
        guard let loc = CGEvent(source: nil)?.location else { return false }
        return r.contains(loc)
    }

    private func clickLoop() {
        var start = 0.0
        var sent: Int64 = 0
        var lastPeriod = -1.0
        var wasActive = false

        while true {
            if !clicking { wasActive = false; overWindow = false; usleep(4000); continue }

            let now = nowSec()
            let period = 1.0 / Double(max(1, cps)) + Double(delayMs) / 1000.0
            if !wasActive || period != lastPeriod { start = now; sent = 0; lastPeriod = period; wasActive = true }

            let due = Int64((now - start) / period) + 1
            var n = due - sent

            if cursorOverWindow() {
                overWindow = true
                sent = due
                usleep(10000)
                continue
            }
            overWindow = false

            if n > 0 {
                if n > 64 { sent = due - 64; n = 64 }
                sendClicks(Int(n))
                sent += n
            }

            let untilNext = start + Double(sent) * period - nowSec()
            if untilNext > 0.003 { usleep(1000) }
            else if untilNext <= 0 { sched_yield() }
        }
    }

    private func sendClicks(_ n: Int) {
        let src = CGEventSource(stateID: .hidSystemState)
        let loc = CGEvent(source: nil)?.location ?? .zero
        let downType: CGEventType, upType: CGEventType, button: CGMouseButton
        switch buttonIndex {
        case 1: downType = .rightMouseDown; upType = .rightMouseUp; button = .right
        case 2: downType = .otherMouseDown; upType = .otherMouseUp; button = .center
        default: downType = .leftMouseDown; upType = .leftMouseUp; button = .left
        }
        for _ in 0..<n {
            post(downType, button, loc, src)
            if n == 1 {
                let end = nowSec() + 0.0003
                while nowSec() < end {}
            }
            post(upType, button, loc, src)
        }
    }

    private func post(_ type: CGEventType, _ button: CGMouseButton, _ loc: CGPoint, _ src: CGEventSource?) {
        guard let e = CGEvent(mouseEventSource: src, mouseType: type, mouseCursorPosition: loc, mouseButton: button) else { return }
        e.setIntegerValueField(.mouseEventClickState, value: 1)
        e.setIntegerValueField(.eventSourceUserData, value: Core.marker)
        e.post(tap: .cghidEventTap)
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


final class AppDelegate: NSObject, NSApplicationDelegate, NSTextFieldDelegate, NSWindowDelegate {
    let core = Core.shared
    var window: NSWindow!
    let hotkeyBtn = NSButton(title: "", target: nil, action: nil)
    let clearBtn = NSButton(title: "Clear", target: nil, action: nil)
    let cpsField = NSTextField(string: "10")
    let cpsStep = NSStepper()
    let delayField = NSTextField(string: "0")
    let delayStep = NSStepper()
    let presetPopup = NSPopUpButton(frame: .zero, pullsDown: false)
    let buttonPopup = NSPopUpButton(frame: .zero, pullsDown: false)
    let startBtn = NSButton(title: "Start", target: nil, action: nil)
    let stopBtn = NSButton(title: "Stop", target: nil, action: nil)
    let masterBtn = NSButton(title: "", target: nil, action: nil)
    let statusLabel = NSTextField(labelWithString: "")
    var emergency = false
    var applyingPreset = false
    var activity: NSObjectProtocol?

    let H: CGFloat = 300

    func applicationDidFinishLaunching(_ n: Notification) {
        activity = ProcessInfo.processInfo.beginActivity(
            options: [.userInitiatedAllowingIdleSystemSleep, .latencyCritical], reason: "Auto clicking")

        buildMenu()
        buildWindow()
        loadSettings()
        wireCore()

        let opts = [kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: true] as CFDictionary
        _ = AXIsProcessTrustedWithOptions(opts)
        core.installTapIfNeeded()
        core.startClickThread()

        Timer.scheduledTimer(withTimeInterval: 0.15, repeats: true) { [weak self] _ in
            self?.core.installTapIfNeeded()
            self?.updateWindowRect()
            self?.refresh()
        }
        showHotkey()
        refresh()
        NSApp.activate(ignoringOtherApps: true)
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { return true }

    func applicationWillTerminate(_ n: Notification) { saveSettings(); core.clicking = false }

    func windowDidResignKey(_ n: Notification) { cancelCapture() }


    func buildMenu() {
        let main = NSMenu()
        let appItem = NSMenuItem()
        main.addItem(appItem)
        let appMenu = NSMenu()
        appMenu.addItem(withTitle: "Quit EZclicker", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        appItem.submenu = appMenu
        NSApp.mainMenu = main
    }

    func place(_ v: NSView, _ x: CGFloat, _ top: CGFloat, _ w: CGFloat, _ h: CGFloat) {
        v.frame = NSRect(x: x, y: H - top - h, width: w, height: h)
        window.contentView!.addSubview(v)
    }

    func label(_ s: String) -> NSTextField { return NSTextField(labelWithString: s) }

    func buildWindow() {
        window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 310, height: H),
                          styleMask: [.titled, .closable, .miniaturizable], backing: .buffered, defer: false)
        window.title = "EZclicker"
        window.delegate = self
        window.isReleasedWhenClosed = false
        window.center()

        place(label("Hotkey (click box, then press key / mouse button):"), 12, 10, 290, 18)

        hotkeyBtn.bezelStyle = .rounded
        hotkeyBtn.target = self; hotkeyBtn.action = #selector(beginCapture)
        place(hotkeyBtn, 12, 30, 226, 26)
        clearBtn.bezelStyle = .rounded
        clearBtn.target = self; clearBtn.action = #selector(clearHotkey)
        place(clearBtn, 244, 30, 56, 26)

        place(label("Clicks/sec (1-999):"), 12, 70, 110, 18)
        cpsField.delegate = self
        place(cpsField, 120, 66, 44, 22)
        cpsStep.minValue = 1; cpsStep.maxValue = 999; cpsStep.integerValue = 10
        cpsStep.target = self; cpsStep.action = #selector(cpsStepped)
        place(cpsStep, 166, 66, 19, 22)

        place(label("Delay (ms):"), 196, 70, 70, 18)
        delayField.delegate = self
        place(delayField, 262, 66, 38, 22)
        delayStep.minValue = 0; delayStep.maxValue = 5000; delayStep.increment = 5
        delayStep.target = self; delayStep.action = #selector(delayStepped)
        place(delayStep, 281, 90, 19, 22)

        place(label("Preset:"), 12, 118, 60, 18)
        presetPopup.addItems(withTitles: ["Custom", "BedWars (150 CPS)"])
        presetPopup.target = self; presetPopup.action = #selector(presetChanged)
        place(presetPopup, 112, 114, 188, 26)

        place(label("Mouse button to click:"), 12, 152, 150, 18)
        buttonPopup.addItems(withTitles: ["Left", "Right", "Middle"])
        buttonPopup.target = self; buttonPopup.action = #selector(buttonChanged)
        place(buttonPopup, 190, 148, 110, 26)

        startBtn.bezelStyle = .rounded; startBtn.target = self; startBtn.action = #selector(startTapped)
        place(startBtn, 12, 184, 140, 34)
        stopBtn.bezelStyle = .rounded; stopBtn.target = self; stopBtn.action = #selector(stopTapped)
        place(stopBtn, 160, 184, 140, 34)

        masterBtn.bezelStyle = .rounded; masterBtn.target = self; masterBtn.action = #selector(masterTapped)
        place(masterBtn, 12, 226, 288, 28)

        statusLabel.alignment = .center
        statusLabel.font = NSFont.boldSystemFont(ofSize: 12)
        place(statusLabel, 12, 260, 288, 18)

        let hint = label("Double-tap Esc = emergency shut-off. Clicks pause over this window.")
        hint.font = NSFont.systemFont(ofSize: 10)
        hint.textColor = .secondaryLabelColor
        hint.alignment = .center
        place(hint, 6, 280, 298, 14)

        window.makeKeyAndOrderFront(nil)
    }

    func wireCore() {
        core.onCaptured = { [weak self] h in self?.core.bound = h; self?.window.makeFirstResponder(nil); self?.showHotkey() }
        core.onCancelled = { [weak self] in self?.showHotkey() }
        core.onToggle = { [weak self] in self?.setClicking(!(self?.core.clicking ?? false)) }
        core.onEmergency = { [weak self] in self?.emergencyStop() }
    }


    @objc func beginCapture() {
        hotkeyBtn.title = "Press a key or mouse button..."
        core.capturing = true
    }

    func cancelCapture() { if core.capturing { core.capturing = false; showHotkey() } }

    @objc func clearHotkey() { core.capturing = false; core.bound = nil; showHotkey() }

    @objc func startTapped() { setClicking(true) }
    @objc func stopTapped() { setClicking(false) }

    @objc func masterTapped() {
        core.masterOn.toggle()
        if !core.masterOn { core.clicking = false } else { emergency = false }
        refresh()
    }

    @objc func buttonChanged() { core.buttonIndex = buttonPopup.indexOfSelectedItem }

    @objc func cpsStepped() { setCps(cpsStep.integerValue) }
    @objc func delayStepped() { setDelay(delayStep.integerValue) }

    @objc func presetChanged() {
        if presetPopup.indexOfSelectedItem == 1 {
            applyingPreset = true
            setCps(150); setDelay(0)
            applyingPreset = false
        }
    }

    func setCps(_ v: Int) {
        let c = min(999, max(1, v))
        core.cps = c; cpsStep.integerValue = c
        if cpsField.integerValue != c || cpsField.stringValue != "\(c)" { cpsField.stringValue = "\(c)" }
        if !applyingPreset { presetPopup.selectItem(at: 0) }
    }

    func setDelay(_ v: Int) {
        let d = min(5000, max(0, v))
        core.delayMs = d; delayStep.integerValue = d
        if delayField.stringValue != "\(d)" { delayField.stringValue = "\(d)" }
        if !applyingPreset { presetPopup.selectItem(at: 0) }
    }

    func controlTextDidChange(_ obj: Notification) {
        guard let f = obj.object as? NSTextField else { return }
        if f === cpsField, let v = Int(f.stringValue), v >= 1, v <= 999 { core.cps = v; cpsStep.integerValue = v; if !applyingPreset { presetPopup.selectItem(at: 0) } }
        if f === delayField, let v = Int(f.stringValue), v >= 0, v <= 5000 { core.delayMs = v; delayStep.integerValue = v; if !applyingPreset { presetPopup.selectItem(at: 0) } }
    }

    func controlTextDidEndEditing(_ obj: Notification) {
        guard let f = obj.object as? NSTextField else { return }
        if f === cpsField { setCps(Int(f.stringValue) ?? core.cps) }
        if f === delayField { setDelay(Int(f.stringValue) ?? core.delayMs) }
    }

    func setClicking(_ on: Bool) {
        if on && !core.masterOn { return }
        if on { emergency = false }
        core.clicking = on
        refresh()
    }

    func emergencyStop() {
        emergency = true
        core.masterOn = false
        core.clicking = false
        window.makeFirstResponder(nil)
        showHotkey()
        refresh()
    }


    func showHotkey() { hotkeyBtn.title = core.bound?.text ?? "(none)" }

    func updateWindowRect() {
        if window.isMiniaturized || !window.isVisible { core.setWindowRect(.null); return }
        let f = window.frame
        let primaryH = NSScreen.screens.first?.frame.height ?? 0
        core.setWindowRect(CGRect(x: f.minX, y: primaryH - f.maxY, width: f.width, height: f.height))
    }

    func refresh() {
        let master = core.masterOn, active = core.clicking
        masterBtn.title = master ? "Master switch: ON  (click to turn everything OFF)" : "Master switch: OFF  (click to turn ON)"
        startBtn.isEnabled = master && !active
        stopBtn.isEnabled = active

        if core.tap == nil {
            statusLabel.textColor = .systemOrange
            statusLabel.stringValue = "Grant Accessibility / Input Monitoring access..."
        } else if !master {
            statusLabel.textColor = .systemRed
            statusLabel.stringValue = emergency ? "EMERGENCY STOP - turned OFF" : "OFF - hotkey and clicking disabled"
        } else if active {
            statusLabel.textColor = .systemGreen
            statusLabel.stringValue = core.overWindow ? "Paused (cursor over this window)"
                : "CLICKING at \(core.cps)/sec" + (core.delayMs > 0 ? " +\(core.delayMs)ms" : "")
        } else {
            statusLabel.textColor = .labelColor
            statusLabel.stringValue = "Idle"
        }
    }


    func loadSettings() {
        let d = UserDefaults.standard
        if d.object(forKey: "cps") != nil { setCps(d.integer(forKey: "cps")) }
        if d.object(forKey: "delay") != nil { setDelay(d.integer(forKey: "delay")) }
        let b = d.integer(forKey: "button")
        if b >= 0 && b <= 2 { buttonPopup.selectItem(at: b); core.buttonIndex = b }
        if d.object(forKey: "keyCode") != nil {
            let h = Hotkey(keyCode: d.integer(forKey: "keyCode"), mouse: d.integer(forKey: "mouse"), mods: d.integer(forKey: "mods"))
            if h.keyCode >= 0 || h.mouse != 0 { core.bound = h }
        }
        presetPopup.selectItem(at: 0)
    }

    func saveSettings() {
        let d = UserDefaults.standard
        d.set(core.cps, forKey: "cps")
        d.set(core.delayMs, forKey: "delay")
        d.set(core.buttonIndex, forKey: "button")
        if let h = core.bound {
            d.set(h.keyCode, forKey: "keyCode"); d.set(h.mouse, forKey: "mouse"); d.set(h.mods, forKey: "mods")
        } else {
            d.removeObject(forKey: "keyCode")
        }
    }
}


let app = NSApplication.shared
app.setActivationPolicy(.regular)
let delegate = AppDelegate()
app.delegate = delegate
app.run()
