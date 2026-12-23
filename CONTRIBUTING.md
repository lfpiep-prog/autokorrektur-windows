# Mitmachen

Issues und Pull Requests gern auf Deutsch oder Englisch. *(Issues and pull requests are welcome in German or English.)*

## Falsche Korrektur melden

Bitte angeben: was du getippt hast, was daraus wurde, was richtig wäre und in welchem Programm. Keine privaten Texte einfügen, ein ausgedachter Satz mit demselben Fehler reicht.

## Aufbau

| Datei | Aufgabe |
|---|---|
| `Quelle/Autokorrektur.cs` | Tastatur-Hook, Infofeld, Sprachlogik (C# 5, .NET Framework) |
| `Satzzeichen/satzzeichen.js` | Tokenizer und Satzzeichen-Modell |
| `Satzzeichen/dienst.js` | lokaler Dienst dafür, Port 8932 |
| `Quelle/Testsaetze.txt` | Testsätze im Format `getippt => erwartet` |
| `Einrichten.ps1` | Downloads, Prüfsummen, Bauen, Autostart |

LanguageTool läuft auf Port 8931. Das Projekt nutzt den Compiler aus Windows, deshalb nur Sprachmittel bis C# 5 (kein `$""`, kein `?.`).

## Ändern und testen

1. `Einrichten.ps1` ausführen. Vorhandenes wird übersprungen, danach dauert ein Durchlauf nur Sekunden.
2. Testsätze prüfen, es wird dabei nichts getippt:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\Quelle\Testen.ps1
   ```
3. Zu jeder Regeländerung einen Testsatz ergänzen, möglichst auch einen, der **unverändert** bleiben muss.

`--tipptest` erzeugt echte Tastendrücke. Währenddessen nicht tippen oder klicken.

## Grundsätze

- Getippter Text verlässt den Rechner nicht und wird nicht protokolliert.
- Lieber einen Fehler stehen lassen als etwas Richtiges ändern.
- Der Tastatur-Hook muss sofort antworten, sonst hängt Windows ihn ab. Nichts Langsames in `OnKey`.
