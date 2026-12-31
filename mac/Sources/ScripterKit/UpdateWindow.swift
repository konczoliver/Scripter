import AppKit
import SwiftUI

/// Asks whether to install the version the app has found and downloaded by itself. It comes up in front, but the keys still
/// go where the user is writing. Closing it means later: the Updates tab of the settings offers the same until the app quits.
@MainActor
enum UpdateWindow {
    private static var window: NSWindow?

    /// A window in the back takes the first click only for coming forward; these buttons should work at once.
    private final class Host: NSHostingView<UpdateQuestion> {
        override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    }

    /// With a problem, there is a new version, but it cannot be installed: then that is what it says, without a question.
    static func ask(_ version: AppVersion, problem: UpdateError? = nil) {
        close()
        let panel = NSWindow(contentRect: .zero, styleMask: [.titled, .closable, .fullSizeContentView], backing: .buffered, defer: false)
        panel.title = L("Frissítések")
        panel.titleVisibility = .hidden
        panel.titlebarAppearsTransparent = true
        panel.isMovableByWindowBackground = true
        panel.isReleasedWhenClosed = false
        panel.isExcludedFromWindowsMenu = true
        panel.tabbingMode = .disallowed
        // Above the scripts, or the first click into one would cover it; but not above other apps.
        panel.level = .floating
        panel.hidesOnDeactivate = true
        panel.collectionBehavior = [.moveToActiveSpace, .fullScreenAuxiliary]
        for button in [NSWindow.ButtonType.miniaturizeButton, .zoomButton] { panel.standardWindowButton(button)?.isHidden = true }
        let host = Host(rootView: UpdateQuestion(version: version, problem: problem))
        host.safeAreaRegions = []
        panel.contentView = host
        panel.setContentSize(host.fittingSize)
        panel.center()
        panel.orderFront(nil)
        window = panel
    }

    static func close() {
        window?.close()
        window = nil
    }
}

struct UpdateQuestion: View {
    let version: AppVersion
    let problem: UpdateError?

    var body: some View {
        VStack(spacing: 0) {
            Image(nsImage: NSApp.applicationIconImage)
                .resizable()
                .frame(width: 72, height: 72)
            Text(String(format: L("Megjelent a Scripter %@"), version.description))
                .font(.title3.weight(.semibold))
                .padding(.top, 10)
            Text(problem?.message ?? L("Telepíted most? A Scripter újraindul, és megnyitja a mostani forgatókönyveidet."))
                .font(.callout)
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
                .padding(.top, 6)
            HStack(spacing: 10) {
                Button(L(problem == nil ? "Később" : "Bezárás")) { UpdateWindow.close() }
                    .buttonStyle(WelcomeButtonStyle(isPrimary: false))
                    .keyboardShortcut(.cancelAction)
                if problem == nil {
                    Button(L("Telepítés")) {
                        Updater.shared.restart()
                    }
                    .buttonStyle(WelcomeButtonStyle(isPrimary: true))
                    .keyboardShortcut(.defaultAction)
                }
            }
            .padding(.top, 20)
        }
        .multilineTextAlignment(.center)
        .padding(EdgeInsets(top: 32, leading: 24, bottom: 24, trailing: 24))
        .frame(width: 320)
        .background(Color(nsColor: .windowBackgroundColor))
    }
}
