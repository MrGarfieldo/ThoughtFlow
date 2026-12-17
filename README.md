# ThoughtFlow

ThoughtFlow is a native Windows (WPF, .NET 8) thinking companion with a dark theme. It talks to an Ollama server on your device (default `http://localhost:11434`) and keeps every conversation locally.

## Features

- Replies stream in as they are written; **Stop** (or Esc) ends a reply early and keeps what was written.
- Replies render Markdown (headings, lists, bold/italic, code blocks, quotes), and text can be selected or copied with the **Copy** button.
- Arabic, Persian, Urdu and Hebrew text is shown right-to-left automatically, in messages, chat titles and every text box.
- Four guided starters, multiple chat tabs, search across chat titles and messages, rename / archive / export (Markdown) / delete.
- The connection status re-checks Ollama every 20 seconds and when you return to the window. Click the status pill to check right away.
- **Connection settings** lists the models installed in Ollama, so you pick one rather than typing it.

## Start on Windows

1. [Download ThoughtFlow.exe](https://github.com/MrGarfieldo/ThoughtFlow/releases/latest/download/ThoughtFlow.exe) from the latest release. ThoughtFlow is a self-contained Windows 10/11 x64 app; you do not need to install .NET or run a command.
2. Install [Ollama for Windows](https://ollama.com/download/windows), then open Ollama and download a model in its model library. Models can be large and need enough memory to run.
3. Open the downloaded `ThoughtFlow.exe`. If Windows shows a security prompt for the unsigned app, choose **More info** and **Run anyway** only if you downloaded it from this repository's Releases page.
4. ThoughtFlow connects to Ollama on this PC at `http://localhost:11434`. In **Connection settings**, choose one of the models you downloaded. If Ollama is not ready yet, start it and click the connection status to check again.

Keep `ThoughtFlow.exe` in a folder where you have permission to save files. Chats are stored in a `Chats` folder beside the app, so keeping it in its own folder makes them easy to find and back up. You can also use the optional per-user installer described below to add Start menu shortcuts.

## Build, test, install

```powershell
.\build.ps1                                   # runs tests, then publishes .\publish-chats\ThoughtFlow.exe
.\build.ps1 -CertificatePath .\thoughtflow.pfx   # same, and signs the exe
powershell -ExecutionPolicy Bypass -File .\installer\Install-ThoughtFlow.ps1 -DesktopShortcut
```

The installer is per-user (no admin). It installs to `%LOCALAPPDATA%\Programs\ThoughtFlow`, adds Start menu (and optional desktop) shortcuts, and registers ThoughtFlow under **Settings > Apps** for uninstalling. Uninstalling keeps your chats unless you pass `-RemoveData`.

Signing needs a code-signing certificate from a certificate authority (or Azure Trusted Signing) and `signtool.exe` from the Windows SDK. Unsigned builds work, but Windows SmartScreen will warn when the exe is first opened.

## Where data lives

- **Chats** are kept beside the app in `Chats\conversations.json`. If that folder can't be written to (for example under Program Files), ThoughtFlow uses `%LOCALAPPDATA%\ThoughtFlow\History\conversations.json` instead. In that case it copies, and never moves, any chats it finds beside the app.
- **Settings** are kept in `%LOCALAPPDATA%\ThoughtFlow\settings.json`.
- Saves go through a temporary file before replacing the previous copy. If a history file can't be read, ThoughtFlow keeps a recovery copy rather than overwriting it.

## Privacy

Prompts go only to the configured Ollama address. Plain HTTP is allowed only for loopback addresses; remote Ollama servers must use HTTPS. The app sends the system prompt plus the most recent 40 non-error messages of the open chat.

