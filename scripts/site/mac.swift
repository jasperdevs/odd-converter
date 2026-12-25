// For mac.sh, on a Mac that nobody uses. "mac screen" gives the screen two dots for each point, if it can. "mac ground
// <picture> <x> <y> <width> <height>" lies behind the windows. "mac click <x> <y>" is the right button of the mouse, and
// "mac key <code>" presses a key.
import AppKit

let words = CommandLine.arguments
func number(_ at: Int) -> Double { Double(words[at])! }

switch words[1] {
case "screen":
    let display = CGMainDisplayID()
    let modes = CGDisplayCopyAllDisplayModes(display, [kCGDisplayShowDuplicateLowResolutionModes: kCFBooleanTrue] as CFDictionary) as! [CGDisplayMode]
    if let sharp = modes.filter({ $0.pixelWidth == 2 * $0.width && $0.width >= 960 && $0.height >= 660 }).min(by: { abs($0.width - 1280) < abs($1.width - 1280) }) {
        CGDisplaySetDisplayMode(display, sharp, nil)
        Thread.sleep(forTimeInterval: 2)
    }
    print("The screen is \(CGDisplayBounds(display).size), with \(CGDisplayCopyDisplayMode(display)!.pixelWidth) dots from left to right.")
case "click":
    for (kind, button) in [(CGEventType.mouseMoved, CGMouseButton.left), (.rightMouseDown, .right), (.rightMouseUp, .right)] {
        CGEvent(mouseEventSource: nil, mouseType: kind, mouseCursorPosition: CGPoint(x: number(2), y: number(3)), mouseButton: button)!.post(tap: .cghidEventTap)
        Thread.sleep(forTimeInterval: 0.15)
    }
case "key":
    for down in [true, false] {
        CGEvent(keyboardEventSource: nil, virtualKey: CGKeyCode(words[2])!, keyDown: down)!.post(tap: .cghidEventTap)
        Thread.sleep(forTimeInterval: 0.1)
    }
default:
    let app = NSApplication.shared
    app.setActivationPolicy(.accessory)
    let screen = NSScreen.main!.frame
    let place = NSRect(x: number(3), y: screen.height - number(4) - number(6), width: number(5), height: number(6))
    let window = NSWindow(contentRect: place, styleMask: .borderless, backing: .buffered, defer: false)
    let picture = NSImageView(frame: NSRect(origin: .zero, size: place.size))
    picture.image = NSImage(contentsOfFile: words[2])
    picture.imageScaling = .scaleAxesIndependently
    window.contentView = picture
    window.level = NSWindow.Level(rawValue: -1)
    window.orderFrontRegardless()
    app.run()
}
