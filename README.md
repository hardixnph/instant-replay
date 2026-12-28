# Instant Replay

Keeps the last few minutes of your main screen and PC sound, and saves them when you press a key. It lives in the tray and never records a microphone.

- **Alt+F10** saves the replay. Recording goes on while it saves.
- **Alt+Shift+F10** turns replay on or off.
- **Tray icon** (right-click): length, FPS, quality, folder, config, start with Windows. Red is recording, grey is off, yellow is a problem.

Clips go to `Videos\Replays\<game or app>\`.

## Install

Download `InstantReplay-Setup.exe` from the latest release and run it. It installs for your user only, needs no administrator rights and includes everything it uses.

The installer is not signed, so Windows may say it protected your PC: choose **More info**, then **Run anyway**.

You need 64-bit Windows 11 and a graphics chip with a hardware H.264 encoder. It has only been tested on Intel UHD 770 with one 1440p monitor.

## Settings

Use the tray menu, or choose **Open config**. Changes apply as soon as you save the file (`%APPDATA%\InstantReplay\config.ini`). A mistake in it is reported and the last good value stays.

Memory use is about minutes x Mbps x 15 MB: roughly 2.2 GB for the default 5 minutes at 30 Mbps. Choose a shorter length or lower quality to use less.

## Good to know

- **Yellow border around the screen?** Windows draws it while an app captures the screen. Turn on everything under **Settings > Privacy & security > Screenshot borders**, then turn replay off and on with Alt+Shift+F10.
- Only the main monitor is recorded.
- Recordings may contain a rare hitch of about a quarter of a second.
- Pausing, sleep, or changing FPS or quality starts a fresh buffer. Changing the length does not.
- Copy-protected video, such as Netflix, may be black.
- The "Replay saved" message may be hidden behind a game in exclusive fullscreen; the sound still plays.
- Only one program can own a hotkey. If another replay app uses Alt+F10, close it or change the hotkey.
- Problems are written to `%LOCALAPPDATA%\InstantReplay\log.txt`.

## Build

Needs the .NET 10 SDK. Run `install.ps1` to build, install and start. `installer\build.ps1` makes the setup file and also needs Inno Setup 6.

Tests: `dotnet build`, then run `InstantReplay.Tests.exe` from `tests\InstantReplay.Tests\bin`. They need ffmpeg on PATH. Tests with the trait `Screen=TakesOver` open windows and switch fullscreen; skip them with `-trait- Screen=TakesOver`.
