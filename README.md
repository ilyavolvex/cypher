<p align="center">
  <img src="docs/icon.png" width="128" alt="Cypher app icon">
</p>

<h1 align="center">Cypher</h1>

<p align="center">Press a key, talk, and Cypher types what you say into any app.<br>
Free and open source speech to text for Mac and Windows. The speech recognition runs on your own computer.</p>

<p align="center">
  <img src="docs/demo.gif" width="900" alt="Cypher on a Mac: the pill at the bottom of the screen listens, the words show up while speaking, and the sentence 'Computer, make me rich and famous, make no mistakes.' lands in the text box">
</p>

## Download

- **Mac:** [Cypher for Mac](https://github.com/ilyavolvex/cypher/releases/latest), the file `Cypher-<version>.zip`
- **Windows:** [Cypher for Windows](https://github.com/ilyavolvex/cypher/releases/latest), the file `Cypher-<version>-windows-x64-Setup.exe` (or the portable `.zip`)

Every release lists a `SHA256SUMS.txt` with the checksum of each file.

## Install on Mac

You need a Mac with Apple Silicon (M1 or later) running macOS 15 Sequoia or newer, and about
500 MB of free disk space for the speech model.

1. Unzip the download and drag `Cypher.app` into your Applications folder.
2. Open Cypher. The app is not notarized by Apple, so macOS stops it the first time. Click
   **Done** in that message.
3. Open **System Settings > Privacy & Security**, scroll down to **Security**, and click
   **Open Anyway** next to the line about Cypher. Confirm and enter your login password.
4. Cypher appears in the menu bar and opens its setup window, which ticks off each step:
   - **Microphone**: click **Allow**. Cypher needs it to hear you while you hold the key.
   - **Accessibility**: click **Open System Settings** and switch Cypher on. This lets the
     shortcut work in every app and lets Cypher paste the text where your cursor is.
   - **Globe key**: the default key is fn, and macOS reacts to it too. Set "Press Globe key to"
     to **Do Nothing**, or switch Cypher to Right Option.
   - **Speech model**: the download (about 460 MB) starts by itself and runs once.
5. When the window says **Ready**, hold the key, say a sentence and let go. Click **Done**.

If you prefer the Terminal, this removes the download flag after step 1, and you can skip step 3:

```sh
xattr -dr com.apple.quarantine /Applications/Cypher.app
```

## Install on Windows

You need a 64-bit (x64) PC with Windows 10 or Windows 11, and about 700 MB of free disk space
for the speech model.

**Installer (recommended)**

1. Run `Cypher-<version>-windows-x64-Setup.exe`. It installs for your user account, so no
   admin password is needed.
2. Windows shows "Windows protected your PC" because the installer is not code signed. Click
   **More info**, then **Run anyway**.
3. Cypher adds itself to the Start menu. If it did not open by itself, open it from there.
4. The setup window downloads the speech model once (about 670 MB). When it says **Ready**,
   hold Right Ctrl, say a sentence and let go. Click **Done**.

**Portable zip**

1. Right-click the zip and choose **Extract All**.
2. Open the `Cypher` folder and run `Cypher.exe`. If Windows shows the same warning, click
   **More info**, then **Run anyway**.
3. Finish the setup window as in step 4 above.

Cypher lives in the tray. Windows 11 may tuck new tray icons behind the arrow next to the clock.

## How to use

Click into any text field, hold the key and talk. When you let go, your words are pasted where
the cursor is, in whatever app is in front. A small pill at the bottom of the screen shows that
Cypher is listening.

| | Mac | Windows |
|---|---|---|
| Default key | fn | Right Ctrl |
| Menu | menu bar icon | tray icon |

- **Hold** the key for a quick sentence. Let go to paste.
- **Double-tap** the key for a long dictation, keep talking without holding, and tap it once more
  to stop.
- **Escape** cancels a recording.
- A recording stops by itself after 10 minutes and is pasted as if you had let go.
- If no app could take the text, open the menu and choose **Copy Last Dictation**.
- Pause, say "new line" or "new paragraph", and pause again to break the text there. In Russian,
  say "новая строка" or "новый абзац".

Cypher leaves out "uh" and "um" and turns an accidental "I I think" into "I think". One switch
turns this off. If you also want phrases like "you know" and "I mean" gone, turn on
**Remove verbal fillers** in Settings. It works in English, Russian and Finnish.

Settings open from the menu with **Settings…**. There you can pick another key or key
combination, tick the languages you speak (25 European languages), turn on
**Show text while speaking**, choose a microphone and turn on **Open at login**. The
**Dictionary** tab keeps names and terms spelled your way. When Cypher keeps writing a word wrong,
put the wrong spellings under **Heard as**, separated by commas. **History** keeps a searchable list
of what you dictated, stored on your computer.

## Privacy

Speech recognition runs on your computer. Your audio is processed in memory and is never sent
anywhere. The microphone opens when you press the key and closes when the recording ends.

Cypher goes online for one thing: downloading the speech model from Hugging Face
(`huggingface.co`), normally once on first launch. The model files are pinned to fixed versions.
On the Mac, adding words to the dictionary also downloads a small second model (about 100 MB)
from the same place. There are no analytics, no update checks and no accounts.

Cypher pastes through the clipboard and puts back what you had copied a moment later. Dictations
into password fields are not saved to History.

Where your data lives:

- **Mac:** history and dictionary in `~/Library/Application Support/ai.volvex.cypher/`, settings
  in `~/Library/Preferences/ai.volvex.cypher.plist`, models in
  `~/Library/Application Support/FluidAudio/Models/`.
- **Windows:** settings and dictionary in `%APPDATA%\Cypher`, history and the model in
  `%LOCALAPPDATA%\Cypher Data`. Uninstalling removes `Cypher Data`.

More detail per platform is in [mac/README.md](mac/README.md).

## Build from source

**Mac.** Needs Xcode 26 or later in `/Applications/Xcode.app`.

```sh
cd mac
scripts/make-signing-identity.sh   # once: a local signing identity, so macOS keeps permissions across builds
make build                         # the app lands in builds/build-01/Cypher.app
make test                          # runs the tests
```

**Windows.** Needs the .NET SDK 10.0.404 (pinned in `windows/global.json`) and Python 3, which
the build uses to fetch the Visual C++ runtime files. It builds on Windows or on a Mac.

```sh
cd windows
dotnet test Cypher.sln
dotnet publish src/Cypher.Win/Cypher.Win.csproj -c Release -r win-x64 -o artifacts/win-x64
```

`scripts/release.sh` (run from a macOS shell) runs every test and builds the installer and the
portable zip into `windows/dist/`.

## License

The code is MIT licensed: use it, change it, share it and sell it ([LICENSE](LICENSE)). The name
"Cypher" and the Cypher logo are not part of that license, so a fork or a product built from this
code needs its own name and logo and must not present itself as Cypher or as coming from Volvex AI
([TRADEMARK.md](TRADEMARK.md)).

Third-party parts and the speech model are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
