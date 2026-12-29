# Roblox RAM Limiter

[한국어](README.md) | **English**

A small Windows app that caps how much physical RAM each Roblox window uses. It helps when several Roblox windows fill up your memory.

## Download

1. Get `RobloxRamLimiter.zip` from the [latest release](../../releases/latest).
2. Unzip it and run `RobloxRamLimiter.exe`. There is nothing to install.

It runs on 64-bit Windows 10 and 11. The app is not code-signed, so Windows may show a warning when you open it. If that worries you, read the source and build it yourself.

## Features

- Apply or remove a RAM limit on the Roblox windows you check
- Set a different size for each window
- Limit newly opened Roblox windows automatically after 1 minute
- Double-click a row to bring that Roblox window to the front
- Save a maximum frame rate (while all Roblox windows are closed)
- Hide in the tray and start with Windows
- Korean and English (follows your Windows language; switch at the top right of the window)

## How to use

1. Open Roblox, then open the app.
2. Set **RAM per window** and click **Apply**.
3. To limit new windows automatically, minimize the app and leave it running. Clicking `X` closes it.

To give one window its own size, check only that window, set the GB and click **Apply**. Other windows stay as they are.

New windows get the size you last applied with every window checked. Limits already in place stay until that Roblox window closes, even if you close the app.

## Good to know

- The game does not need less memory. Windows compresses whatever is over the limit or moves it to disk. If the limit is too low, the game may stutter or crash, so raise it.
- 20 and 30 FPS are not in the Roblox menu, so Roblox may ignore them.
- This app does not open multiple Roblox windows for you.
- This is an unofficial app, not affiliated with Roblox Corporation. Roblox does not support this method, so there is no guarantee against account penalties. Use it at your own risk.

## Stutter, or RAM that stays low

- **RAM stays low after you remove the limit**: the limit is gone if the **Limit** column says "None". Memory comes back bit by bit as the game uses it again, and it may not return to its old size.
- **The game stutters after you remove the limit**: it can stutter while memory is loaded back. Restarting Roblox is the fastest fix.
- **To avoid stutter**: skip the limit if you run one Roblox window or have plenty of free RAM. Uncheck the window you are playing in, or use 3 GB or more if you must limit it. Do not apply and remove the limit while you play.

## What it changes

- The maximum working set of Roblox processes, through the Windows function `SetProcessWorkingSetSizeEx`
- `FramerateCap` in `%LOCALAPPDATA%\Roblox\GlobalBasicSettings_13.xml`, only when you click **Save FPS** (the first save makes a `.bak` backup)
- Its own settings in the registry, under `HKCU\Software\RobloxRam`
- `RobloxRam` in `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, only if you turn on **Start with Windows**

It does not connect to the internet or send any data.

## Uninstall

Uncheck **Start with Windows**, exit the app and delete the file.

## Build it yourself

The build uses the C# compiler that comes with Windows, so you do not need to install anything.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

The exe and zip are written to the `dist` folder.