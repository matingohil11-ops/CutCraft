# Testing Guide for CutCraft

Thank you for helping test **CutCraft**! This guide covers first-launch SmartScreen prompts, where to find log files, and what information helps us diagnose and fix bugs quickly.

---

## 1. Setup & Requirements

- **OS:** Windows 10 version 1809 (build 17763) or later, or Windows 11 (x64).
- **Single-file executable:** Download `CutCraft.exe` and run it directly — no ZIP extraction required.
- **First launch:** CutCraft unpacks its built-in `ffmpeg.exe`, `ffprobe.exe`, `FFMPEG-LICENSE.txt`, and `THIRD-PARTY-NOTICES.txt` once into `%LocalAppData%\CutCraft\tools\<hash>\` with an accessible setup progress window. Subsequent launches reuse those files immediately.
  - Ensure roughly 400 MB of free disk space is available under `%LocalAppData%` for first-time setup.
  - If `ffmpeg.exe` or `ffprobe.exe` cannot be found or unpacked, CutCraft displays a startup warning with instructions on how to install FFmpeg or re-download `CutCraft.exe`.

---

## 2. Windows SmartScreen Warning

Because pre-release and community test builds are not yet code-signed with an EV certificate, Windows Defender SmartScreen may show **"Windows protected your PC"** the first time you run `CutCraft.exe`.

To launch CutCraft past SmartScreen:

1. In the **Windows protected your PC** dialog, click or activate **More info** (just below the description text).
2. Click or activate **Run anyway** at the bottom of the dialog.

> **Keyboard / Screen Reader (NVDA, JAWS, Narrator):** Press `Tab` until focus reaches the **More info** link, press `Enter` or `Space`, then `Tab` to **Run anyway** and press `Enter`.

---

## 3. Where the Logs Are

CutCraft writes daily diagnostic logs and updater logs to:

```text
%LocalAppData%\CutCraft\Logs
```

- **Application log:** `cutcraft_YYYYMMDD.log` (contains startup diagnostics, WPF rendering tier, OS version, media preview warnings/HRESULTs, and unhandled exceptions)
- **Updater log:** `updater.log` (records update installs, backup locations, and any copy/restore errors)

### Quick ways to open the log folder

- **From inside CutCraft:** Open the top menu **Help** > **Open log folder**.
- **From Windows:** Press `Win + R`, paste `%LocalAppData%\CutCraft\Logs`, and press `Enter`.

> Note: When the auto-updater installs a new version, it downloads into `%LocalAppData%\CutCraft\updates` and stores a backup of only the previous `CutCraft.exe` at `%LocalAppData%\CutCraft\Backup\previous` so it can restore automatically if replacing the executable fails.

---

## 4. What to Include in a Bug Report

When opening an issue on GitHub, please include:

1. **CutCraft version:** Shown in **Help** > **About CutCraft** or the bottom-right status bar (e.g., `v1.1.8`).
2. **Windows version & build:** Press `Win + R`, run `winver`, and note the version/build (e.g., `Windows 11 23H2 Build 22631`).
3. **Screen reader / assistive tech (if applicable):** Name and version (e.g., `NVDA 2024.4`, `JAWS`, `Narrator`).
4. **Steps to reproduce:** Clear numbered steps leading up to the problem (e.g., import clip -> split at playhead -> export MP4).
5. **Expected vs. actual behavior:** What you expected to happen and what actually happened, including any error dialog text or screenshot.
6. **Log file(s):** Attach the relevant `cutcraft_YYYYMMDD.log` (and `updater.log` if reporting an update issue) from `%LocalAppData%\CutCraft\Logs`.
7. **Media file info (for playback/export bugs):** File extension, resolution, frame rate, and codec if known.

---

## 5. Quick Tester Smoke Checklist

- [ ] Launch `CutCraft.exe` directly (passing SmartScreen via **More info** > **Run anyway**).
- [ ] On first launch, confirm the setup progress dialog unpacks `ffmpeg.exe` and `ffprobe.exe` into `%LocalAppData%\CutCraft\tools\<hash>\`, and subsequent launches skip it.
- [ ] Click **Help** > **Open log folder** and confirm `%LocalAppData%\CutCraft\Logs` opens with today's log file.
- [ ] Import a video/audio/image file, play/pause (`Space`), split (`S`), undo/redo (`Ctrl+Z` / `Ctrl+Y`), and export an MP4.
- [ ] Verify keyboard navigation and screen reader announcements in the status bar and dialogs.
