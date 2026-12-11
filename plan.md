# Coding Support Overlay: Windows port guide
 
How to turn the macOS-only repo `darkb2001/coding-support-overlay` into a version that runs on Windows 10/11.
Everything you need is in this file. You don't need any other file.
 
**Summary:** 3 new files and 6 edited files. All paths are relative to the repo root. The overlay is **visible** in screen shares on Windows, because capture protection is turned off.
 
| # | Type | File path |
|---|---|---|
| 1 | New | `coding-support-overlay/resources/system-audio-capture-win.cs` |
| 2 | New | `coding-support-overlay/scripts/install-native.mjs` |
| 3 | New | `coding-support-overlay/WINDOWS.md` |
| 4 | Edit | `coding-support-overlay/scripts/build-system-audio.mjs` |
| 5 | Edit | `coding-support-overlay/src/main/meeting/system-audio.ts` |
| 6 | Edit | `coding-support-overlay/src/main/index.ts` |
| 7 | Edit | `coding-support-overlay/src/main/screenshot.ts` |
| 8 | Edit | `coding-support-overlay/package.json` |
| 9 | Edit | `coding-support-overlay/.gitignore` |
 
## 0. Prerequisites (Windows)
 
- Node.js 20 LTS (x64) and Git
- .NET Framework 4.x (built into Windows 10/11). It provides
  `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`. You don't need Visual Studio or the .NET SDK.
- Settings → Privacy & security → Microphone → turn on **Let desktop apps access your microphone**
 
```powershell
git clone https://github.com/darkb2001/coding-support-overlay.git
cd coding-support-overlay
```
 
---
 
## 1. NEW: `coding-support-overlay/resources/system-audio-capture-win.cs`
 
This is the Windows replacement for the Swift ScreenCaptureKit helper. It records speaker output (WASAPI loopback) from the default output device.
It uses the same protocol as the Swift helper: stdout carries raw 16 kHz mono PCM16LE, stderr carries `READY` or `ERROR: ...`, and the helper exits when stdin closes.
 
