# Remote Desktop Connection (C# / WPF)

A from-scratch remote desktop application for Windows, in the style of Microsoft's
**Remote Desktop Connection**. One machine *shares* its screen (the **host**); another
machine on the same network *views and controls* it (the **viewer**) — live mouse and
keyboard, password protection, clipboard sync, file transfer, and an on-screen
quality/latency display.

Built for a university project. Everything is written by hand: the screen capture, the
network protocol, and the input injection. No third-party remote-desktop library is used.

---

## Requirements

- Windows 10 / 11
- .NET 10 SDK (already installed) — check with `dotnet --version`
- Two computers on the **same Wi-Fi / LAN** (e.g. two rooms on one router)

## Build & Run

```powershell
cd C:\Users\karem\remote-desktop
dotnet build -c Release
.\bin\Release\net10.0-windows\RemoteDesktop.exe
```

Run the **same program on both computers**. On one you click *Share this computer*, on the
other *Connect to a computer*.

---

## How to use it (two rooms)

### On the computer you want to control (Room A — the HOST)
1. Open the app → **Share this computer** tab.
2. Type a **password** and keep the default **port 5555**.
3. Note one of the **addresses** shown (e.g. `192.168.1.20`).
4. Click **Start Hosting**. Leave the small hosting window open.

### On the other computer (Room B — the VIEWER)
1. Open the app → **Connect to a computer** tab.
2. **Computer** = Room A's address (`192.168.1.20`), enter the same **password**, port `5555`.
3. Click **Connect**.

Room A's screen appears in a window. Your mouse and keyboard now control Room A.

### First-time firewall prompt
The first time you host, Windows may ask to allow the app through the firewall — click
**Allow access** (Private networks). If you miss it, add a rule manually:

```powershell
# Run as Administrator on the HOST machine
New-NetFirewallRule -DisplayName "RemoteDesktopApp" -Direction Inbound -Action Allow -Protocol TCP -LocalPort 5555
```

---

## Features

| Feature | Where | Notes |
|---|---|---|
| Live screen share | Host → Viewer | Only changed 128×128 tiles are sent (efficient) |
| Remote mouse + keyboard | Viewer → Host | Absolute mouse, full keyboard incl. modifiers |
| Password authentication | Host | Wrong password is rejected before streaming |
| Clipboard sync (text) | Both ways | Copy on one PC, paste on the other |
| File transfer | Both ways | Saved to `Desktop\RemoteDesktopFiles` |
| Quality / frame-rate control | Host window | JPEG quality 10–95, 5–30 fps |
| Live stats | Viewer bar | fps, latency (ms), bandwidth (KB/s), resolution |
| Fit / Actual size | Viewer bar | Scale to window or 1:1 with scrollbars |
| Allow / block control | Host window | Toggle to view-only at any time |
| Start menu combo | Viewer bar | Sends Ctrl+Esc to the host |

---

## How it works (for the exam)

```
        HOST (Room A)                                VIEWER (Room B)
 ┌───────────────────────────┐               ┌────────────────────────────┐
 │ ScreenCapturer            │   TCP :5555    │ RemoteClient               │
 │  • CopyFromScreen         │  ──frames──▶   │  • decode JPEG tiles       │
 │  • diff into 128px tiles  │                │  • blit to WriteableBitmap │
 │  • JPEG-encode changes    │                │                            │
 │ InputInjector (SendInput) │  ◀──input───   │  • forward mouse/keyboard  │
 │ HostServer (TcpListener)  │  ◀▶clip/files  │  • clipboard / files       │
 └───────────────────────────┘               └────────────────────────────┘
```

- **Transport** — `FramedConnection` puts a 4-byte length + 1-byte type in front of every
  message so both sides always read whole messages (`Net/FramedConnection.cs`).
- **Capture** — the host captures the primary screen, compares it row-by-row against the
  previous frame per tile, and only JPEG-encodes and sends the tiles that changed. A cache
  of the latest tile lets a newly connected viewer get a full picture instantly
  (`Host/ScreenCapturer.cs`).
- **Rendering** — the viewer decodes each JPEG tile off the UI thread and writes the pixels
  straight into a `WriteableBitmap` at the tile's position (`Client/RemoteClient.cs`,
  `Views/ViewerWindow.xaml.cs`).
- **Control** — mouse position on the viewer is mapped back to the host's pixel space and
  replayed with the Win32 `SendInput` API (`Native/InputInjector.cs`, `Native/Win32.cs`).

## Project layout

```
Protocol/Protocol.cs      Message types + binary Reader/Writer
Net/FramedConnection.cs    Length-prefixed TCP message framing
Native/Win32.cs            P/Invoke: GetSystemMetrics, SendInput
Native/InputInjector.cs    Replays remote mouse/keyboard on the host
Host/ScreenCapturer.cs     Screen capture + tile diff + JPEG encode
Host/HostServer.cs         Listener, auth, streaming, input, clipboard, files
Host/ClientSession.cs      Per-viewer server state
Client/RemoteClient.cs     Connect, receive/decode tiles, send input/clipboard/files
Common/ClipboardSync.cs    Two-way clipboard text sync
Common/FileUtil.cs         File send / receive
MainWindow.*               Launcher (Connect / Host)
Views/HostWindow.*         Hosting dashboard
Views/ViewerWindow.*       Remote screen + toolbar + stats
```

## Notes & limits

- Designed for a **trusted local network**. Traffic is not encrypted, so don't expose port
  5555 to the internet.
- Controls the **primary monitor** at its native resolution.
- To control an app that runs **as Administrator**, run this app as Administrator too
  (Windows blocks synthetic input from a lower privilege level).
```
