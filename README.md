# Autokorrektur für Windows

*[English version](README.en.md)*

Autokorrektur für Deutsch und Englisch in fast allen Windows-Programmen. Alles läuft lokal, dein Text verlässt den Rechner nicht.

| Wann | Was passiert |
|---|---|
| Leertaste | Das letzte Wort wird korrigiert: `automatishc` → `automatisch` |
| `.` `!` `?` und Leertaste | Der Satz wird geprüft: `Ich glaube das er kommt.` → `Ich glaube, dass er kommt.` |
| Enter | Der ganze Absatz wird geprüft. Text ohne Satzzeichen wird in Sätze getrennt |

Beispiel für Enter: `kannst du mir die datei schicken ich brauche sie bis morgen` → `Kannst du mir die Datei schicken? Ich brauche sie bis morgen.`

## Datenschutz

Das Programm liest über einen Tastatur-Hook mit, was du tippst. Anders geht eine systemweite Autokorrektur nicht. Deshalb ganz offen:

- Der Text des aktuellen Absatzes liegt nur im Arbeitsspeicher. Nach einem Klick oder Pfeiltasten liest das Programm die aktuelle Zeile aus dem Eingabefeld, um deinen Text davor wiederzufinden.
- Geprüft wird über zwei Dienste, die nur auf `127.0.0.1` lauschen. Nach der Einrichtung baut das Programm selbst keine Verbindung ins Internet auf.
- Auf die Festplatte kommen nur deine Listen: `Meine Wörter.txt`, `Ausnahmen.txt` und `Abgeschaltete Regeln.txt`. Nimmst du eine Korrektur zurück, landet das betroffene Wort oder die Textstelle dort.
- Ab Werk gibt es kein Protokoll. Nur wenn du im Programmordner eine Datei `Diagnose an.txt` anlegst und neu startest, entsteht `Diagnose.txt`. Darin stehen Uhrzeiten, Programmnamen, Textlängen und Abläufe, aber kein getippter Text.
- Passwort- und andere Geheimfelder (etwa PIN, TAN oder API-Key) werden am Feldtyp oder am Feldnamen erkannt und ausgelassen. Meldet ein Programm beides nicht, klappt das nicht.

Virenscanner können bei Programmen mit Tastatur-Hook anschlagen. Der Code steckt in einer Datei: [Quelle/Autokorrektur.cs](Quelle/Autokorrektur.cs).

## Einrichten

Voraussetzungen: Windows 11 (64 Bit), rund 2 GB freier Arbeitsspeicher und 2 GB Speicherplatz. Entwicklerwerkzeuge brauchst du nicht, gebaut wird mit dem Compiler, der in Windows steckt.

1. Repo herunterladen und entpacken
2. `Einrichten.bat` doppelklicken

Das Skript lädt rund 1,6 GB von den Originalquellen, prüft die Prüfsummen, baut das Programm nach `%USERPROFILE%\Tools\Autokorrektur` und trägt es in den Autostart ein. Ohne das Satzzeichen-Modell (spart gut 1,3 GB):

```powershell
powershell -ExecutionPolicy Bypass -File .\Einrichten.ps1 -OhneSatzzeichen
```

Nach dem Start ist das Symbol „Ab“ neben der Uhr etwa eine Minute grau. Bei Grün wird korrigiert.

**Entfernen:** Programm über das Symbol beenden, dann den Ordner `Tools\Autokorrektur` und die Verknüpfung `Autokorrektur` im Autostart-Ordner (`shell:startup`) löschen.

## Bedienen

- **Strg+Alt+Z** nimmt die letzte Korrektur zurück. Wörter und Regeln merkt es sich. Nach Enter geht das nur, solange der Text noch im Feld steht.
- **Strg+Alt+K** pausiert.
- **Rechtsklick auf das Symbol:** Programme ausnehmen, eigene Wörter und Regeln bearbeiten.

Terminals, Code-Editoren, Passwortmanager und Spiele sind ab Werk ausgenommen.

## Bekannte Grenzen

- Junges Projekt: bisher auf einem Laptop getestet, automatisch nur in einem Edge-Eingabefeld und einem einfachen Windows-Textfeld.
- Nach einem Mausklick oder Pfeiltasten wird der Text davor nur wieder aufgenommen, wenn du ihn selbst getippt hast und das Programm ihn lesbar macht. Steht der Cursor bei Enter mitten im Text, wird nur in bekannten Chat-Programmen der ganze Absatz korrigiert.
- Das Satzzeichen-Modell wurde mit Nachrichtentexten trainiert und trennt Umgangssprache manchmal falsch.
- LanguageTool übersieht Fehler wie „ein schönes Tag“.
- Programme, die als Administrator laufen, werden nicht korrigiert.

## Mitmachen

Siehe [CONTRIBUTING.md](CONTRIBUTING.md). Gute Einstiege: falsche Korrekturen als Testsatz melden, weitere Programme testen, weitere Sprachen.

## Lizenz

Der Code steht unter der [MIT-Lizenz](LICENSE). Die Bestandteile, die das Skript lädt, liegen nicht in diesem Repo und haben eigene Lizenzen:

| Bestandteil | Lizenz |
|---|---|
| [LanguageTool 6.6](https://github.com/languagetool-org/languagetool) | LGPL 2.1 |
| [Eclipse Temurin 21](https://adoptium.net) | GPL 2 mit Classpath Exception |
| [Node.js](https://github.com/nodejs/node) | MIT |
| [ONNX Runtime](https://github.com/microsoft/onnxruntime) | MIT |
| [XLM-RoBERTa Punctuation](https://huggingface.co/1-800-BAD-CODE/xlm-roberta_punctuation_fullstop_truecase) | Apache 2.0 |
