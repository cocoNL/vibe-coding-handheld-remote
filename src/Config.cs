using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace VibeRemote {
    public class AppConfig {
        public DeviceConfig device { get; set; }
        public AudioConfig audio { get; set; }
        public VoiceConfig voice { get; set; }
        public WatcherConfig watcher { get; set; }
        public KeyMapConfig keymap { get; set; }
        public RadialMenuConfig radialMenu { get; set; }

        public AppConfig() {
            device = new DeviceConfig();
            audio = new AudioConfig();
            voice = new VoiceConfig();
            watcher = new WatcherConfig();
            keymap = new KeyMapConfig();
            radialMenu = new RadialMenuConfig();
        }

        public static AppConfig Load(string path) {
            AppConfig cfg = new AppConfig();
            if (!File.Exists(path)) {
                Console.WriteLine("[CFG] config file not found, using defaults: " + path);
                return cfg;
            }
            string json = File.ReadAllText(path, Encoding.UTF8);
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
            if (loaded.radialMenu == null) loaded.radialMenu = new RadialMenuConfig();
            if (loaded.radialMenu.wheels == null) loaded.radialMenu.wheels = new RadialWheelConfig[0];
            for (int i = 0; i < loaded.radialMenu.wheels.Length; i++) {
                if (loaded.radialMenu.wheels[i] == null) loaded.radialMenu.wheels[i] = new RadialWheelConfig();
                loaded.radialMenu.wheels[i].EnsureSlots();
            }
            if (loaded.radialMenu.longPressMs <= 0) loaded.radialMenu.longPressMs = 1500;
            return loaded;
        }

        public void Save(string path) {
            try {
                var ser = new JavaScriptSerializer();
                string raw = ser.Serialize(this);
                string pretty = PrettyPrintJson(raw);
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, pretty + Environment.NewLine, new UTF8Encoding(false));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            } catch (Exception ex) {
                Console.WriteLine("[CFG] Save failed: " + ex.Message);
            }
        }

        private static string PrettyPrintJson(string json) {
            var sb = new StringBuilder(json.Length * 2);
            int indent = 0;
            bool inString = false;
            bool escape = false;
            for (int i = 0; i < json.Length; i++) {
                char c = json[i];
                if (inString) {
                    sb.Append(c);
                    if (escape) { escape = false; }
                    else if (c == '\\') { escape = true; }
                    else if (c == '"') { inString = false; }
                    continue;
                }
                if (c == '"') {
                    inString = true;
                    sb.Append(c);
                } else if (c == '{' || c == '[') {
                    sb.Append(c);
                    if (i + 1 < json.Length && ((c == '{' && json[i + 1] == '}') || (c == '[' && json[i + 1] == ']'))) {
                        sb.Append(json[++i]);
                    } else {
                        indent++;
                        sb.Append(Environment.NewLine);
                        sb.Append(' ', indent * 2);
                    }
                } else if (c == '}' || c == ']') {
                    indent = Math.Max(0, indent - 1);
                    sb.Append(Environment.NewLine);
                    sb.Append(' ', indent * 2);
                    sb.Append(c);
                } else if (c == ',') {
                    sb.Append(c);
                    sb.Append(Environment.NewLine);
                    sb.Append(' ', indent * 2);
                } else if (c == ':') {
                    sb.Append(": ");
                } else if (!char.IsWhiteSpace(c)) {
                    sb.Append(c);
                }
            }
            return sb.ToString();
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
        public int scanCode { get; set; }
        public string hotkey { get; set; }
    }

    public class RadialMenuConfig {
        public bool enabled { get; set; }
        public int toggleVk { get; set; }
        public int nextWheelVk { get; set; }
        public bool swallowNextWheelWhenClosed { get; set; }
        public bool closeAfterSelect { get; set; }
        public int flashMs { get; set; }
        public int longPressMs { get; set; }
        public RadialWheelConfig[] wheels { get; set; }

        public RadialMenuConfig() {
            enabled = true;
            toggleVk = 93;       // VK_APPS (Menu key)
            nextWheelVk = 36;    // VK_HOME (Home / small house key)
            swallowNextWheelWhenClosed = true;
            closeAfterSelect = false;
            flashMs = 150;
            longPressMs = 1500;
            wheels = new RadialWheelConfig[0];
        }
    }

    public class RadialWheelConfig {
        public RadialSlotConfig up { get; set; }
        public RadialSlotConfig right { get; set; }
        public RadialSlotConfig down { get; set; }
        public RadialSlotConfig left { get; set; }

        public RadialWheelConfig() {
            EnsureSlots();
        }

        public void EnsureSlots() {
            if (up == null) up = new RadialSlotConfig();
            if (right == null) right = new RadialSlotConfig();
            if (down == null) down = new RadialSlotConfig();
            if (left == null) left = new RadialSlotConfig();
        }

        public RadialSlotConfig GetSlot(int dir) {
            EnsureSlots();
            if (dir == 0) return up;
            if (dir == 1) return right;
            if (dir == 2) return down;
            if (dir == 3) return left;
            return null;
        }

        public bool IsCompletelyEmpty() {
            EnsureSlots();
            return string.IsNullOrEmpty(up.hotkey) &&
                   string.IsNullOrEmpty(right.hotkey) &&
                   string.IsNullOrEmpty(down.hotkey) &&
                   string.IsNullOrEmpty(left.hotkey);
        }

        public bool IsCompletelyFull() {
            EnsureSlots();
            return !string.IsNullOrEmpty(up.hotkey) &&
                   !string.IsNullOrEmpty(right.hotkey) &&
                   !string.IsNullOrEmpty(down.hotkey) &&
                   !string.IsNullOrEmpty(left.hotkey);
        }
    }

    public class RadialSlotConfig {
        public string hotkey { get; set; }
        public RadialSlotConfig() { hotkey = ""; }
    }
}
