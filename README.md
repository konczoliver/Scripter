<p align="center">
  <img src="windows/src/Scripter.App/Assets/Scripter.png" width="128" alt="Scripter icon">
</p>

<h1 align="center">Scripter</h1>

<p align="center">A native screenwriting app for macOS and Windows.<br>You write plain text, and Scripter gives it the standard screenplay layout.</p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="mac/screenshots/03-editor-dark.png">
    <img src="mac/screenshots/02-editor.png" width="820" alt="The Scripter editor on macOS, with the scene list beside the screenplay">
  </picture>
</p>

Scripter saves your work as [Fountain](https://fountain.io), a plain-text screenplay format, so you can open your scripts in any text editor
and in other Fountain apps. When you are done, export a print-ready PDF or a Final Draft file.

There are two native apps: one in Swift for the Mac, one in C# with WinUI 3 for Windows. They read and write the same files.

## Features

### Writing

- **Formatting as you type.** Scene headings, characters, dialogue and transitions are recognized from the text. Return starts the next
  element, and Tab switches between line types.
- **Name completion.** Characters who already have a line are suggested as you type.
- **Focus mode.** Only the paragraph you are writing stays in full color, and the line you type stays in the middle.
- **Spell checking** that underlines but never corrects by itself, and leaves your characters' names alone.
- **Find and replace**, one match at a time or all at once.

| Focus mode | Name completion |
| --- | --- |
| <img src="mac/screenshots/05-focus-mode.png" width="400" alt="Focus mode, with everything but one speech dimmed"> | <img src="mac/screenshots/21-name-completion.png" width="400" alt="The name ANNA completed after two letters"> |

### Organizing

- **Scenes** can be reordered by dragging, together with their text. Notes are listed under their scene.
- **Characters** come with the number of their scenes, lines and words. Click a name to step through every mention.
- **Snapshots** keep earlier versions inside the same file. Restore one, or copy parts of it.

| Reordering scenes | Characters | Snapshots |
| --- | --- | --- |
| <img src="mac/screenshots/19-reorder-scenes.png" width="260" alt="A scene dragged to a new place in the list"> | <img src="mac/screenshots/04-characters.png" width="260" alt="Every mention of a character, listed and highlighted"> | <img src="mac/screenshots/10-snapshots.png" width="260" alt="An earlier version open for reading"> |

### Printing and sharing

- **Print preview** in A4 or US Letter, with a title page and dual dialogue side by side.
- **Page numbers** and the document's name at the top of the pages, if you want them.
- **Locked scene numbers** for production: a scene added later becomes 12A, and the others keep their numbers.
- **Revision marks**: an asterisk beside every line that has changed since a snapshot.
- **Final Draft** (`.fdx`) files can be opened, saved and exported.

| Dual dialogue in the preview | Revision marks |
| --- | --- |
| <img src="mac/screenshots/12-preview.png" width="400" alt="Two characters speaking at once, set in two columns"> | <img src="mac/screenshots/13-revision-marks.png" width="400" alt="Asterisks in the margin beside changed lines"> |

### Look

Nine paper styles, each with a light and a dark version that follows the system. The PDF is always black on white.

| Cream Paper | Legal Pad | Blueprint |
| --- | --- | --- |
| <img src="mac/screenshots/theme-cream-paper.png" width="260" alt="The Cream Paper style"> | <img src="mac/screenshots/theme-legal-pad.png" width="260" alt="The Legal Pad style"> | <img src="mac/screenshots/theme-blueprint-dark.png" width="260" alt="The Blueprint style in dark mode"> |

The interface follows the system language: English, German, French, Spanish, Italian, Brazilian Portuguese, Polish, Hungarian, Russian,
Japanese, Korean or Simplified Chinese.

### Settings and AI assistants

- **One Settings window** for the editor, the pages, the assistants, the language and the updates.
- **Updates.** Scripter looks for new versions on GitHub as often as you choose, or only when you ask, and installs them
  itself. This is all it uses the network for, and nothing from your screenplays is sent.
- **AI assistants, if you allow them.** Turn it on in Settings, and an assistant that speaks MCP, such as Claude, can read and edit the
  screenplays you have open, and save and restore versions. It is off by default, and you can undo every edit.

| Settings | Connecting an AI assistant |
| --- | --- |
| <img src="mac/screenshots/31-settings-editor.png" width="400" alt="The Editor tab of Settings, with the paper style and the text size"> | <img src="mac/screenshots/33-settings-assistant.png" width="400" alt="The AI Assistant tab of Settings, with the lines to copy into the assistant"> |

All the pictures: [macOS](mac/screenshots) · [Windows](windows/screenshots)

## Only on the Mac

- **Quick Look.** Press Space in the Finder to read a `.fountain` or `.fdx` file as laid-out pages, without opening it.
- **Tab overview.** See every open screenplay at a glance, and start a new one from there.
- **Full screen** in the colors of the paper style you chose.
- **A toolbar you can rearrange.** Drag the buttons where you want them, or leave out the ones you never use.

<p align="center">
  <img src="mac/screenshots/30-full-screen.png" width="820" alt="Scripter in full screen, with the Blueprint style">
</p>

| Quick Look | Tab overview |
| --- | --- |
| <img src="mac/screenshots/27-quick-look.png" width="300" alt="A screenplay in Quick Look, with its pages at the side"> | <img src="mac/screenshots/26-tab-overview.png" width="500" alt="Seven open screenplays side by side"> |

<p align="center">
  <img src="mac/screenshots/28-customize-toolbar.png" width="820" alt="The toolbar's buttons laid out for dragging">
</p>

## On Windows

<p align="center">
  <img src="windows/screenshots/02-editor.png" width="720" alt="The Scripter editor on Windows 11">
</p>

Writing, organizing and printing work the same on Windows, with Windows shortcuts and tabs of its own. The main differences:

| | macOS | Windows |
| --- | --- | --- |
| Saving | automatic | asks before closing |
| Preview in the file manager | Quick Look for `.fountain` and `.fdx` | none |
| Toolbar | customizable | fixed |

## Installing

Ready-made versions are on the [Releases](../../releases) page. You can also build the app from source, as described below.

| | Needs | Good to know |
| --- | --- | --- |
| **macOS** | macOS 27 or later, Apple silicon | Open the `.dmg` file and drag Scripter onto the Applications folder. The app is not notarized by Apple, so macOS blocks a downloaded copy at first: allow it in System Settings › Privacy & Security. |
| **Windows** | Windows 11 | Run `Scripter-Setup-<version>.exe`; no administrator rights needed, and you can choose the folder. The installer is not signed, so SmartScreen may warn about it. |

New to Fountain? **Help › Open Sample Screenplay** opens a short script that uses every element of the format.

> [!IMPORTANT]
> Snapshots are stored at the end of your `.fountain` file, with the full text of the old versions. When you send a script to someone,
> export it as a PDF or a Final Draft file instead.

## Shortcuts

| | macOS | Windows |
| --- | --- | --- |
| Line type | ⌘1–⌘6 | Ctrl+1–6 |
| Bold, italic, underline | ⌘B, ⌘I, ⌘U | Ctrl+B, Ctrl+I, Ctrl+U |
| Note | ⌥⌘N | Ctrl+Shift+M |
| Title page | ⇧⌘T | Ctrl+Shift+T |
| Preview | ⇧⌘R | Ctrl+Shift+R |
| Export as PDF | ⇧⌘E | Ctrl+Shift+E |
| Focus mode | ⇧⌘F | Ctrl+Shift+F |
| Dual dialogue | ⇧⌘D | Ctrl+Shift+D |
| Find, find and replace | ⌘F, ⌥⌘F | Ctrl+F, Ctrl+H |
| New snapshot | ⌥⌘S | Ctrl+Shift+P |
| Settings | ⌘, | Ctrl+, |
| Help | ⌘? | F1 |

## Building from source

**macOS.** Needs the Command Line Tools for macOS 27; Xcode is not required. The result is `mac/Scripter.app`.

```bash
cd mac
./build_app.sh
```

`./make_dmg.sh` packs it into `mac/dist/Scripter-<version>.dmg` for downloading.

**Windows.** Needs the [.NET 10 SDK](https://dot.net/download); Visual Studio is not required. The result is
`windows\dist\Scripter-Setup-<version>.exe`, and a folder beside it that runs without installing.

```powershell
cd windows
powershell -ExecutionPolicy Bypass -File build.ps1
```

The two apps are separate projects and share no code. Their detailed notes are in Hungarian: [mac/README.md](mac/README.md) and
[windows/README.md](windows/README.md).

## License

Scripter is released under the [MIT License](LICENSE), © 2027 Oliver Koncz.

The Mac app has no third-party components. The built Windows app includes some, each under its own license, and a few of them, such as
the Windows App SDK, are not open source: see [THIRD-PARTY-NOTICES.txt](windows/THIRD-PARTY-NOTICES.txt).

Made by Oliver Koncz & Claude · [konczoliver.com](https://konczoliver.com)