```csharp
// Windows system-audio helper: WASAPI loopback of the default output device.
// Same protocol as system-audio-capture.swift so system-audio.ts can spawn either:
//   stdout = raw 16 kHz mono PCM16LE
//   stderr = "READY" once capture starts, "ERROR: ..." on failure
//   exits when the parent closes stdin (or kills the process).
// Written in C# 5 so it compiles with the csc.exe that ships with .NET Framework 4.x
// on every Windows 10/11 machine (no Visual Studio / .NET SDK needed).
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
 
namespace SystemAudioCapture
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorComObject { }
 
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
    }
 
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }
 
    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity,
            IntPtr format, IntPtr audioSessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint padding);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closestMatch);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }
 
    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags,
            out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
 
    // Box-filter downsampler to 16 kHz (sample-and-hold if the device is below 16 kHz).
    class Resampler
    {
        readonly double step;
        double phase, acc;
        int count;
        float last;
 
        public Resampler(int inRate) { step = inRate / 16000.0; }
 
        public void Push(float sample, MemoryStream output)
        {
            acc += sample;
            count++;
            phase += 1.0;
            while (phase >= step)
            {
                phase -= step;
                if (count > 0) { last = (float)(acc / count); acc = 0; count = 0; }
                float v = Math.Max(-1f, Math.Min(1f, last));
                short s = (short)(v < 0 ? v * 32768f : v * 32767f);
                output.WriteByte((byte)(s & 0xFF));
                output.WriteByte((byte)((s >> 8) & 0xFF));
            }
        }
    }
 
    static class Program
    {
        const int CLSCTX_ALL = 23;
        const int AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
        const uint AUDCLNT_BUFFERFLAGS_SILENT = 0x2;
        const int AUDCLNT_E_DEVICE_INVALIDATED = unchecked((int)0x88890004);
        static readonly Guid IID_IAudioClient = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
        static readonly Guid IID_IAudioCaptureClient = new Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
 
        static volatile bool stopping;
        static readonly object stderrLock = new object();
 
        static void Report(string message)
        {
            lock (stderrLock)
            {
                Console.Error.WriteLine(message);
                Console.Error.Flush();
            }
        }
 
        static void Check(int hr, string what)
        {
            if (hr == AUDCLNT_E_DEVICE_INVALIDATED)
                throw new Exception("Thiết bị phát âm thanh đã thay đổi/ngắt kết nối. Kết thúc rồi bắt đầu lại Meeting.");
            if (hr < 0) throw new Exception(what + " failed (0x" + hr.ToString("X8") + ")");
        }
 
        [MTAThread]
        static int Main(string[] args)
        {
            try { return Run(); }
            catch (Exception e)
            {
                Report("ERROR: " + e.Message);
                return 1;
            }
        }
 
        static int Run()
        {
            // Closing the parent's stdin pipe releases capture on parent exit/crash.
            Thread stdinWatcher = new Thread(delegate ()
            {
                try
                {
                    Stream input = Console.OpenStandardInput();
                    byte[] buffer = new byte[256];
                    while (input.Read(buffer, 0, buffer.Length) > 0) { }
                }
                catch { }
                stopping = true;
            });
            stdinWatcher.IsBackground = true;
            stdinWatcher.Start();
 
            IMMDeviceEnumerator enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            IMMDevice device;
            Check(enumerator.GetDefaultAudioEndpoint(0 /* eRender */, 0 /* eConsole */, out device),
                "Không tìm thấy thiết bị phát âm thanh mặc định. GetDefaultAudioEndpoint");
 
            object activated;
            Guid iidClient = IID_IAudioClient;
            Check(device.Activate(ref iidClient, CLSCTX_ALL, IntPtr.Zero, out activated), "IMMDevice.Activate");
            IAudioClient client = (IAudioClient)activated;
 
            IntPtr format;
            Check(client.GetMixFormat(out format), "GetMixFormat");
            int tag = Marshal.ReadInt16(format, 0) & 0xFFFF;
            int channels = Marshal.ReadInt16(format, 2);
            int rate = Marshal.ReadInt32(format, 4);
            int blockAlign = Marshal.ReadInt16(format, 12);
            int bits = Marshal.ReadInt16(format, 14);
            if (tag == 0xFFFE) tag = Marshal.ReadInt32(format, 24) & 0xFFFF; // WAVEFORMATEXTENSIBLE SubFormat
            bool isFloat = tag == 3 && bits == 32;
            bool isInt = tag == 1 && (bits == 16 || bits == 24 || bits == 32);
            if ((!isFloat && !isInt) || channels < 1 || rate < 8000)
            {
                Marshal.FreeCoTaskMem(format);
                throw new Exception("Unsupported output mix format (tag=" + tag + ", bits=" + bits + ", channels=" + channels + ")");
            }
 
            try
            {
                // 1 s shared-mode loopback buffer; polled every 10 ms.
                Check(client.Initialize(0, AUDCLNT_STREAMFLAGS_LOOPBACK, 10000000, 0, format, IntPtr.Zero),
                    "IAudioClient.Initialize (loopback)");
            }
            finally { Marshal.FreeCoTaskMem(format); }
 
            object service;
            Guid iidCapture = IID_IAudioCaptureClient;
            Check(client.GetService(ref iidCapture, out service), "GetService(IAudioCaptureClient)");
            IAudioCaptureClient capture = (IAudioCaptureClient)service;
 
            Check(client.Start(), "IAudioClient.Start");
            Report("READY");
 
            Stream stdout = Console.OpenStandardOutput();
            Resampler resampler = new Resampler(rate);
            MemoryStream pcm = new MemoryStream();
            int bytesPerSample = bits / 8;
            byte[] raw = new byte[0];
 
            try
            {
                while (!stopping)
                {
                    Thread.Sleep(10);
                    uint packet;
                    Check(capture.GetNextPacketSize(out packet), "GetNextPacketSize");
                    while (packet > 0 && !stopping)
                    {
                        IntPtr data;
                        uint frames, flags;
                        ulong devicePosition, qpcPosition;
                        Check(capture.GetBuffer(out data, out frames, out flags, out devicePosition, out qpcPosition), "GetBuffer");
                        int byteCount = (int)frames * blockAlign;
                        if (raw.Length < byteCount) raw = new byte[byteCount];
                        bool silent = (flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0;
                        if (!silent && byteCount > 0) Marshal.Copy(data, raw, 0, byteCount);
                        Check(capture.ReleaseBuffer(frames), "ReleaseBuffer");
 
                        pcm.SetLength(0);
                        for (int f = 0; f < (int)frames; f++)
                        {
                            float mono = 0;
                            if (!silent)
                            {
                                for (int c = 0; c < channels; c++)
                                    mono += ReadSample(raw, f * blockAlign + c * bytesPerSample, isFloat, bits);
                                mono /= channels;
                            }
                            resampler.Push(mono, pcm);
                        }
                        if (pcm.Length > 0)
                        {
                            stdout.Write(pcm.GetBuffer(), 0, (int)pcm.Length);
                            stdout.Flush();
                        }
                        Check(capture.GetNextPacketSize(out packet), "GetNextPacketSize");
                    }
                }
            }
            finally { client.Stop(); }
            return 0;
        }
 
        static float ReadSample(byte[] raw, int offset, bool isFloat, int bits)
        {
            if (isFloat)
            {
                float v = BitConverter.ToSingle(raw, offset);
                return float.IsNaN(v) || float.IsInfinity(v) ? 0f : v;
            }
            if (bits == 16) return BitConverter.ToInt16(raw, offset) / 32768f;
            if (bits == 24) return (raw[offset] | (raw[offset + 1] << 8) | (((sbyte)raw[offset + 2]) << 16)) / 8388608f;
            return BitConverter.ToInt32(raw, offset) / 2147483648f;
        }
    }
}
```
 
