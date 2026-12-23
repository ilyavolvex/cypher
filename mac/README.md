<p align="center">
  <img src="docs/icon.png" width="128" alt="Cypher app icon">
</p>

<h1 align="center">Cypher</h1>

<p align="center">Hold fn, speak, let go. Your words land at the cursor, transcribed on your Mac.</p>

Cypher is a menu bar dictation app for macOS. Hold the key and talk. When you let go, the text is
pasted into whatever app is in front: mail, chat, code editor, browser. Speech recognition runs
locally on Apple Silicon with NVIDIA's Parakeet model, so it works offline and your voice never
leaves the computer. There is no account to create and nothing to pay.

## Why the name

A cypher is the circle where rappers take turns freestyling, straight off the top of the head.
That is the feeling Cypher is built for: thoughts going from your mind to the page without a
detour through the keyboard. It is also a nod to the cipher, because what you say stays on your
Mac. The logo is that circle: seven segments, and the open eighth spot is where you step in.

## Requirements

- A Mac with Apple Silicon (M1 or later). The app is built for arm64 only.
- macOS 15 Sequoia or later.
- About 500 MB of free disk space for the speech model, downloaded once on first launch.

## Install

1. Open the [Releases page](https://github.com/ilyavolvex/cypher/releases/latest) of this repository and download the newest
   `Cypher-<version>.zip`.
2. Double-click the zip if your browser did not unpack it already, then drag `Cypher.app` into
   your Applications folder.
3. Open Cypher from Applications. macOS blocks it the first time, because the app is not
   notarized by Apple. Click **Done** in that message (not Move to Trash).
4. Open **System Settings > Privacy & Security** and scroll down to the **Security** section.
   You will see a line saying Cypher was blocked. Click **Open Anyway**, confirm with **Open
   Anyway** or **Open**, and enter your login password. The button is there for about an hour
   after step 3; if it is gone, open Cypher once more and come back.
5. Cypher appears in the menu bar and opens its setup window. It lists every step and ticks
   each one off as you go.
6. **Microphone**: click **Allow** and confirm.
7. **Accessibility**: click **Open System Settings**, then switch on Cypher in the list. This
   is what lets the shortcut work and the text be pasted.
8. **Globe key**: the default shortcut is the fn key, and macOS also reacts to it (emoji picker,
   input source or Apple's dictation). Click **Open Keyboard Settings** and set "Press Globe key
   to" to **Do Nothing**. Or choose **Use Right Option instead**, or **Skip** to leave it.
9. **Speech model**: the download (about 460 MB) starts on its own and shows its progress in the
   same window. If the connection drops, it starts again when the connection is back.
10. When every step is done the window says **Ready**. Hold the key, say a sentence, let go: your
    words appear in the field in that window. Click **Done**.

Prefer the Terminal? After step 2, this removes the download flag that makes macOS block the app,
and Cypher opens without step 4:

```sh
xattr -dr com.apple.quarantine /Applications/Cypher.app
```

Each release has a `.sha256` file next to the zip. To check your download, put both in the same
folder and run `shasum -a 256 -c Cypher-<version>.zip.sha256` there.

## First use

Click into any text field, hold **fn**, say a sentence, let go. A small pill at the bottom of the
screen shows that Cypher is listening, a short tone sounds at the start and the end, and the text is
pasted where your cursor is. Press **Escape** while holding to cancel. A recording stops by
itself after 10 minutes and is transcribed as if you had let go.

For a long dictation you do not have to hold the key. Double-tap it and keep talking: the mark in
the pill closes into a full ring to show that it keeps recording on its own. Tap the key once more
to stop, and the text is pasted as usual. Escape cancels. A key combination that starts with your
shortcut (fn and an arrow, say) still reaches the app in front and does not stop the recording.

Want to see the words while you talk? Turn on **Show text while speaking** in Settings. A small
panel above the pill fills with your words as you speak; the newest ones are a little dimmer
while Cypher is still working them out. What gets pasted is exactly the same with the panel on
or off.

If nothing in front could take the text, it is not lost: open the menu bar icon and choose
**Copy Last Dictation**. Keyboards without an fn key need another shortcut; Right Option is a
good one.

Settings live behind the menu bar icon, under **Settings…**. There you can pick another key or
key combination, tick the languages you speak, show the text while speaking, choose a microphone,
and turn on Open at login.

## Updating

Cypher does not check for updates. To update, quit Cypher from its menu, download the new zip from
the [Releases page](https://github.com/ilyavolvex/cypher/releases/latest), and replace the app in Applications. If macOS blocks the new
copy, repeat step 4 of Install.

Every release is signed with the same certificate, so macOS sees the new copy as the same app.
If it still asks for Microphone or Accessibility, grant them again. History, dictionary and
settings stay where they are.

If you build from source, pull and build again (see below).

## Build from source

You need Xcode 26 or later installed at `/Applications/Xcode.app`. The Makefile points the
build at it even when `xcode-select` points at the Command Line Tools. Clone this repository,
then in its `mac` folder:

```sh
scripts/make-signing-identity.sh
make build
```

The app lands in `builds/build-01/Cypher.app`. Each later build takes the next number and
nothing is overwritten. `make run` builds, quits the running Cypher and opens the new one.
`make test` runs the tests; the engine tests download the speech model on their first run.

Why the signing script: macOS ties the Microphone and Accessibility permissions to the app's
code signature. Without a stable identity every build is signed ad hoc, gets a new signature,
and macOS asks for both permissions again after each rebuild. The script creates a self-signed
certificate called "Cypher Signing" in your login keychain, run once, and every later build is
signed with it. It may ask for your login password once. The certificate stays on your Mac and
is only good for signing apps you build yourself. The published releases are signed with a
different key that carries the same name, so your own builds and the releases have different
signatures, and switching between them asks for the permissions once.

`make dist` produces the release zip and its checksum in `dist/`.

## Privacy

Everything you say is transcribed on your Mac. Audio is processed in memory and discarded. The
microphone opens when you press the key and closes when you let go, or, for a recording started
with a double-tap, when you tap the key again. The text shown while speaking is made on your Mac
from the same audio, stays on screen only, and is never saved, copied or sent anywhere. It is not
shown while you are typing into a password field or another app that has secure input on.

The app talks to the network for one thing: downloading the speech model from Hugging Face when it
is missing, normally once on first launch. If you add words to the dictionary, it also downloads a
small second model (about 100 MB) that helps recognise them. Both come from fixed versions that
cannot change after release. There are no analytics, no update checks and no accounts.

Cypher pastes through the clipboard. The text is marked so clipboard managers skip it and
Universal Clipboard does not offer it to your other devices, and whatever you had copied comes
back a moment later, also when you quit right after a dictation. A password copied from a
password manager is the exception: it is cleared, not put back. When Cypher cannot paste
(Accessibility is off, or the app you are typing in has secure input on, a password field for
example), the text stays on the clipboard so you can paste it yourself, and it replaces what you
had copied before. Those secure input dictations are not saved to History either. Secure input
that another app left on in the background (a browser, a terminal, a password manager) does not
block anything.

Where your data is:

- History and dictionary in `~/Library/Application Support/ai.volvex.cypher/`. A timing log
  for development (microphone name and timings, never audio or text) is written there only after
  `defaults write ai.volvex.cypher timingLog -bool true`.
- A debug copy of the audio of the last 20 dictations, off by default, is kept in `debug-audio/`
  in the same folder only after `defaults write ai.volvex.cypher keepDebugAudio -bool true`.
  It stays on your Mac, and takes blocked by secure input are never saved.
- Settings in `~/Library/Preferences/ai.volvex.cypher.plist`.
- The models in `~/Library/Application Support/FluidAudio/Models/`. Other apps built on FluidAudio
  can share this folder.

To remove everything, quit Cypher, delete it from Applications, and run:

```sh
rm -rf ~/Library/Application\ Support/ai.volvex.cypher
rm -rf ~/Library/Application\ Support/FluidAudio/Models/parakeet-tdt-0.6b-v3
rm -rf ~/Library/Application\ Support/FluidAudio/Models/parakeet-ctc-110m-coreml
defaults delete ai.volvex.cypher
tccutil reset All ai.volvex.cypher
```

## Features

- **Hold to talk.** The fn key by default. Any single modifier key, a function key, or a key combined
  with Command, Option or Control works.
- **Double-tap for hands free.** Double-tap the key and talk as long as you like; tap again to stop.
- **Text while speaking**, if you want it: your words appear above the pill as you talk. Off by
  default.
- **Pastes at the cursor** in the app in front, then puts your clipboard back.
- **Smart joining.** Every dictation ends with one space, so you can keep typing right after it.
  Cypher looks at the text around the cursor: it adds a space in front when one is missing, drops
  the capital letter when you continue a sentence, and leaves out the trailing space when a space
  or closing punctuation already follows. Joining touches nothing else.
- **No "uh", "um" or accidental repeats.** Hesitation sounds are left out, and "I I think" becomes
  "I think". Words people double on purpose, like "very very", stay. When German or Portuguese is
  among your languages, "um" stays too, because there it is a word. One switch turns this off.
- **Verbal fillers**, if you want them gone: turn on **Remove verbal fillers** in Settings and
  phrases like "you know" and "I mean" are dropped where commas set them apart. English, Russian
  and Finnish. Off by default.
- **Spoken line breaks.** Pause, say "new line" or "new paragraph", pause again, and the text breaks
  there. Inside a sentence ("add a new line of code") the words stay words. In Russian, say "новая
  строка" or "новый абзац".
- **25 European languages** with punctuation and capitals. Tick the ones you speak. When they use
  different alphabets, English and Russian for example, each dictation comes out in the one you
  used. Languages that share an alphabet are told apart by the model itself.
- **Personal dictionary** for names and terms you want spelled your way. When Cypher keeps writing a
  word wrong, put the wrong spellings under **Heard as**, separated by commas.
- **History** of everything you dictated (except into password fields), searchable, stored on
  your Mac.
- **One settings window** with General, Dictionary and History.
- **Recording pill**: a small indicator that moves with your voice while you record, with a closed
  ring while a double-tap recording runs on its own.

## Credits and licences

Cypher is released under the MIT licence, copyright 2026 Volvex AI Oy. See [LICENSE](LICENSE).

- [FluidAudio](https://github.com/FluidInference/FluidAudio) by FluidInference, Apache License 2.0.
  The speech engine Cypher runs on.
- [Parakeet TDT 0.6B v3](https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3) by NVIDIA,
  [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), in the
  [Core ML conversion](https://huggingface.co/FluidInference/parakeet-tdt-0.6b-v3-coreml) by
  FluidInference.
- [Parakeet TDT-CTC 110M](https://huggingface.co/nvidia/parakeet-tdt_ctc-110m) by NVIDIA,
  [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), in the
  [Core ML conversion](https://huggingface.co/FluidInference/parakeet-ctc-110m-coreml) by
  FluidInference, for the dictionary.

Full attributions and licence texts are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Contributing

Bug reports and pull requests are welcome. For anything bigger than a fix, open an issue first so
we can talk it through.
