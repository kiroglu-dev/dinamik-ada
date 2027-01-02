# Dinamik Ada (Dynamic Island for Windows 11)

A dynamic island for Windows 11. It sits at the top of your screen, shows music, volume, charging, notifications and timers, and grows when you hover over it.

**[Download for Windows 11 (.exe)](../../releases/latest/download/DinamikAda-Kurulum-x64.exe)**  ·  [Other files](../../releases/latest)  ·  [Türkçe](README.md)

![Island](docs/mode-island.png)

## Design modes

Five shapes: **Island** (floating capsule), **Notch** (MacBook style), **Drop** (wide curves), **Line** (hair-thin when idle) and **Card** (gently rounded). Six color themes, plus size, width, corners, opacity, position and animation settings.

![Notch](docs/mode-notch.png)

## Features

- **Music:** cover art, playback controls, seeking, shuffle, repeat and live audio waves. Works with Spotify, browsers and other apps that use Windows media sessions.
- **Indicators:** volume, brightness, charging, low battery, Bluetooth devices and their battery, microphone.
- **File shelf:** drag files or text onto the island, then drop them somewhere else. Includes copy and share.
- **Clipboard:** recently copied text, links, colors, images and files. Click to copy again, pin what you use often.
- **Claude and ChatGPT:** they can show task progress and messages in the island and ask you questions with buttons (MCP).
- **Your own MCP server:** see information from your dashboard and get told when it changes. If it has a calendar, it syncs automatically.
- **Timer:** countdown, stopwatch and pomodoro.
- **Calendar:** month view and events from an iCal (.ics) link or your MCP server.
- **Mirror, system monitor, camera and microphone indicator, optional notifications.**
- A second activity moves into its own bubble.
- Multiple displays. Turkish and English.

![Clipboard](docs/clipboard.png)

## macOS look

![macOS look](docs/mac-desktop.png)

A setup screen opens on first launch: **Full macOS**, **Island only**, or just the parts you pick. Each part can be turned on or off later in **Settings > macOS look**, and Windows goes back to normal when you turn it off.

![Setup screen](docs/setup.png)

- **Menu bar:** the system menu, the front app's name and its menus on the left; battery, network, search and the clock on the right. The island becomes a MacBook notch, the text color follows the wallpaper, and maximized windows start below the bar.
- **Menu bar and notch options:** make the bar transparent, frosted, black or the same color as the notch. Tint, text color, size, icons, clock format, and the notch's height, curve, color and opacity can all be set.

  ![Menu bar options](docs/bar.png)
- **Dock:** starts with the apps pinned to your taskbar. It has magnification, running dots, drag to reorder, right-click menus, Downloads and Trash, and sits on the main display.
- **Control Center:** opens from the menu bar. Wi‑Fi and Bluetooth, dark mode, screen mirroring, brightness, sound and now playing. Focus and Sharing open the matching Windows settings page.
- **Search:** opens from the magnifier in the menu bar or with a shortcut you pick in settings (Alt + Space, Ctrl + Space). It finds apps, files, Windows settings and commands, does calculations and searches the web. Files come from the Windows search index, and `Ctrl + Enter` opens the file's folder.
- **Launchpad:** opens from the apps icon in the Dock. It shows every app alphabetically, full screen and page by page. Start typing to search, and use the wheel, a drag or the arrow keys to move around. Right-click an app to add it to the Dock or hide it.
- **Desktop widgets:** clock, calendar, up next, weather, battery, music, system and photo. **Edit Widgets** in the system menu opens a gallery; click one to add it. Drag to move, right-click to resize or remove. They sit under your windows and stay visible when you show the desktop.
  ![Desktop widgets](docs/widgets.png)
- **Show desktop:** use the command in the system menu or `Windows + D`. You can also turn on a hot corner in settings: move the pointer to the bottom-right corner to hide all windows, and again to bring them back.
- **No overlaps:** only one of the island, menus, search and Launchpad is open at a time. When the island grows, menu items that would end up under it step aside and return afterwards. Widgets are laid out in the free area between the menu bar and the Dock, and move by themselves when that area changes.
- **Taskbar:** hidden while the Dock is on. It comes back when you turn the Dock off, quit the app, or if the app crashes. Use the arrow in the menu bar to reach the system tray. If it ever stays hidden, run `DinamikAda.exe --restore-taskbar`.

The menus of Windows apps can't be read from outside, so the menus contain common commands (copy, save, print and so on) that are sent to the front app as shortcuts. For the frosted glass, a reduced picture of the screen is kept in memory only while a menu is open.

## AI connection

![AI](docs/ai.png)

**Settings > AI** has a **Connect** button for Claude desktop, Claude Code and ChatGPT desktop (shared with Codex). It adds the island to that app's MCP list and keeps a backup of the settings file. Restart the app, then ask for something like "run the tests and show progress in the island".

![A question in the island](docs/question.png)

`ask_user` shows a question with Yes and No, or up to three custom buttons, and waits for your answer. Only clicking a button counts. If time runs out or you close the question, the AI is told it was not approved. This does not replace the permission prompts in Claude or ChatGPT.

Tools: `set_task`, `ask_user`, `show_message`, `send_text`, `start_timer`, `stop_timer`, `media_control`, `get_status`. For any other MCP client, use the command `DinamikAda.exe --mcp` (stdio). ChatGPT in the browser can't reach this PC, so it isn't supported.

You can also add your own MCP server (Streamable HTTP). The key can be part of the address or entered separately. Servers that require an OAuth sign-in aren't supported yet. The island only runs read-only tools and, apart from calendars, hides those that need input. Results you choose to **Watch** are checked every five minutes.

If the server has a calendar tool such as `list_events`, or a general listing tool that accepts `event` as a kind, its events appear in the Calendar tab automatically and refresh every 15 minutes. The island never changes the calendar. You can turn syncing off in the settings.

## Install

[Download the installer](../../releases/latest/download/DinamikAda-Kurulum-x64.exe) and run it, or get the [portable zip](../../releases/latest/download/DinamikAda-x64.zip). No admin rights or .NET needed. The app isn't code-signed, so Windows may show a SmartScreen warning the first time; choose **More info > Run anyway**.

## Privacy

No accounts, telemetry or ads. The app only goes online to read the calendar and MCP servers you add, and the weather for the city you type. Weather data comes from [Open-Meteo.com](https://open-meteo.com/) (CC BY 4.0); your location is not read. The clipboard list stays in memory and is gone when the app closes; only text you pin is saved, encrypted. Content marked private by password managers is never read. AI access is off until you connect an app, opens no network port, and never exposes your clipboard, files, calendar or notifications. Speaker output is analyzed only while music plays and is never recorded. The camera runs only while the mirror tab is open. The calendar link, MCP addresses and keys are encrypted on disk.

## Known limits

- No Live Activities from other apps, AirDrop or phone calls. Windows has no equivalent system to connect to.
- Brightness works only on displays Windows can control, usually laptop screens.
- Windows keeps showing its own notification banners unless you turn on Do Not Disturb.
- Hiding the Windows volume flyout relies on an undocumented window name. If a Windows update breaks it, you will simply see both.

## Build

Requires Windows 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

## License

[MIT](LICENSE). Uses [NAudio](https://github.com/naudio/NAudio) (MIT). Not affiliated with Apple.
