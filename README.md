<p align="center">
  <img src="docs/banner.png" alt="Shot: snip it, mark it, blur it, pin it">
</p>

<p align="center">
  <a href="https://github.com/boode-hub/Shot/releases/latest"><img src="https://img.shields.io/github/v/release/boode-hub/Shot?style=for-the-badge&color=C30000&label=download" alt="Download the latest release"></a>
  <a href="#get-started"><img src="https://img.shields.io/badge/Windows-10%20%7C%2011-8B0000?style=for-the-badge&logo=windows&logoColor=white" alt="Windows 10 | 11"></a>
  <a href="#how-it-works"><img src="https://img.shields.io/badge/PowerShell-5.1-8B0000?style=for-the-badge&logo=powershell&logoColor=white" alt="PowerShell 5.1"></a>
  <a href="#get-started"><img src="https://img.shields.io/badge/portable-no%20exe-5C0000?style=for-the-badge" alt="Portable, no exe"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-5C0000?style=for-the-badge" alt="MIT license"></a>
</p>

<p align="center">
  <a href="https://buymeacoffee.com/boode"><img src="docs/coffee.png" height="44" alt="Buy me a coffee"></a>
</p>

<p align="center">
  <img src="docs/editor.png" width="900" alt="Shot's editor: a selection with numbered steps, a highlight, a blurred line, a box, an arrow and text, with the toolbar below">
</p>

## Why Shot

| | |
|---|---|
| 📦 **Portable** | Plain text you can read: the app in `Shot.cs`, plus `Reader.dat` (what its text reader has learned), `Shot.vbs` to start it and `Remove Shot.vbs` to remove it. No installer, no `.exe`, no admin rights. Settings stay in a `data` folder beside them, so it runs from anywhere, even a USB stick. |
| ⚡ **Instant** | Press **Shift + Space** and the screen freezes under your cursor. Drag, or click a window to take just that window. |
| ✏️ **Mark it up** | Pen, highlighter, line, arrow, box, ellipse, text, blur and numbered steps, in 8 quick colours or **any colour** from the full colour panel. |
| 📌 **Pin anything** | Keep a screenshot floating above every window while you read from it, type from it or compare. |
| 🔤 **Copy the text** | Turn a screenshot into text, small and blurry text too. Shot's own reader is made for what OCR gets wrong: IPs, MACs, hashes, paths and code. You see it before it is copied. |
| 🔦 **Spotlight** | Double-tap **Ctrl**: the screen dims and a circle of light follows your cursor. Made for demos and screen shares. |
| 🔒 **Private** | Blur what others should not see. Shot never connects to the internet. |

## Get started

