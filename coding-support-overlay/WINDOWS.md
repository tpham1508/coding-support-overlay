# Coding Support Overlay on Windows

## Prerequisites

- Node.js 20 LTS (x64) and Git
- .NET Framework 4.x (built into Windows 10/11). It provides `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`. You don't need Visual Studio or the .NET SDK.
- Settings → Privacy & security → Microphone → turn on **Let desktop apps access your microphone**

## Build, run and test on Windows

```powershell
cd cursor-extension
npm install
npm run compile          # then install the .vsix in Cursor / VS Code

cd ..\coding-support-overlay
copy .env.example .env   # add your own SPEECHMATICS_API_KEY for Meeting mode
npm install
npm run build:audio      # should print: Built Windows system audio helper.
npm run dev
```

Test the audio helper on its own before starting a meeting:

```powershell
.\bin\system-audio-capture.exe > out.pcm
# play some audio for a few seconds, then press Ctrl+Z, Enter (closes stdin)
```

You should see `READY`, and `out.pcm` should grow by about 32 KB per second while audio plays.

## Differences from macOS

| | macOS | Windows |
|---|---|---|
| "Others" audio | ScreenCaptureKit helper (Swift) | WASAPI loopback of the default output device (`system-audio-capture.exe`) |
| Overlay in screen share | Content protection on | **Visible** (protection off) |
| Shortcuts | ⌘⇧S / ⌘⇧H / ⌘⇧M | Ctrl+Shift+S / H / M (the UI labels still show ⌘) |
| Native addon `hide_capture` | Built | Skipped |

## Known limits and troubleshooting

- **"Others" is silent:** Teams can send calls to a separate "communications" device. Make that device the default output, or set Teams to use the default device.
- **Output device changes mid-meeting** (for example, you plug in a headset): the helper stops with an error. End the meeting and start it again.
- The loopback records **all** system sounds, not only the meeting app.
- **`csc.exe not found`:** turn on ".NET Framework 4.8" in Windows Features.
- There's no Windows installer yet. Run the app with `npm run dev` or `npm start`.
