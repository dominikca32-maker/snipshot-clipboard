<img src="docs/icon.png" width="72" alt="">

# Snipshot Clipboard

**English** · [Deutsch](README.de.md) · [Español](README.es.md)

**Clipboard history for [Snipshot](https://github.com/dominikca32-maker/snipshot): press `Win` + `V` and pick what you copied earlier.**

![The history window](docs/history.png)

- **Text, pictures and files.** The last 300 entries, up to 60 of them pictures. The formatting is kept; `Shift` + `Enter` pastes plain text.
- **Search.** Just start typing.
- **Snippets.** Keep texts you need often, under a name of your own.
- **Stays on your PC.** The history is encrypted with your Windows account. The add-on never goes online. Snippets are a readable text file, so keep passwords out of them.
- **Skips secrets.** What password managers mark as confidential is not recorded.
- **English, German and Spanish**, in the colours of your Snipshot theme.

While Snipshot is running, `Win` + `V` opens this history instead of the one built into Windows. You can pick another key in the setup or the settings.

## Get it

Get [Snipshot 1.3.0 or later](https://github.com/dominikca32-maker/snipshot/releases/latest). In the setup, **Clipboard history** is already ticked, and Snipshot downloads it for you when you click **Download and continue**. Later you find it in the settings under **Extras**.

## Keys

| Key | What it does |
| --- | --- |
| `Enter` or click | Paste |
| `Shift` + `Enter` | Paste without formatting |
| `Ctrl` + `1` to `9` | Paste that row |
| `Ctrl` + `C` | Copy only |
| `Ctrl` + `B` | Keep as a snippet |
| `Ctrl` + `N`, `F2` | New snippet, edit snippet |
| `Tab` | Switch between history and snippets |
| `Del` | Delete the entry |
| `Esc` | Clear the search, then close |

## Build

Uses the C# compiler that ships with Windows, nothing to install:

```powershell
.\build.ps1 -Snipshot C:\Tools\Snipshot\Snipshot.exe
```

Put `Clipboard.dll` into the `Addons` folder next to `Snipshot.exe` and restart Snipshot.

## License

[MIT](LICENSE)