1. **Download** `Shot-x.y.z.zip` from the [latest release](https://github.com/boode-hub/Shot/releases/latest) and extract
   it anywhere (or `git clone https://github.com/boode-hub/Shot`).
2. **Double-click `Shot.vbs`.** The Settings window opens the first time, and the red eye appears in the tray.
3. **Press Shift + Space**, drag over what you want, mark it up, then copy, save or pin it.

Turn on **Start Shot when I log in** in Settings to keep it running: it adds this folder's `Shot.vbs` to
your start-up apps (the per-user Run key, no admin needed). Turn it off to remove it. If you move the
folder, turn it off and on again.

**To update**, click **Check for updates** in Settings (under the version), or in the tray icon's menu.
Shot goes online only then. When there is a newer release, it asks first, and installs it only once:

- the release is **signed** with Shot's own key, whose public half is built into Shot;
- the download matches its signed **checksum**;
- every file in it unpacks inside its own folder;
- the new version, unpacked beside this one, passes its own **self-check** and says it is that version.

Only then are the files replaced; the old ones are kept in `data\update-old` until the new version has
started, and anything that fails on the way leaves Shot exactly as it was. Your settings stay. You can also
extract a new release over the old folder yourself (keep `data`), or run `git pull`.

**To remove Shot**, double-click `Remove Shot.vbs`. It asks first, then:

- **Yes**: stops Shot, takes it out of start-up, and moves the folder (with your settings) to the Recycle Bin.
- **No**: stops Shot and takes it out of start-up, but keeps the files. `Shot.vbs` starts it again.

Screenshots you saved elsewhere, such as `Pictures\Shot`, are never touched.

> [!TIP]
> If Windows blocks a downloaded copy, right-click the ZIP **before** extracting, choose **Properties**,
> tick **Unblock**, then extract. A copy you get with `git clone` is not marked as downloaded.

## Spotlight

<p align="center">
  <img src="docs/spotlight.png" width="720" alt="Spotlight: the screen is dimmed except a bright circle around the cursor">
</p>

Double-tap **Ctrl** anywhere and everything goes half dark except a circle around the cursor, which
follows it across every screen. Clicks pass straight through, so you keep working while it is on.
Double-tap **Ctrl** again or press **Esc** to turn it off. Ctrl shortcuts (Ctrl + C, Ctrl + click) never
trigger it, and it gets out of the way when you take a screenshot.

## Copy the text

<p align="center">
  <img src="docs/ocr.png" width="720" alt="The text preview: the screenshot on top, what Shot read below it, and buttons to flip through readings, read harder, retake or copy">
</p>

Select an area and press **Ctrl + T** (on a pin too). Shot shows what it read before anything is copied:

- **Edit** the text if something is off, then **Copy** (or **Enter**). **Esc** closes it.
- **◀ ▶** flip through what each way of reading saw, if one of them got a line better.
- **Read harder** reads it more ways (slower). **Retake** takes the screenshot again.
- **Fix IPs, MACs, numbers** is on by default. Untick it to see exactly what was read.

**How it reads.** Windows OCR expects words, so it skips or "corrects" what is not one. Shot has its own
reader beside it: a small neural network (`Reader.dat`, 0.6 MB) trained on drawings of random addresses,
hashes, paths, code and words in some 45 fonts, sharp and blurred, large and small. Shot finds the lines of text by their pixels
and reads each one letter by letter. Where its own reader is unsure, or for alphabets it does not know,
Windows OCR's readings decide (several of them, voted on), and Windows also settles `l`, `I` and `1` in
ordinary words. Everything runs on your PC; no picture leaves it.

Measured on browser screenshots of text in 19 fonts at 11 to 16 px. "Exactly right" means every
character of an IP, MAC, IPv6, GUID, hash, key, date, path, URL or the like:

| Exactly right | Windows OCR readings only (2.8) | Now |
|---|---|---|
| Fonts it was trained on | 42% | **96%** |
| Fonts it had never seen | 47% | **94%** |
| Low resolution (shrunk to 75%, JPEG), fonts it was trained on | 10% | **86%** |
| Low resolution, fonts it had never seen | 19% | **84%** |

What stays hard: tiny blurred text, and random codes in fonts that draw `I` and `l` the same. Check those
against the picture above the text.

After reading, look-alike letters in addresses, GUIDs, hashes and numbers are put right:
`l92.168.l.1O` → `192.168.1.10`, `0O:1a:2b:3c4d:5e` → `00:1a:2b:3c:4d:5e`. Words stay as they are.

## Shortcuts

**Capture**: drag to select, **click** a window to take just that window, **Ctrl + A** for the whole
screen, or **Ctrl + C** straight away to copy what is highlighted. Drag the selection or use the arrow keys
to move it, and the handles to resize it.

| Tool | Key | | Tool | Key |
|---|:-:|---|---|:-:|
| Move / resize | **V** | | Rectangle | **R** |
| Pen | **P** | | Ellipse | **E** |
| Highlighter | **H** | | Text | **T** |
| Line | **L** | | Blur | **B** |
| Arrow | **A** | | Numbered steps | **N** |

Colours **1–8**, or **0** (the colour wheel in the palette) for any colour: the full Windows colour panel
with a spectrum, RGB / HSL values and 16 custom slots Shot remembers · size **mouse wheel** or **[ ]** ·
hold **Shift** for straight lines, squares and circles · **Ctrl + Z / Ctrl + Y** undo and redo.

| Finish | Keys |
|---|---|
| Copy | **Ctrl + C**, **Enter**, or double-click |
| Save | **Ctrl + S** (quick save to the folder: **Ctrl + Shift + S**) |
| Pin to the screen | **Ctrl + P** or **F3** |
| Copy the text (OCR), with a preview | **Ctrl + T** |
| Cancel | **Esc** or right-click |

**Pins** stay on top: drag to move, drag an **edge or corner** to resize (it keeps its shape), **wheel** to zoom,
**0** for actual size, **Ctrl + C / S / T** to copy, save or copy the text, **Esc** or double-click to close,
right-click for a menu. Point at a pin for its **✎**, **–** and **×** buttons:

- **✎ Edit** (or **E**) opens the pin in the editor with the whole toolbar: blur, boxes, circles, arrows,
  text, steps. **Pin** (Ctrl + P) or **Enter** puts the result back in the pin; **Copy** and **Save** do too,
  and copy or save it; **Esc** leaves the pin as it was.
- **Crop** (**C**, or right-click) opens it with the selection's edges ready to drag in; **Pin** keeps that part.
- **–** (or **M**) minimizes it to the taskbar; clicking it there brings it back on top.
- **Ctrl + wheel** (or right-click, **See-through**) fades it, down to 20%, to lay it over a window and compare.

Pins step aside while you take the next screenshot;
turn on **Show pins in screenshots** in Settings to keep them in it, for example to capture two pins side by
side (then a click in the editor picks a pin, like a window).

## Settings

<img src="docs/settings.png" width="380" align="right" alt="Shot's Settings window">

Open them from the tray icon, or double-click `Shot.vbs` again while Shot runs.

- **Capture**: the shortcut (click **Change** and press the keys), and whether pins stay in your screenshots.
- **Saving**: the screenshots folder, whether Save asks where or saves straight to the folder, and
  whether saving also copies. The folder belongs to whoever uses this copy: by default their own
  `Pictures\Shot`, so a copy you pass to a friend saves on their PC in their profile, not yours.
- **Startup**: start Shot when you log in.

A global shortcut belongs to Shot everywhere, so while Shot runs, Shift + Space no longer types a space in
other apps. If that gets in the way, pick something else, for example Print Screen or Ctrl + Shift + S.

<br clear="right">

## How it works

The app is the C# in `Shot.cs`: WinForms windows, GDI+ drawing, the Windows OCR engine. `Shot.ps1` compiles it
with the .NET Framework that ships with Windows the first time it starts, and keeps the result in `data\`
(named after a fingerprint of `Shot.cs`, so an update compiles again by itself). After that, Shot is ready
about a second after you double-click `Shot.vbs`, which only starts `Shot.ps1` without a console window.
Delete `data\Shot-*.dll` whenever you like; it is made again.

| File | What it is |
|---|---|
| `Shot.vbs` | Double-click to start Shot |
| `Remove Shot.vbs` | Double-click to remove Shot (asks first; runs `Remove.ps1`) |
| `Shot.cs` | The app |
| `Shot.ps1` | Starts the app, and connects it to Windows OCR |
| `Reader.dat` | What Shot's own text reader has learned: numbers, not code |
| `data\` | Your settings, made on first start |

```
Shot.vbs                              double-click to run (no console window)
powershell -File Shot.ps1 -Capture    run and capture right away
powershell -File Shot.ps1 -Settings   run and open Settings
powershell -File Shot.ps1 -Test       self-check: prints ok or what failed
```

## Support

Shot is free and always will be. If it saves you time, a coffee keeps it going. ☕

<p align="center">
  <a href="https://buymeacoffee.com/boode"><img src="docs/coffee.png" height="56" alt="Buy me a coffee"></a>
</p>

## License

[MIT](LICENSE) © 2026 boode-hub