## 2. NEW: `coding-support-overlay/scripts/install-native.mjs`
 
When `binding.gyp` exists, npm runs `node-gyp rebuild` during install by default. That build is macOS-only and makes `npm install` fail on Windows, so this script skips it there.
 
```js
// npm runs `node-gyp rebuild` by default when binding.gyp exists. The addon
// (hide_capture.mm) is macOS-only, so skip it elsewhere instead of failing install.
import { spawnSync } from 'node:child_process'
 
if (process.platform !== 'darwin') {
  console.log('Native macOS addon: skipped on this platform.')
  process.exit(0)
}
const gyp = process.env.npm_config_node_gyp
const result = gyp
  ? spawnSync(process.execPath, [gyp, 'rebuild'], { stdio: 'inherit' })
  : spawnSync('npx', ['--yes', 'node-gyp', 'rebuild'], { stdio: 'inherit' })
process.exit(result.status ?? 1)
```
 
## 3. NEW: `coding-support-overlay/WINDOWS.md`
 
Optional. It's the setup notes for Windows users; see section 10 below for the content.
 
---
 
## 4. EDIT: `coding-support-overlay/scripts/build-system-audio.mjs`
 
Replace this block at the top (just after the imports):
 
```js
if (process.platform !== 'darwin') {
  console.log('System audio helper: macOS only; skipped on this platform.')
  process.exit(0)
}
const root = fileURLToPath(new URL('../', import.meta.url))
```
 
with:
 
```js
const root = fileURLToPath(new URL('../', import.meta.url))
 
if (process.platform === 'win32') {
  // WASAPI loopback helper, compiled with the csc.exe bundled in .NET Framework 4.x.
  const source = path.join(root, 'resources/system-audio-capture-win.cs')
  const binary = path.join(root, 'bin/system-audio-capture.exe')
  mkdirSync(path.dirname(binary), { recursive: true })
  const script = fileURLToPath(import.meta.url)
  if (existsSync(binary) && statSync(binary).mtimeMs >= Math.max(statSync(source).mtimeMs, statSync(script).mtimeMs)) {
    console.log('System audio helper is up to date.')
    process.exit(0)
  }
  const windir = process.env.WINDIR || 'C:\\Windows'
  const csc = ['Framework64', 'Framework']
    .map((dir) => path.join(windir, 'Microsoft.NET', dir, 'v4.0.30319', 'csc.exe'))
    .find((file) => existsSync(file))
  if (!csc) {
    console.error('csc.exe not found. Enable ".NET Framework 4.8" in Windows Features and retry npm run build:audio.')
    process.exit(1)
  }
  const result = spawnSync(csc, ['/nologo', '/optimize+', '/target:exe', `/out:${binary}`, source], { stdio: 'inherit' })
  if (result.error) console.error(result.error.message)
  if (result.status !== 0) process.exit(1)
  console.log('Built Windows system audio helper.')
  process.exit(0)
}
 
if (process.platform !== 'darwin') {
  console.log('System audio helper: macOS/Windows only; skipped on this platform.')
  process.exit(0)
}
```
 
Leave the rest of the file (the macOS `swiftc` build) unchanged.
 
## 5. EDIT: `coding-support-overlay/src/main/meeting/system-audio.ts`
 
**5a.** Replace:
 
```ts
  if (process.platform !== 'darwin' || Number(os.release().split('.')[0]) < 22) {
    throw new Error('Thu âm hệ thống cần macOS 13 trở lên.')
  }
  const binary = app.isPackaged
    ? path.join(process.resourcesPath, 'system-audio-capture')
    : path.join(app.getAppPath(), 'bin', 'system-audio-capture')
```
 
