import Foundation

/// The interface follows the macOS system language; there is no setting for it. The Hungarian text
/// is the key, and its translations come from Resources/translations.txt. SwiftUI looks up its own
/// string literals the same way. This is for text that is not a literal at the point of display.
public func L(_ key: String) -> String {
    Bundle.main.localizedString(forKey: key, value: key, table: nil)
}

/// `word` is the Hungarian unit, as in the keys "%d oldal" and "1 oldal".
func countText(_ count: Int, _ word: String) -> String {
    count == 1 ? L("1 \(word)") : String(format: L("%d \(word)"), count)
}
