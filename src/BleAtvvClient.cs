using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace VibeRemote {
    // Handles BLE ATVV v1.0 connection, IMA ADPCM decoding, post-processing, and auto-reconnect.
    public class BleAtvvClient {
        static readonly Guid SVC_ATVV = Guid.Parse("ab5e0001-5a21-4f05-bc7d-af01f617b664");
        static readonly Guid CH_CMD   = Guid.Parse("ab5e0002-5a21-4f05-bc7d-af01f617b664");
        static readonly Guid CH_AUD   = Guid.Parse("ab5e0003-5a21-4f05-bc7d-af01f617b664");
        static readonly Guid CH_CTL   = Guid.Parse("ab5e0004-5a21-4f05-bc7d-af01f617b664");

        public const int SampleRate = 16000;
        const int DefaultFrameBytes = 120;

        static readonly int[] STEP_TABLE = {
            7,8,9,10,11,12,13,14,16,17,19,21,23,25,28,31,34,37,41,45,
            50,55,60,66,73,80,88,97,107,118,130,143,157,173,190,209,230,253,279,307,
            337,371,408,449,494,544,598,658,724,796,876,963,1060,1166,1282,1411,1552,1707,1878,2066,
            2272,2499,2749,3024,3327,3660,4026,4428,4871,5358,5894,6484,7132,7845,8630,9493,10442,11487,12635,13899,
            15289,16818,18500,20350,22385,24623,27086,29794,32767
        };
        static readonly int[] INDEX_TABLE = { -1, -1, -1, -1, 2, 4, 6, 8 };

        private readonly DeviceConfig deviceCfg;
        private readonly AudioConfig audioCfg;
        private readonly bool dumpWav;

        private BluetoothLEDevice device;
        private GattDeviceService atvvService;
        private GattCharacteristic chCmd;
        private GattCharacteristic chAud;
        private GattCharacteristic chCtl;

        private volatile bool stopping;
        private volatile bool isTalking;
        private volatile bool disconnectedFlag;

        // Decoder & post-processing state
        private int predictor;
        private int stepIndex;
        private short lastSample;
        private short prevDecoded;
        private double agcPeak;
        private long framesInUtterance;
        private DateTime utteranceStart;
        private List<short> dumpBuffer;
        private readonly object decoderLock = new object();

        public event Action OnVoiceStart;
        public event Action<long, double> OnVoiceStop;
        public event Action<short[]> OnAudioFrame;
        public event Action<bool, string> OnConnectionChanged;

        public BleAtvvClient(DeviceConfig deviceConfig, AudioConfig audioConfig, bool enableDumpWav) {
            deviceCfg = deviceConfig;
            audioCfg = audioConfig;
            dumpWav = enableDumpWav;
        }

        public void RequestStop() {
            stopping = true;
            CleanupBle();
        }

        public async Task RunLoopAsync() {
            while (!stopping) {
                try {
                    bool ok = await ConnectAndHandshakeAsync();
                    if (!ok) {
                        await Task.Delay(2500);
                        continue;
                    }

                    disconnectedFlag = false;
                    while (!stopping && !disconnectedFlag) {
                        await Task.Delay(5000);
                        if (stopping || disconnectedFlag) break;
                        if (device == null || device.ConnectionStatus != BluetoothConnectionStatus.Connected) {
                            Console.WriteLine("[BLE] Remote disconnected (sleep or out of range). Waiting to reconnect...");
                            if (OnConnectionChanged != null) OnConnectionChanged(false, "等待遥控器唤醒重连...");
                            break;
                        }
                        try {
                            await WriteCmdAsync(new byte[] { 0x0E, 0x00 }); // MIC_EXTEND keepalive
                        } catch {
                            Console.WriteLine("[BLE] Keepalive failed, reconnecting...");
                            if (OnConnectionChanged != null) OnConnectionChanged(false, "正在重连遥控器...");
                            break;
                        }
                    }
                } catch (Exception ex) {
                    if (!stopping) Console.WriteLine("[BLE] Loop error: " + ex.Message);
                } finally {
                    if (isTalking) {
                        isTalking = false;
                        if (OnVoiceStop != null) OnVoiceStop(framesInUtterance, (DateTime.Now - utteranceStart).TotalSeconds);
                    }
                    CleanupBle();
                }

                if (!stopping) {
                    await Task.Delay(2000);
                }
            }
        }

        private async Task<bool> ConnectAndHandshakeAsync() {
            var sel = BluetoothLEDevice.GetDeviceSelector();
            var devs = await AsTask(DeviceInformation.FindAllAsync(sel));

            DeviceInformation target = null;
            if (!string.IsNullOrEmpty(deviceCfg.macAddress)) {
                string mac = deviceCfg.macAddress.Replace("-", ":").ToLowerInvariant();
                target = devs.FirstOrDefault(d => d.Id.ToLowerInvariant().IndexOf(mac) >= 0);
            }
            if (target == null && deviceCfg.nameKeywords != null) {
                foreach (var kw in deviceCfg.nameKeywords) {
                    if (string.IsNullOrEmpty(kw)) continue;
                    target = devs.FirstOrDefault(d => d.Name != null && d.Name.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (target != null) break;
                }
            }
            if (target == null) {
                Console.WriteLine("[BLE] Remote not found in paired BLE devices. Pair it in Windows Bluetooth settings first.");
                return false;
            }

            device = await AsTask(BluetoothLEDevice.FromIdAsync(target.Id));
            if (device == null) {
                Console.WriteLine("[BLE] Failed to open BLE device.");
                return false;
            }

            HookConnectionStatus(device, (TypedEventHandler<BluetoothLEDevice, object>)((sender, args) => {
                if (sender.ConnectionStatus == BluetoothConnectionStatus.Disconnected) {
                    disconnectedFlag = true;
                }
            }));

            GattDeviceService svc = null;
            GattCharacteristic cmd = null, aud = null, ctl = null;
            for (int attempt = 1; attempt <= 5 && !stopping; attempt++) {
                var svcRes = await AsTask(device.GetGattServicesAsync(BluetoothCacheMode.Uncached));
                if (svcRes.Status == GattCommunicationStatus.Success) {
                    svc = svcRes.Services.FirstOrDefault(s => s.Uuid == SVC_ATVV);
                    if (svc != null) {
                        var chRes = await AsTask(svc.GetCharacteristicsAsync(BluetoothCacheMode.Uncached));
                        if (chRes.Status == GattCommunicationStatus.Success) {
                            cmd = chRes.Characteristics.FirstOrDefault(c => c.Uuid == CH_CMD);
                            aud = chRes.Characteristics.FirstOrDefault(c => c.Uuid == CH_AUD);
                            ctl = chRes.Characteristics.FirstOrDefault(c => c.Uuid == CH_CTL);
                            if (cmd != null && aud != null && ctl != null) break;
                        }
                    }
                }
                Console.WriteLine("[BLE] Waiting for ATVV GATT service (press any key on remote to wake)... (" + attempt + "/5)");
                await Task.Delay(1200);
            }

            if (svc == null || cmd == null || aud == null || ctl == null) {
                Console.WriteLine("[BLE] ATVV service unavailable (remote may be asleep). Press any key on remote to wake it.");
                return false;
            }

            atvvService = svc;
            chCmd = cmd;
            chAud = aud;
            chCtl = ctl;

            HookValueChanged(chCtl, (TypedEventHandler<GattCharacteristic, GattValueChangedEventArgs>)OnCtlNotify);
            HookValueChanged(chAud, (TypedEventHandler<GattCharacteristic, GattValueChangedEventArgs>)OnAudioNotify);

            var rCtl = await AsTask(chCtl.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify));
            var rAud = await AsTask(chAud.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify));
            if (rCtl != GattCommunicationStatus.Success || rAud != GattCommunicationStatus.Success) {
                Console.WriteLine("[BLE] Failed to subscribe ATVV notifications (CTL=" + rCtl + ", AUD=" + rAud + ")");
                return false;
            }

            // ATVV v1.0 handshake: GET_CAPS (8k+16k, HTT) + MIC_OPEN
            await WriteCmdAsync(new byte[] { 0x0A, 0x01, 0x00, 0x00, 0x03, 0x03 });
            await Task.Delay(400);
            await WriteCmdAsync(new byte[] { 0x0C, 0x00 });
            await Task.Delay(300);

            Console.WriteLine("[BLE] Connected & ATVV ready: " + target.Name);
            if (OnConnectionChanged != null) OnConnectionChanged(true, "已连接 (" + target.Name + ")");
            return true;
        }

        private void OnCtlNotify(GattCharacteristic sender, GattValueChangedEventArgs e) {
            byte[] b = ToBytes(e.CharacteristicValue);
            if (b.Length < 1) return;
            byte op = b[0];
            Console.WriteLine("[BLE] CTL: " + BitConverter.ToString(b));

            // AUDIO_START with HTT reason (04 03 ...) or PTT/search start
            if (op == 0x04 && b.Length >= 2 && b[1] != 0x00) {
                lock (decoderLock) {
                    predictor = 0;
                    stepIndex = 0;
                    lastSample = 0;
                    prevDecoded = 0;
                    agcPeak = 1000.0;
                    framesInUtterance = 0;
                    utteranceStart = DateTime.Now;
                    if (dumpWav) dumpBuffer = new List<short>();
                    isTalking = true;
                }
                if (OnVoiceStart != null) OnVoiceStart();
            }
            // AUDIO_STOP with HTT release (00 02)
            else if (op == 0x00 && b.Length >= 2 && b[1] == 0x02) {
                long frames = 0;
                double secs = 0;
                short[] dumpCopy = null;
                lock (decoderLock) {
                    if (!isTalking) return;
                    isTalking = false;
                    frames = framesInUtterance;
                    secs = (DateTime.Now - utteranceStart).TotalSeconds;
                    if (dumpWav && dumpBuffer != null && dumpBuffer.Count > 0) {
                        dumpCopy = dumpBuffer.ToArray();
                        dumpBuffer = null;
                    }
                }
                if (dumpCopy != null) {
                    SaveDumpWav(dumpCopy);
                }
                if (OnVoiceStop != null) OnVoiceStop(frames, secs);
            }
            else if (op == 0x00 && b.Length >= 2 && b[1] == 0x00) {
                bool wasTalking = isTalking;
                isTalking = false;
                if (wasTalking && OnVoiceStop != null) {
                    OnVoiceStop(framesInUtterance, (DateTime.Now - utteranceStart).TotalSeconds);
                }
            }
            else if (op == 0x0B) {
                Console.WriteLine("[BLE] CAPS_RESP: " + BitConverter.ToString(b));
            }
            else if (op == 0x04 && b.Length >= 2 && b[1] == 0x00) {
                // Initial MIC_OPEN ack
            }
            else {
                Console.WriteLine("[BLE] CTL: " + BitConverter.ToString(b));
            }
        }

        private void OnAudioNotify(GattCharacteristic sender, GattValueChangedEventArgs e) {
            if (!isTalking) return;
            byte[] raw = ToBytes(e.CharacteristicValue);
            if (raw.Length == 0) return;

            int byteCount = raw.Length;
            short[] samples = new short[byteCount * 2];

            lock (decoderLock) {
                if (!isTalking) return;
                int pred = predictor;
                int si = stepIndex;
                int k = 0;
                for (int i = 0; i < byteCount; i++) {
                    samples[k++] = (short)DecodeNibble(raw[i] >> 4, ref pred, ref si);
                    samples[k++] = (short)DecodeNibble(raw[i] & 0x0F, ref pred, ref si);
                }
                predictor = pred;
                stepIndex = si;

                Declip(samples);
                Lowpass(samples);
                ApplyAgc(samples);

                framesInUtterance++;
                if (dumpWav && dumpBuffer != null) {
                    dumpBuffer.AddRange(samples);
                }
            }

            if (OnAudioFrame != null) OnAudioFrame(samples);
        }

        private static int DecodeNibble(int nibble, ref int predictor, ref int stepIndex) {
            int step = STEP_TABLE[stepIndex];
            int diff = step >> 3;
            if ((nibble & 1) != 0) diff += step >> 2;
            if ((nibble & 2) != 0) diff += step >> 1;
            if ((nibble & 4) != 0) diff += step;
            if ((nibble & 8) != 0) predictor -= diff; else predictor += diff;
            if (predictor > 32767) predictor = 32767;
            if (predictor < -32768) predictor = -32768;
            stepIndex += INDEX_TABLE[nibble & 7];
            if (stepIndex < 0) stepIndex = 0;
            if (stepIndex > 88) stepIndex = 88;
            return predictor;
        }

        private void Declip(short[] s) {
            const int threshold = 1000;
            int len = s.Length;
            int prev = prevDecoded;
            for (int i = 0; i < len; i++) {
                int p = (i == 0) ? prev : s[i - 1];
                int nx = (i == len - 1) ? s[i] : s[i + 1];
                int cur = s[i];
                int dp = Math.Abs(cur - p);
                int dn = Math.Abs(cur - nx);
                int nd = Math.Abs(nx - p);
                if (dp > threshold && dn > threshold && Math.Min(dp, dn) > nd * 2) {
                    s[i] = (short)((p + nx) / 2);
                }
            }
            prevDecoded = s[len - 1];
        }

        private void Lowpass(short[] s) {
            if (s.Length == 0) return;
            short prev = lastSample;
            for (int i = 0; i < s.Length - 1; i++) {
                short cur = s[i];
                s[i] = (short)((prev + 2 * cur + s[i + 1]) >> 2);
                prev = cur;
            }
            lastSample = s[s.Length - 1];
        }

        private void ApplyAgc(short[] s) {
            double target = audioCfg.agcTarget > 0 ? audioCfg.agcTarget : 26000.0;
            double maxGain = audioCfg.agcMaxGain > 0 ? audioCfg.agcMaxGain : 30.0;
            const double decay = 0.9997;
            const double floor = 200.0;

            for (int i = 0; i < s.Length; i++) {
                double v = s[i];
                double a = v < 0 ? -v : v;
                if (a > agcPeak) agcPeak = a; else agcPeak *= decay;
                double gain = Math.Min(maxGain, target / Math.Max(agcPeak, floor));
                v *= gain;
                if (v > 32767.0) v = 32767.0;
                else if (v < -32768.0) v = -32768.0;
                s[i] = (short)v;
            }
        }

        private void SaveDumpWav(short[] pcm) {
            try {
                string file = "dump_" + DateTime.Now.ToString("HHmmss") + ".wav";
                double sumSq = 0;
                int clipped = 0;
                int peak = 0;
                for (int i = 0; i < pcm.Length; i++) {
                    int a = Math.Abs((int)pcm[i]);
                    if (a > peak) peak = a;
                    if (a >= 32760) clipped++;
                    sumSq += (double)pcm[i] * pcm[i];
                }
                double rms = Math.Sqrt(sumSq / Math.Max(1, pcm.Length));

                int dataSize = pcm.Length * 2;
                using (var fs = new FileStream(file, FileMode.Create))
                using (var bw = new BinaryWriter(fs)) {
                    bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                    bw.Write(36 + dataSize);
                    bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                    bw.Write(Encoding.ASCII.GetBytes("fmt "));
                    bw.Write(16);
                    bw.Write((short)1); // PCM
                    bw.Write((short)1); // mono
                    bw.Write(SampleRate);
                    bw.Write(SampleRate * 2);
                    bw.Write((short)2);
                    bw.Write((short)16);
                    bw.Write(Encoding.ASCII.GetBytes("data"));
                    bw.Write(dataSize);
                    byte[] bytes = new byte[dataSize];
                    System.Buffer.BlockCopy(pcm, 0, bytes, 0, dataSize);
                    bw.Write(bytes);
                }
                Console.WriteLine("[DUMP] Saved " + file + " (" + pcm.Length + " samples, RMS=" + rms.ToString("0") +
                                  ", peak=" + peak + ", clipped=" + (100.0 * clipped / Math.Max(1, pcm.Length)).ToString("0.00") + "%)");
            } catch (Exception ex) {
                Console.WriteLine("[DUMP] Save failed: " + ex.Message);
            }
        }

        private async Task WriteCmdAsync(byte[] data) {
            if (chCmd == null) throw new InvalidOperationException("chCmd not ready");
            var w = new DataWriter();
            w.WriteBytes(data);
            var status = await AsTask(chCmd.WriteValueAsync(w.DetachBuffer()));
            if (status != GattCommunicationStatus.Success) {
                throw new Exception("GATT write failed: " + status);
            }
        }

        private void CleanupBle() {
            chCmd = null;
            chAud = null;
            chCtl = null;
            if (atvvService != null) {
                try { atvvService.Dispose(); } catch { }
                atvvService = null;
            }
            if (device != null) {
                try { device.Dispose(); } catch { }
                device = null;
            }
        }

        private static void HookValueChanged(object instance, Delegate handler) {
            var mi = instance.GetType().GetMethod("add_ValueChanged",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            mi.Invoke(instance, new object[] { handler });
        }

        private static void HookConnectionStatus(object instance, Delegate handler) {
            var mi = instance.GetType().GetMethod("add_ConnectionStatusChanged",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            mi.Invoke(instance, new object[] { handler });
        }

        private static Task<T> AsTask<T>(IAsyncOperation<T> op) {
            var tcs = new TaskCompletionSource<T>();
            op.Completed = (o, s) => {
                try {
                    if (s == AsyncStatus.Completed) tcs.TrySetResult(o.GetResults());
                    else if (s == AsyncStatus.Error) tcs.TrySetException(o.ErrorCode);
                    else tcs.TrySetCanceled();
                } catch (Exception ex) {
                    tcs.TrySetException(ex);
                }
            };
            return tcs.Task;
        }

        private static byte[] ToBytes(IBuffer buf) {
            var r = DataReader.FromBuffer(buf);
            byte[] b = new byte[buf.Length];
            r.ReadBytes(b);
            return b;
        }
    }
}
