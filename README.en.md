# Autocorrect for Windows

*[Deutsche Version](README.md)*

Autocorrect for German and English in almost any Windows app. Everything runs locally; your text never leaves your machine. The user interface and code comments are in German.

| When | What happens |
|---|---|
| Space | The last word is corrected: `becuase` → `because` |
| `.` `!` `?` then space | The sentence is checked: `She dont like it.` → `She doesn't like it.` |
| Enter | The whole paragraph is checked. Text without punctuation is split into sentences |

## Privacy

The program reads what you type through a keyboard hook. System-wide autocorrect cannot work without one, so here is exactly what it does:

- The current paragraph is held in memory only. After a click or arrow key, the program reads the current line from the input field to find your earlier text again.
- Checking uses two services that listen on `127.0.0.1` only. After setup, the program itself opens no internet connections.
- Only your lists are written to disk: `Meine Wörter.txt` (words), `Ausnahmen.txt` (excluded apps) and `Abgeschaltete Regeln.txt` (disabled rules). Undoing a correction stores the word or passage concerned there.
- There is no log by default. Only if you create a file named `Diagnose an.txt` in the program folder and restart does it write `Diagnose.txt`, which holds times, app names, text lengths and processing steps, but no typed text.
- Password and other secret fields (such as PIN, OTP or API key) are recognised by field type or field name and skipped. This fails if an app reports neither.

Antivirus tools may flag programs that use a keyboard hook. The code is in one file: [Quelle/Autokorrektur.cs](Quelle/Autokorrektur.cs).

## Setup

You need 64-bit Windows 11, about 2 GB of free memory and 2 GB of disk space. No developer tools are required; it builds with the compiler that ships with Windows.

1. Download and extract this repo
2. Double-click `Einrichten.bat`

The script downloads about 1.6 GB from the original sources, verifies checksums, builds into `%USERPROFILE%\Tools\Autokorrektur` and adds an autostart entry. Pass `-OhneSatzzeichen` to `Einrichten.ps1` to skip the punctuation model. The tray icon "Ab" is grey for about a minute, then turns green.

**To remove it:** quit from the tray icon, then delete the `Tools\Autokorrektur` folder and the `Autokorrektur` shortcut in `shell:startup`.

## Usage

- **Ctrl+Alt+Z** undoes the last correction and remembers the word or rule. After Enter this only works while the text is still in the field.
- **Ctrl+Alt+K** pauses.
- **Right-click the tray icon** to exclude apps or edit your words and rules.

## Known limits

- Young project: tested on one laptop so far, and automatically only in an Edge input field and a plain Windows text box.
- After a mouse click or arrow key, earlier text is only picked up again if you typed it yourself and the app exposes it. If the cursor is in the middle of the text when you press Enter, the whole paragraph is corrected only in known chat apps.
- The punctuation model was trained on news text and sometimes splits informal text wrongly.
- Apps running as administrator are not corrected.

## Contributing and licence

See [CONTRIBUTING.md](CONTRIBUTING.md); issues in English are welcome. The code is [MIT licensed](LICENSE). Downloaded components keep their own licences, listed in the [German README](README.md#lizenz).
