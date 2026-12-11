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