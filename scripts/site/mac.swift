// For mac.sh, on a Mac that nobody uses. "mac ground" lies behind the windows, in one dark grey, so that no glass has a
// color. "mac take <folder> <name> <app>" takes each window and menu of an app by itself, and writes down where they are.
// "mac click <x> <y>" is the right button of the mouse, "mac key <code>..." presses keys, and "mac terminal <file>
// <script>" writes a profile of Terminal that starts a script.
import AppKit

let words = CommandLine.arguments
func number(_ at: Int) -> Double { Double(words[at])! }

/// The windows of an app, the one at the back first.
func windows(of app: String) -> [(number: Int, layer: Int, place: CGRect)] {
    let all = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as! [[String: Any]]
    return all.filter { $0[kCGWindowOwnerName as String] as? String == app }.map {
        ($0[kCGWindowNumber as String] as! Int, $0[kCGWindowLayer as String] as! Int, CGRect(dictionaryRepresentation: $0[kCGWindowBounds as String] as! CFDictionary)!)
    }.filter { $0.place.width > 80 && $0.place.height > 40 }.reversed()
}

switch words[1] {
case "click":
    for (kind, button) in [(CGEventType.mouseMoved, CGMouseButton.left), (.rightMouseDown, .right), (.rightMouseUp, .right)] {
        CGEvent(mouseEventSource: nil, mouseType: kind, mouseCursorPosition: CGPoint(x: number(2), y: number(3)), mouseButton: button)!.post(tap: .cghidEventTap)
        Thread.sleep(forTimeInterval: 0.15)
    }
case "key":
    for code in words[2...] {
        for down in [true, false] {
            CGEvent(keyboardEventSource: nil, virtualKey: CGKeyCode(code)!, keyDown: down)!.post(tap: .cghidEventTap)
            Thread.sleep(forTimeInterval: 0.1)
        }
    }
case "take":
    var taken: [[String: Any]] = []
    for (at, window) in windows(of: words[4]).enumerated() {
        let file = "\(words[3])-\(at).png", take = Process()
        take.executableURL = URL(fileURLWithPath: "/usr/sbin/screencapture")
        take.arguments = ["-x", "-o", "-l", "\(window.number)", "\(words[2])/\(file)"]
        try! take.run()
        take.waitUntilExit()
        let place = window.place
        taken.append(["file": file, "x": place.minX, "y": place.minY, "width": place.width, "height": place.height, "layer": window.layer])
    }
    let all: [String: Any] = ["time": Date().timeIntervalSince1970, "windows": taken]
    try! JSONSerialization.data(withJSONObject: all).write(to: URL(fileURLWithPath: "\(words[2])/\(words[3]).json"))
case "terminal":
    func packed(_ what: Any) -> Data { try! NSKeyedArchiver.archivedData(withRootObject: what, requiringSecureCoding: false) }
    let profile: [String: Any] = [
        "name": "OddConverter", "type": "Window Settings", "ProfileCurrentVersion": 2.07, "CommandString": words[3], "RunCommandAsShell": true,
        "columnCount": 72, "rowCount": 20, "Font": packed(NSFont.monospacedSystemFont(ofSize: 21, weight: .regular)), "FontAntialias": true,
        "BackgroundColor": packed(NSColor(srgbRed: 0.118, green: 0.118, blue: 0.122, alpha: 1)), "TextColor": packed(NSColor(white: 0.93, alpha: 1)), "TextBoldColor": packed(NSColor.white),
        "ShowActiveProcessInTitle": false, "ShowCommandKeyInTitle": false, "ShowDimensionsInTitle": false, "ShowShellCommandInTitle": false, "ShowTTYNameInTitle": false, "ShowWindowSettingsNameInTitle": false,
    ]
    try! PropertyListSerialization.data(fromPropertyList: profile, format: .xml, options: 0).write(to: URL(fileURLWithPath: words[2]))
default:
    let app = NSApplication.shared
    app.setActivationPolicy(.accessory)
    let window = NSWindow(contentRect: NSScreen.main!.frame, styleMask: .borderless, backing: .buffered, defer: false)
    window.backgroundColor = NSColor(srgbRed: 38 / 255, green: 39 / 255, blue: 43 / 255, alpha: 1)
    window.level = NSWindow.Level(rawValue: -1)
    window.orderFrontRegardless()
    app.run()
}
