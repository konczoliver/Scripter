import AppKit
import ObjectiveC
import SwiftUI

/// The app's monochrome look: whatever is selected or active is white with black content.
/// Text selection is the exception on a light background, where white would not show: there it inverts to black.
@MainActor
public enum AppStyle {
    private static func isDark(_ appearance: NSAppearance) -> Bool {
        appearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua
    }

    nonisolated static let inverseBackground = NSColor(name: nil) { appearance in
        appearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua ? .white : .black
    }
    nonisolated static let inverseText = NSColor(name: nil) { appearance in
        appearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua ? .black : .white
    }

    /// Selected text inverts the theme's own text and paper colors.
    static func applySelectionColors(to textView: NSTextView, theme: EditorTheme) {
        textView.selectedTextAttributes = [.backgroundColor: theme.text, .foregroundColor: theme.paper]
    }

    /// The accent color normally comes from an asset catalog, which cannot be compiled without Xcode.
    /// Replacing these getters handles what AppKit draws by itself for selection, focus and links.
    /// Everything else the system draws, such as menus and the window buttons, keeps the system's colors.
    public static func installAccentColors() {
        // What shows at launch is the app's own choice: see ScripterAppDelegate.
        UserDefaults.standard.set(false, forKey: "NSQuitAlwaysKeepsWindows")
        // Without this, the system's Open panel would come up under the welcome window.
        UserDefaults.standard.set(false, forKey: "NSShowAppCentricOpenPanelInsteadOfUntitledFile")
        UserDefaults.standard.set(true, forKey: "ApplePersistenceIgnoreState")
        // Earlier versions forced a graphite accent, which also turned the window buttons gray.
        for key in ["AppleAccentColor", "AppleAquaColorVariant", "AppleHighlightColor"] {
            UserDefaults.standard.removeObject(forKey: key)
        }
        let pairs: [(Selector, Selector)] = [
            (#selector(getter: NSColor.selectedTextBackgroundColor), #selector(getter: NSColor.scripterSelectionBackground)),
            (#selector(getter: NSColor.selectedTextColor), #selector(getter: NSColor.scripterSelectionText)),
            (#selector(getter: NSColor.unemphasizedSelectedTextBackgroundColor), #selector(getter: NSColor.scripterInactiveSelectionBackground)),
            (#selector(getter: NSColor.unemphasizedSelectedTextColor), #selector(getter: NSColor.scripterInactiveSelectionText)),
            (#selector(getter: NSColor.keyboardFocusIndicatorColor), #selector(getter: NSColor.scripterFocusRing)),
            (#selector(getter: NSColor.linkColor), #selector(getter: NSColor.scripterLink)),
        ]
        for (original, replacement) in pairs {
            guard let from = class_getClassMethod(NSColor.self, original),
                  let to = class_getClassMethod(NSColor.self, replacement) else { continue }
            method_setImplementation(from, method_getImplementation(to))
        }
    }
}

extension NSColor {
    @objc class var scripterSelectionBackground: NSColor { AppStyle.inverseBackground }
    @objc class var scripterSelectionText: NSColor { AppStyle.inverseText }
    /// In a window that is not active, text fields keep their text's color on this, so it cannot be the inverse one.
    @objc class var scripterInactiveSelectionBackground: NSColor { NSColor.gray.withAlphaComponent(0.5) }
    @objc class var scripterInactiveSelectionText: NSColor { .labelColor }
    @objc class var scripterFocusRing: NSColor { NSColor.gray.withAlphaComponent(0.5) }
    @objc class var scripterLink: NSColor { .labelColor }
}

/// Black on white in dark mode, white on black in light mode: the replacement for blue
/// call-to-action buttons, and for anything else that is switched on in a bar.
struct ActiveButtonStyle: ButtonStyle {
    @Environment(\.isEnabled) private var isEnabled

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.callout.weight(.medium))
            .padding(.horizontal, 14)
            .padding(.vertical, 6)
            .background(Capsule().fill(Color(nsColor: AppStyle.inverseBackground)))
            .foregroundStyle(Color(nsColor: AppStyle.inverseText))
            .opacity(isEnabled ? (configuration.isPressed ? 0.75 : 1) : 0.4)
            .scaleEffect(configuration.isPressed ? 0.96 : 1)
            .animation(.spring(response: 0.25, dampingFraction: 0.6), value: configuration.isPressed)
    }
}

/// The quiet counterpart of ActiveButtonStyle. A system button would turn white on white when
/// focused, since its focused fill and label both follow the white accent.
struct SecondaryButtonStyle: ButtonStyle {
    @Environment(\.isEnabled) private var isEnabled

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.callout.weight(.medium))
            .padding(.horizontal, 14)
            .padding(.vertical, 6)
            .background(Capsule().fill(Color.primary.opacity(configuration.isPressed ? 0.16 : 0.08)))
            .foregroundStyle(.primary)
            .opacity(isEnabled ? 1 : 0.4)
    }
}

/// A list row that turns white with black text when selected. It draws this itself, because a
/// native List selection always uses the system accent color.
struct SelectableRow: ViewModifier {
    let isSelected: Bool

    func body(content: Content) -> some View {
        content
            .padding(.horizontal, 8)
            .padding(.vertical, 5)
            .background {
                if isSelected {
                    RoundedRectangle(cornerRadius: 10, style: .continuous)
                        .fill(.white)
                        .shadow(color: .black.opacity(0.14), radius: 3, y: 1)
                }
            }
            .environment(\.colorScheme, isSelected ? .light : colorSchemeUnchanged)
            .contentShape(Rectangle())
            .listRowInsets(EdgeInsets(top: 1, leading: 6, bottom: 1, trailing: 6))
            .listRowSeparator(.hidden)
            .listRowBackground(Color.clear)
    }

    @Environment(\.colorScheme) private var colorSchemeUnchanged
}

extension View {
    func statusBubble() -> some View {
        padding(.horizontal, 12)
            .padding(.vertical, 6)
            .foregroundStyle(.secondary)
            .glassEffect(.regular, in: .capsule)
    }

    func selectableRow(_ isSelected: Bool) -> some View {
        modifier(SelectableRow(isSelected: isSelected))
    }
}

/// Sidebar tabs: a colorless glass bar with a white glass bubble. The bubble moves by the system's
/// own glass morph between the tabs, through its shared glassEffectID.
struct GlassTabs: View {
    let titles: [String]
    @Binding var selection: Int
    @Namespace private var namespace

    var body: some View {
        // Glass is composited above its view's content, so the labels need a layer of their own.
        ZStack {
            GlassEffectContainer(spacing: 0) {
                HStack(spacing: 0) {
                    ForEach(titles.indices, id: \.self) { index in
                        Color.clear
                            .frame(maxWidth: .infinity, maxHeight: .infinity)
                            .overlay {
                                if selection == index {
                                    Color.clear
                                        .glassEffect(.regular.tint(.white).interactive(), in: .capsule)
                                        .glassEffectID("bubble", in: namespace)
                                }
                            }
                    }
                }
            }
            HStack(spacing: 0) {
                ForEach(Array(titles.enumerated()), id: \.offset) { index, title in
                    Button {
                        withAnimation(.bouncy) { selection = index }
                    } label: {
                        Text(L(title))
                            .font(.callout.weight(.medium))
                            .lineLimit(1)
                            .minimumScaleFactor(0.8)
                            .foregroundStyle(selection == index ? Color.black : Color.primary)
                            .padding(.vertical, 7)
                            .frame(maxWidth: .infinity)
                            .contentShape(Capsule())
                    }
                    .buttonStyle(.plain)
                }
            }
        }
        .padding(3)
        .background { Color.clear.glassEffect(.regular, in: .capsule) }
        .fixedSize(horizontal: false, vertical: true)
    }
}

enum AboutPanel {
    @MainActor
    static func show() {
        let center = NSMutableParagraphStyle()
        center.alignment = .center
        let base: [NSAttributedString.Key: Any] = [
            .font: NSFont.systemFont(ofSize: NSFont.smallSystemFontSize),
            .foregroundColor: NSColor.labelColor,
            .paragraphStyle: center,
        ]
        let credits = NSMutableAttributedString(string: L("Fejlesztők") + ": " + L("Koncz Olivér") + " & Claude\n", attributes: base)
        var link = base
        link[.link] = URL(string: "https://konczoliver.com")
        credits.append(NSAttributedString(string: "konczoliver.com", attributes: link))
        NSApp.activate(ignoringOtherApps: true)
        NSApp.orderFrontStandardAboutPanel(options: [.credits: credits])
    }
}