with:
 
```ts
  const isWindows = process.platform === 'win32'
  if (!isWindows && (process.platform !== 'darwin' || Number(os.release().split('.')[0]) < 22)) {
    throw new Error('Thu âm hệ thống cần macOS 13+ hoặc Windows 10+.')
  }
  const binaryName = isWindows ? 'system-audio-capture.exe' : 'system-audio-capture'
  const binary = app.isPackaged
    ? path.join(process.resourcesPath, binaryName)
    : path.join(app.getAppPath(), 'bin', binaryName)
```
 
**5b.** Replace:
 
```ts
      fail('System audio chưa sẵn sàng. Kiểm tra quyền Screen & System Audio Recording rồi thử lại.')
```
 
with:
 
```ts
      fail(isWindows
        ? 'System audio chưa sẵn sàng. Kiểm tra thiết bị phát âm thanh mặc định (Sound settings) rồi thử lại.'
        : 'System audio chưa sẵn sàng. Kiểm tra quyền Screen & System Audio Recording rồi thử lại.')
```
 
**5c. Required.** Windows writes CRLF line endings. Without this change the app never sees `READY` and times out after 30 s. Replace:
 
```ts
      const lines = stderr.split('\n')
```
 
with:
 
```ts
      const lines = stderr.split(/\r?\n/) // Windows helper writes CRLF.
```
 
## 6. EDIT: `coding-support-overlay/src/main/index.ts`
 
In `applyCaptureProtection`, replace:
 
```ts
  if (process.platform === 'darwin' || process.platform === 'win32') {
```
 
with:
 
```ts
  // Windows port: not applied, so the overlay stays visible in screen shares/recordings.
  if (process.platform === 'darwin') {
```
 
## 7. EDIT: `coding-support-overlay/src/main/screenshot.ts`
 
**7a.** Below `const SCREENSHOT_DIR = ...`, add:
 
```ts
const PERMISSION_FIX = process.platform === 'win32'
  ? 'Fix: close apps that block screen capture (some DRM/security tools)'
  : 'Fix: System Settings → Privacy & Security → Screen Recording → enable Coding Support'
```
 
**7b.** Replace the first error message:
 
```ts
      `Screen capture failed: ${msg}\n\nFix: System Settings → Privacy & Security → Screen Recording → enable Coding Support`
```
 
with:
 
```ts
      `Screen capture failed: ${msg}\n\n${PERMISSION_FIX}`
```
 
**7c.** Replace the second error message:
 
```ts
      'No screen sources found.\n\nFix: System Settings → Privacy & Security → Screen Recording → enable Coding Support, then restart the app.'
```
 
with:
 
```ts
      `No screen sources found.\n\n${PERMISSION_FIX}, then restart the app.`
```
 
## 8. EDIT: `coding-support-overlay/package.json`
 
In `"scripts"`, add this line just above `"start"`:
 
```json
    "install": "node scripts/install-native.mjs",
```
 
## 9. EDIT: `coding-support-overlay/.gitignore`
 
Below `bin/system-audio-capture`, add:
 
```
bin/system-audio-capture.exe
```
 
---
 
## 10. Build, run and test on Windows
 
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
 
### Differences from macOS
 
| | macOS | Windows |
|---|---|---|
| "Others" audio | ScreenCaptureKit helper (Swift) | WASAPI loopback of the default output device (`system-audio-capture.exe`) |
| Overlay in screen share | Content protection on | **Visible** (protection off) |
| Shortcuts | ⌘⇧S / ⌘⇧H / ⌘⇧M | Ctrl+Shift+S / H / M (the UI labels still show ⌘) |
| Native addon `hide_capture` | Built | Skipped |
 
### Known limits and troubleshooting
 
- **"Others" is silent:** Teams can send calls to a separate "communications" device. Make that device the default output, or set Teams to use the default device.
- **Output device changes mid-meeting** (for example, you plug in a headset): the helper stops with an error. End the meeting and start it again.
- The loopback records **all** system sounds, not only the meeting app.
- **`csc.exe not found`:** turn on ".NET Framework 4.8" in Windows Features.
- **Compile errors from `build:audio`:** the helper was written in C# 5, but no one has compiled it on Windows yet. Save the error output and fix the line it reports.
- There's no Windows installer yet. Run the app with `npm run dev` or `npm start`.
 
### Verification status
 
- Typecheck and all 108 existing tests pass on macOS with these edits.
- Nothing has been tested on Windows yet. That includes compiling the C# helper.