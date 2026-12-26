<img src="docs/icon.png" width="72" alt="">

# Snipshot Clipboard

[English](README.md) · **Deutsch** · [Español](README.es.md)

**Zwischenablage-Verlauf für [Snipshot](https://github.com/dominikca32-maker/snipshot): `Win` + `V` drücken und auswählen, was du vorhin kopiert hast.**

![Das Verlaufsfenster](docs/history.de.png)

- **Texte, Bilder und Dateien.** Die letzten 300 Einträge, davon bis zu 60 Bilder. Die Formatierung bleibt erhalten; `Umschalt` + `Enter` fügt nur den Text ein.
- **Suche.** Einfach lostippen.
- **Textbausteine.** Texte, die du oft brauchst, bleiben unter einem eigenen Namen.
- **Bleibt auf deinem PC.** Der Verlauf ist mit deinem Windows-Konto verschlüsselt. Das Add-on geht nie ins Internet. Textbausteine liegen als lesbare Textdatei, also bitte keine Passwörter hineinschreiben.
- **Lässt Geheimes aus.** Was Passwortmanager als vertraulich kennzeichnen, wird nicht aufgenommen.
- **Deutsch, Englisch und Spanisch**, in den Farben deines Snipshot-Designs.

Solange Snipshot läuft, öffnet `Win` + `V` diesen Verlauf statt des Verlaufs von Windows. Eine andere Taste wählst du in der Einrichtung oder in den Einstellungen.

## Herunterladen

Hol dir [Snipshot 1.3.0 oder neuer](https://github.com/dominikca32-maker/snipshot/releases/latest). In der Einrichtung ist **Zwischenablage-Verlauf** schon angehakt, und Snipshot lädt es mit **Laden und weiter** für dich. Später findest du es in den Einstellungen unter **Extras**.

## Tasten

| Taste | Was sie macht |
| --- | --- |
| `Enter` oder Klick | Einfügen |
| `Umschalt` + `Enter` | Ohne Formatierung einfügen |
| `Strg` + `1` bis `9` | Diese Zeile einfügen |
| `Strg` + `C` | Nur kopieren |
| `Strg` + `B` | Als Textbaustein behalten |
| `Strg` + `N`, `F2` | Neuer Textbaustein, Textbaustein ändern |
| `Tab` | Zwischen Verlauf und Textbausteinen wechseln |
| `Entf` | Eintrag löschen |
| `Esc` | Suche leeren, dann schließen |

## Bauen

Mit dem C#-Compiler, der in Windows steckt, ohne Installation:

```powershell
.\build.ps1 -Snipshot C:\Tools\Snipshot\Snipshot.exe
```

Lege `Clipboard.dll` in den Ordner `Addons` neben `Snipshot.exe` und starte Snipshot neu.

## Lizenz

[MIT](LICENSE)
