using System;
using System.IO;
using System.Web.Script.Serialization;

namespace VibeRemote {
    public class AppConfig {
        public DeviceConfig device { get; set; }
        public AudioConfig audio { get; set; }
        public VoiceConfig voice { get; set; }
        public WatcherConfig watcher { get; set; }
        public KeyMapConfig keymap { get; set; }

        public AppConfig() {
            device = new DeviceConfig();
            audio = new AudioConfig();
            voice = new VoiceConfig();
            watcher = new WatcherConfig();
            keymap = new KeyMapConfig();
        }

        public static AppConfig Load(string path) {
            AppConfig cfg = new AppConfig();
            if (!File.Exists(path)) {
                Console.WriteLine("[CFG] config file not found, using defaults: " + path);
                return cfg;
            }
            string json = File.ReadAllText(path, System.Text.Encoding.UTF8);
            var ser = new JavaScriptSerializer();
            AppConfig loaded = ser.Deserialize<AppConfig>(json);
            if (loaded == null) return cfg;
            if (loaded.device == null) loaded.device = new DeviceConfig();
            if (loaded.audio == null) loaded.audio = new AudioConfig();
            if (loaded.voice == null) loaded.voice = new VoiceConfig();
            if (loaded.voice.defaultAction == null) loaded.voice.defaultAction = new VoiceActionConfig();
            if (loaded.voice.apps == null) loaded.voice.apps = new AppVoiceRule[0];
            if (loaded.watcher == null) loaded.watcher = new WatcherConfig();
            if (loaded.watcher.targetProcesses == null || loaded.watcher.targetProcesses.Length == 0) {
                loaded.watcher.targetProcesses = new string[] { "Antigravity", "ChatGPT", "Codex" };
            }
            if (loaded.keymap == null) loaded.keymap = new KeyMapConfig();
            if (loaded.keymap.bindings == null) loaded.keymap.bindings = new KeyBinding[0];
            return loaded;
        }

        public bool IsConfiguredVoiceApp(string processName) {
            if (string.IsNullOrEmpty(processName) || voice == null || voice.apps == null) return false;
            for (int i = 0; i < voice.apps.Length; i++) {
                AppVoiceRule rule = voice.apps[i];
                if (rule != null && !string.IsNullOrEmpty(rule.process) &&
                    string.Equals(rule.process, processName, StringComparison.OrdinalIgnoreCase)) {
                    return true;
                }
            }
            return false;
        }

        public VoiceActionConfig ResolveVoiceAction(string processName) {
            if (!string.IsNullOrEmpty(processName) && voice != null && voice.apps != null) {
                for (int i = 0; i < voice.apps.Length; i++) {
                    AppVoiceRule rule = voice.apps[i];
                    if (rule != null && !string.IsNullOrEmpty(rule.process) &&
                        string.Equals(rule.process, processName, StringComparison.OrdinalIgnoreCase)) {
                        var act = new VoiceActionConfig();
                        act.mode = string.IsNullOrEmpty(rule.mode) ? "toggle" : rule.mode;
                        act.hotkey = rule.hotkey ?? "";
                        act.stopHotkey = rule.stopHotkey ?? "";
                        return act;
                    }
                }
            }
            if (voice != null && voice.defaultAction != null) return voice.defaultAction;
            return new VoiceActionConfig();
        }
    }

    public class DeviceConfig {
        public string[] nameKeywords { get; set; }
        public string macAddress { get; set; }

        public DeviceConfig() {
            nameKeywords = new string[] { "小米蓝牙语音遥控器", "MI RC" };
            macAddress = "";
        }
    }

    public class AudioConfig {
        public string virtualSpeakerMatch { get; set; }
        public string virtualMicMatch { get; set; }
        public string switchDefaultMic { get; set; }
        public int switchDelayMs { get; set; }
        public int releaseTailMs { get; set; }
        public double agcTarget { get; set; }
        public double agcMaxGain { get; set; }

        public AudioConfig() {
            virtualSpeakerMatch = "CABLE Input";
            virtualMicMatch = "CABLE Output";
            switchDefaultMic = "while_talking";
            switchDelayMs = 80;
            releaseTailMs = 250;
            agcTarget = 26000;
            agcMaxGain = 30;
        }
    }

    public class VoiceConfig {
        public int swallowVoiceHidVk { get; set; }
        public bool swallowOnlyInConfiguredApps { get; set; }
        public bool swallowPowerKey { get; set; }
        public int swallowPowerScanCode { get; set; }
        public VoiceActionConfig defaultAction { get; set; }
        public AppVoiceRule[] apps { get; set; }

        public VoiceConfig() {
            swallowVoiceHidVk = 116; // VK_F5
            swallowOnlyInConfiguredApps = true;
            swallowPowerKey = true;
            swallowPowerScanCode = 0x5E; // HID Keyboard Power (0x66) -> PS/2 E0 5E
            defaultAction = new VoiceActionConfig();
            apps = new AppVoiceRule[0];
        }
    }

    public class WatcherConfig {
        public string[] targetProcesses { get; set; }
        public int pollIntervalMs { get; set; }
        public int disconnectGraceMs { get; set; }

        public WatcherConfig() {
            targetProcesses = new string[] { "Antigravity", "ChatGPT", "Codex" };
            pollIntervalMs = 2000;
            disconnectGraceMs = 15000;
        }
    }

    public class VoiceActionConfig {
        public string mode { get; set; }
        public string hotkey { get; set; }
        public string stopHotkey { get; set; }

        public VoiceActionConfig() {
            mode = "mic_only";
            hotkey = "";
            stopHotkey = "";
        }
    }

    public class AppVoiceRule {
        public string process { get; set; }
        public string mode { get; set; }
        public string hotkey { get; set; }
        public string stopHotkey { get; set; }
    }

    public class KeyMapConfig {
        public bool enabled { get; set; }
        public KeyBinding[] bindings { get; set; }

        public KeyMapConfig() {
            enabled = false;
            bindings = new KeyBinding[0];
        }
    }

    public class KeyBinding {
        public string id { get; set; }
        public string name { get; set; }
        public int vk { get; set; }
        public string hotkey { get; set; }
    }
}
