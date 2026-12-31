import Foundation
import ScripterKit

// Started by an AI assistant, it passes requests on to the running app and shows nothing itself.
if CommandLine.arguments.contains(MCPBridge.argument) {
    MCPBridge.run()
} else {
    ScripterApp.main()
}
