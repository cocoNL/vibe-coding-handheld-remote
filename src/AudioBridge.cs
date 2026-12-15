using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace VibeRemote {
    public class AudioEndpointInfo {
        public string Id;
        public string Name;
        public bool IsDefault;
    }

    // COM wrapper for enumerating and switching Windows default audio endpoints.
    public class AudioDeviceSwitcher {
        public enum ERole : uint { eConsole = 0, eMultimedia = 1, eCommunications = 2 }
        public enum EDataFlow { eRender = 0, eCapture = 1, eAll = 2 }
        [Flags] enum DState : uint { ACTIVE = 1 }

        [StructLayout(LayoutKind.Sequential)]
        struct PropertyKey { public Guid fmtid; public uint pid; }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator {
            void EnumAudioEndpoints(EDataFlow flow, DState stateMask, out IMMDeviceCollection devices);
            void GetDefaultAudioEndpoint(EDataFlow flow, ERole role, out IMMDevice endpoint);
            void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
            void RegisterEndpointNotificationCallback(IntPtr client);
            void UnregisterEndpointNotificationCallback(IntPtr client);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection {
            void GetCount(out uint count);
            void Item(uint index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice {
            int Activate();
            void OpenPropertyStore(uint stgmAccess, out IPropertyStore props);
            void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            void GetState(out DState state);
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore {
            void GetCount(out uint count);
            void GetAt(uint index, out PropertyKey key);
            void GetValue([In] ref PropertyKey key, IntPtr pv);
            int SetValue();
            void Commit();
        }

        [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
        internal class CPolicyConfigClient { }

        [Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfig {
            int M0(); int M1(); int M2(); int M3(); int M4();
            int M5(); int M6(); int M7(); int M8(); int M9();
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, ERole role);
        }

        [DllImport("ole32.dll")]
        static extern int PropVariantClear(IntPtr pv);

        static readonly Guid CLSID_MMDeviceEnumerator = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        static readonly Guid PKEY_Device_FriendlyName = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0");

        private readonly object stateLock = new object();
        private string cableCaptureId;
        private string cableCaptureName;
        private string savedCaptureId;
        private string savedCaptureName;
        private string fallbackCaptureId;
        private string fallbackCaptureName;

        public string CableCaptureName { get { return cableCaptureName; } }
        public bool HasCableCapture { get { return !string.IsNullOrEmpty(cableCaptureId); } }

        static void RunOnSta(Action action) {
            Exception caught = null;
            var t = new Thread(() => {
                try { action(); }
                catch (Exception ex) { caught = ex; }
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            if (caught != null) throw caught;
        }

        static string ReadFriendlyName(IPropertyStore ps) {
            // PKEY_Device_FriendlyName = {a45c254e-df1c-4efd-8020-67d146a850e0}, pid = 14
            var key = new PropertyKey { fmtid = PKEY_Device_FriendlyName, pid = 14 };
            IntPtr pv = Marshal.AllocCoTaskMem(40);
            for (int i = 0; i < 40; i++) Marshal.WriteByte(pv, i, 0);
            try {
                ps.GetValue(ref key, pv);
                short vt = Marshal.ReadInt16(pv);
                if (vt == 31) { // VT_LPWSTR
                    IntPtr ptr = Marshal.ReadIntPtr(pv, 8);
                    return Marshal.PtrToStringUni(ptr);
                }
                return "";
            } finally {
                PropVariantClear(pv);
                Marshal.FreeCoTaskMem(pv);
            }
        }

        public static List<AudioEndpointInfo> ListEndpoints(EDataFlow flow) {
            var list = new List<AudioEndpointInfo>();
            RunOnSta(() => {
                var enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(CLSID_MMDeviceEnumerator));
                string defId = null;
                try {
                    IMMDevice defDev;
                    enumerator.GetDefaultAudioEndpoint(flow, ERole.eConsole, out defDev);
                    defDev.GetId(out defId);
                } catch { }

                IMMDeviceCollection coll;
                enumerator.EnumAudioEndpoints(flow, DState.ACTIVE, out coll);
                uint count;
                coll.GetCount(out count);
                for (uint i = 0; i < count; i++) {
                    IMMDevice dev;
                    coll.Item(i, out dev);
                    string id;
                    dev.GetId(out id);
                    IPropertyStore ps;
                    dev.OpenPropertyStore(0, out ps);
                    string name = ReadFriendlyName(ps);
                    list.Add(new AudioEndpointInfo {
                        Id = id,
                        Name = name,
                        IsDefault = string.Equals(id, defId, StringComparison.OrdinalIgnoreCase)
                    });
                }
            });
            return list;
        }

        public static void SetDefaultEndpoint(string deviceId) {
            if (string.IsNullOrEmpty(deviceId)) return;
            RunOnSta(() => {
                var policy = (IPolicyConfig)new CPolicyConfigClient();
                policy.SetDefaultEndpoint(deviceId, ERole.eConsole);
                policy.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
                policy.SetDefaultEndpoint(deviceId, ERole.eCommunications);
            });
        }

        public bool Init(string virtualMicMatch) {
            try {
                var caps = ListEndpoints(EDataFlow.eCapture);
                cableCaptureId = null;
                cableCaptureName = null;
                fallbackCaptureId = null;
                fallbackCaptureName = null;

                for (int i = 0; i < caps.Count; i++) {
                    var ep = caps[i];
                    if (ep.Name.IndexOf(virtualMicMatch, StringComparison.OrdinalIgnoreCase) >= 0) {
                        cableCaptureId = ep.Id;
                        cableCaptureName = ep.Name;
                    } else if (ep.Name.IndexOf("CABLE", StringComparison.OrdinalIgnoreCase) < 0) {
                        // Prefer physical laptop mic over virtual streaming mics
                        bool isPreferred = ep.Name.IndexOf("Intel", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                           ep.Name.IndexOf("英特尔", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                           ep.Name.IndexOf("Realtek", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (fallbackCaptureId == null || isPreferred) {
                            fallbackCaptureId = ep.Id;
                            fallbackCaptureName = ep.Name;
                        }
                    }
                }
                return !string.IsNullOrEmpty(cableCaptureId);
            } catch (Exception ex) {
                Console.WriteLine("[AUDIO] Init capture switcher failed: " + ex.Message);
                return false;
            }
        }

        public void SwitchCaptureToCable() {
            lock (stateLock) {
                if (string.IsNullOrEmpty(cableCaptureId)) return;
                try {
                    var caps = ListEndpoints(EDataFlow.eCapture);
                    AudioEndpointInfo current = null;
                    for (int i = 0; i < caps.Count; i++) {
                        if (caps[i].IsDefault) { current = caps[i]; break; }
                    }
                    if (current != null && !string.Equals(current.Id, cableCaptureId, StringComparison.OrdinalIgnoreCase)) {
                        savedCaptureId = current.Id;
                        savedCaptureName = current.Name;
                    } else if (savedCaptureId == null && fallbackCaptureId != null) {
                        savedCaptureId = fallbackCaptureId;
                        savedCaptureName = fallbackCaptureName;
                    }

                    if (current == null || !string.Equals(current.Id, cableCaptureId, StringComparison.OrdinalIgnoreCase)) {
                        SetDefaultEndpoint(cableCaptureId);
                        Console.WriteLine("[AUDIO] Default mic -> " + cableCaptureName);
                    }
                } catch (Exception ex) {
                    Console.WriteLine("[AUDIO] Switch mic failed: " + ex.Message);
                }
            }
        }

        public void RestoreCapture() {
            lock (stateLock) {
                if (string.IsNullOrEmpty(savedCaptureId)) return;
                string id = savedCaptureId;
                string name = savedCaptureName;
                savedCaptureId = null;
                savedCaptureName = null;
                try {
                    SetDefaultEndpoint(id);
                    Console.WriteLine("[AUDIO] Default mic restored -> " + name);
                } catch (Exception ex) {
                    Console.WriteLine("[AUDIO] Restore mic failed: " + ex.Message);
                }
            }
        }

        public static bool EnsurePhysicalDefaultSpeaker() {
            var renders = ListEndpoints(EDataFlow.eRender);
            AudioEndpointInfo current = null;
            AudioEndpointInfo physical = null;
            for (int i = 0; i < renders.Count; i++) {
                var ep = renders[i];
                if (ep.IsDefault) current = ep;
                if (ep.Name.IndexOf("CABLE", StringComparison.OrdinalIgnoreCase) < 0 &&
                    ep.Name.IndexOf("Pico", StringComparison.OrdinalIgnoreCase) < 0) {
                    if (physical == null || ep.Name.IndexOf("Realtek", StringComparison.OrdinalIgnoreCase) >= 0) {
                        physical = ep;
                    }
                }
            }
            if (current != null && current.Name.IndexOf("CABLE", StringComparison.OrdinalIgnoreCase) >= 0 && physical != null) {
                SetDefaultEndpoint(physical.Id);
                Console.WriteLine("[AUDIO] Restored default speaker from CABLE -> " + physical.Name);
                return true;
            }
            return false;
        }

        public static bool EnsurePhysicalDefaultMic() {
            var caps = ListEndpoints(EDataFlow.eCapture);
            AudioEndpointInfo current = null;
            AudioEndpointInfo physical = null;
            for (int i = 0; i < caps.Count; i++) {
                var ep = caps[i];
                if (ep.IsDefault) current = ep;
                if (ep.Name.IndexOf("CABLE", StringComparison.OrdinalIgnoreCase) < 0 &&
                    ep.Name.IndexOf("Pico", StringComparison.OrdinalIgnoreCase) < 0) {
                    bool isPreferred = ep.Name.IndexOf("Intel", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                       ep.Name.IndexOf("英特尔", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                       ep.Name.IndexOf("Realtek", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (physical == null || isPreferred) {
                        physical = ep;
                    }
                }
            }
            if (current != null && current.Name.IndexOf("CABLE", StringComparison.OrdinalIgnoreCase) >= 0 && physical != null) {
                SetDefaultEndpoint(physical.Id);
                Console.WriteLine("[AUDIO] Restored default mic from CABLE -> " + physical.Name);
                return true;
            }
            return false;
        }
    }

    // Streams 16kHz 16-bit mono PCM into VB-Cable Input via winmm waveOut.
    public class WaveStreamer {
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        static extern int waveOutGetDevCaps(uint id, ref WAVEOUTCAPS caps, int cbCaps);
        [DllImport("winmm.dll")]
        static extern uint waveOutGetNumDevs();
        [DllImport("winmm.dll")]
        static extern int waveOutOpen(out IntPtr phwo, uint id, ref WAVEFORMATEX wfx, IntPtr cb, IntPtr inst, uint flags);
        [DllImport("winmm.dll")]
        static extern int waveOutPrepareHeader(IntPtr hwo, IntPtr pwh, int cbwh);
        [DllImport("winmm.dll")]
        static extern int waveOutUnprepareHeader(IntPtr hwo, IntPtr pwh, int cbwh);
        [DllImport("winmm.dll")]
        static extern int waveOutWrite(IntPtr hwo, IntPtr pwh, int cbwh);
        [DllImport("winmm.dll")]
        static extern int waveOutReset(IntPtr hwo);
        [DllImport("winmm.dll")]
        static extern int waveOutClose(IntPtr hwo);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WAVEOUTCAPS {
            public ushort wMid, wPid;
            public uint vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szPname;
            public uint dwFormats;
            public ushort wChannels, wReserved1;
            public uint dwSupport;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WAVEFORMATEX {
            public ushort wFormatTag, nChannels;
            public uint nSamplesPerSec, nAvgBytesPerSec;
            public ushort nBlockAlign, wBitsPerSample, cbSize;
        }

        const int NUM_BUFFERS = 16;
        const int MAX_SAMPLES = 512;
        const int MAX_BYTES = MAX_SAMPLES * 2;
        const int HDR_SIZE = 48; // x64 WAVEHDR
        const int OFF_FLAGS = 24;
        const int WHDR_DONE = 1;

        private IntPtr hWave = IntPtr.Zero;
        private readonly IntPtr[] hdrs = new IntPtr[NUM_BUFFERS];
        private readonly IntPtr[] bufs = new IntPtr[NUM_BUFFERS];
        private readonly bool[] inUse = new bool[NUM_BUFFERS];
        private readonly Queue<short[]> queue = new Queue<short[]>();
        private readonly object queueLock = new object();
        private volatile bool running;
        private Thread pumpThread;

        public string DeviceName { get; private set; }

        public bool Start(string nameContains, int sampleRate) {
            uint count = waveOutGetNumDevs();
            uint foundIdx = 0xFFFFFFFF;
            for (uint i = 0; i < count; i++) {
                var caps = new WAVEOUTCAPS();
                if (waveOutGetDevCaps(i, ref caps, Marshal.SizeOf(caps)) == 0) {
                    if (caps.szPname != null &&
                        caps.szPname.IndexOf(nameContains, StringComparison.OrdinalIgnoreCase) >= 0) {
                        foundIdx = i;
                        DeviceName = caps.szPname;
                        break;
                    }
                }
            }
            if (foundIdx == 0xFFFFFFFF) return false;

            var wfx = new WAVEFORMATEX {
                wFormatTag = 1, // PCM
                nChannels = 1,
                nSamplesPerSec = (uint)sampleRate,
                nAvgBytesPerSec = (uint)(sampleRate * 2),
                nBlockAlign = 2,
                wBitsPerSample = 16,
                cbSize = 0
            };

            int res = waveOutOpen(out hWave, foundIdx, ref wfx, IntPtr.Zero, IntPtr.Zero, 0);
            if (res != 0) {
                Console.WriteLine("[AUDIO] waveOutOpen failed with code " + res);
                return false;
            }

            for (int i = 0; i < NUM_BUFFERS; i++) {
                bufs[i] = Marshal.AllocHGlobal(MAX_BYTES);
                hdrs[i] = Marshal.AllocHGlobal(HDR_SIZE);
                for (int b = 0; b < HDR_SIZE; b++) Marshal.WriteByte(hdrs[i], b, 0);
                Marshal.WriteIntPtr(hdrs[i], 0, bufs[i]);
                Marshal.WriteInt32(hdrs[i], 8, MAX_BYTES);
                waveOutPrepareHeader(hWave, hdrs[i], HDR_SIZE);
            }

            running = true;
            pumpThread = new Thread(PumpLoop);
            pumpThread.IsBackground = true;
            pumpThread.Name = "waveout-pump";
            pumpThread.Start();
            return true;
        }

        public void Enqueue(short[] samples) {
            if (samples == null || samples.Length == 0) return;
            lock (queueLock) {
                queue.Enqueue(samples);
                if (queue.Count > 50) queue.Dequeue(); // cap latency if backed up
            }
        }

        public void Stop() {
            running = false;
            if (pumpThread != null) pumpThread.Join(500);
            if (hWave != IntPtr.Zero) {
                waveOutReset(hWave);
                for (int i = 0; i < NUM_BUFFERS; i++) {
                    if (hdrs[i] != IntPtr.Zero) {
                        waveOutUnprepareHeader(hWave, hdrs[i], HDR_SIZE);
                        Marshal.FreeHGlobal(hdrs[i]);
                        hdrs[i] = IntPtr.Zero;
                    }
                    if (bufs[i] != IntPtr.Zero) {
                        Marshal.FreeHGlobal(bufs[i]);
                        bufs[i] = IntPtr.Zero;
                    }
                }
                waveOutClose(hWave);
                hWave = IntPtr.Zero;
            }
        }

        private void PumpLoop() {
            while (running) {
                int freeIdx = -1;
                for (int i = 0; i < NUM_BUFFERS; i++) {
                    if (inUse[i] && (Marshal.ReadInt32(hdrs[i], OFF_FLAGS) & WHDR_DONE) != 0) {
                        inUse[i] = false;
                    }
                    if (!inUse[i] && freeIdx < 0) freeIdx = i;
                }

                short[] samples = null;
                if (freeIdx >= 0) {
                    lock (queueLock) {
                        if (queue.Count > 0) samples = queue.Dequeue();
                    }
                }

                if (freeIdx >= 0 && samples != null) {
                    int n = Math.Min(samples.Length, MAX_SAMPLES);
                    Marshal.Copy(samples, 0, bufs[freeIdx], n);
                    Marshal.WriteInt32(hdrs[freeIdx], 8, n * 2);
                    waveOutWrite(hWave, hdrs[freeIdx], HDR_SIZE);
                    inUse[freeIdx] = true;
                } else {
                    Thread.Sleep(4);
                }
            }
        }
    }
}
