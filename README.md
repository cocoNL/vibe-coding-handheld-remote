# vibe-coding-handheld-remote

把**小米蓝牙语音遥控器（RC001-MS）**接入 Windows 11，用作 **Antigravity / Codex** 等桌面端 AI 编程工具的**手持语音输入器**：

- 在 Antigravity / Codex 输入框聚焦状态下，**按住遥控器右上角「语音键」直接说话，松开即停**，自动复用目标软件自带的听写/语音模型将文字实时输入到输入框；说完后按遥控器中间的**「确定键」**（硬件原生发送 `Enter`）即可直接发送消息；
- 仅在按住语音键期间临时将系统默认麦克风切到虚拟声卡，松开立刻还原原笔记本麦克风，不影响平时开会或语音通话；
- 自动拦截遥控器语音键附带的误触键盘键值（`F5`），防止在 IDE 内误触发调试或刷新；
- 纯 Windows 原生 C#（直接用系统自带 `csc.exe` 编译，免内核驱动、零外部 SDK/运行时依赖），结构清晰，预留了 `keymap` 按键映射扩展位。

---

## 实测验证环境

- **遥控器硬件**：小米蓝牙语音遥控器，认证型号 `RC001-MS`（金属 NFC 款，2 节 7 号电池；蓝牙名称 `小米蓝牙语音遥控器`，VID `2717` / PID `32B8`）
- **操作系统**：Windows 11 x64（内置 BLE / WinRT GATT + .NET Framework `csc.exe`）
- **实测客户端**：
  - **Antigravity**（`Antigravity.exe`）：自动触发 `Ctrl+M`（`Record Audio`）
  - **Codex Desktop**（Windows Store `OpenAI.Codex`，前台进程 `ChatGPT.exe`）：自动触发 `Ctrl+Shift+D`（`听写`）

---

## 工作原理

```text
按住遥控器语音键
  ├── BLE HID 层发出 F5 ──▶ 低级键盘钩子直接拦截（不干扰 IDE）
  └── BLE ATVV 控制通道收到 AUDIO_START (04-03-...)
        ├── 临时将 Windows 默认录音设备切到 CABLE Output
        ├── 识别当前前台窗口进程（Antigravity / ChatGPT），自动发送对应听写快捷键
        └── 实时接收 16 kHz IMA ADPCM 音频帧 → Declip / 低通 / AGC → 推流到 CABLE Input

松开遥控器语音键
  └── BLE ATVV 控制通道收到 AUDIO_STOP (00-02)
        ├── 延迟 250 ms 排空尾音（避免吞掉最后一个字）
        ├── 再次发送听写快捷键结束录入，文字上屏
        └── 自动恢复原本的默认麦克风
```

---

## 首次使用准备

### 1. 蓝牙配对遥控器
1. 打开 Windows **设置 → 蓝牙和其他设备 → 添加设备 → 蓝牙**。
2. 同时长按遥控器左侧 **「主页键（小房子）」+「菜单键（≡）」** 约 3~5 秒进入配对模式。
3. 在电脑蓝牙列表中点击 **「小米蓝牙语音遥控器」** 完成配对。

### 2. 安装虚拟声卡 VB-Cable
1. 前往官网免费下载 Windows 版 [VB-Audio Virtual Cable](https://vb-audio.com/Cable/)（`VBCABLE_Driver_Pack`）。
2. **先完整解压**压缩包，右键 **`VBCABLE_Setup_x64.exe`** → **「以管理员身份运行」** → 点击 **Install Driver**。
3. 安装完成后，如发现电脑默认扬声器或默认麦克风被切到了 `CABLE Input` / `CABLE Output`，可运行：
   ```bat
   VibeRemote.exe --restore-audio
   ```
   一键切回物理扬声器和物理麦克风。

---

## 编译与日常使用

### 编译（首次或修改源码后）
双击或命令行运行：
```bat
build.bat
```
直接调用系统自带的 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` 编译生成 `VibeRemote.exe`（约 1 秒，无需安装 Visual Studio 或 .NET SDK）。

### 日常使用（推荐：后台托盘模式，无黑框）
- **启动**：双击 **`start-tray.vbs`**
  - 无控制台黑框，常驻右下角系统托盘图标：
    - **灰色麦克风**：正在连接 / 等待遥控器唤醒
    - **绿色麦克风**：已连接就绪，随时可按住语音键说话
    - **红色麦克风**：正在语音听写中
  - 右键托盘图标可查看状态、打开 `config.json`、查看 `VibeRemote.log` 或安全退出（退出时自动还原默认麦克风）。
- **停止**：右键托盘图标选 **「退出」**，或双击 **`stop.bat`**。
- **开机自启（可选）**：按 `Win + R` 输入 `shell:startup` 回车，把 `start-tray.vbs` 的快捷方式拖进该文件夹即可。

### 控制台调试模式
- 双击 **`start.bat`** 可在前台控制台查看实时日志。
- 常用命令行参数：
  - `VibeRemote.exe --list-audio`：列出当前所有播放/录音设备及默认项
  - `VibeRemote.exe --restore-audio`：将误切到 VB-Cable 的默认扬声器/麦克风还原回物理设备
  - `VibeRemote.exe --debug-keys`：打印物理按键的 VK 码与扫描码（方便后续扩展键位映射）
  - `VibeRemote.exe --dump`：将每次按住语音键解码后的音频保存为 `dump_*.wav` 以便排查音质
  - `VibeRemote.exe --mic-only`：仅桥接虚拟麦克风，不自动发送听写快捷键

---

## 配置说明（`config.json`）

```json
{
  "device": {
    "nameKeywords": ["小米蓝牙语音遥控器", "MI RC"],
    "macAddress": ""
  },
  "audio": {
    "virtualSpeakerMatch": "CABLE Input",
    "virtualMicMatch": "CABLE Output",
    "switchDefaultMic": "while_talking",
    "switchDelayMs": 80,
    "releaseTailMs": 250,
    "agcTarget": 26000,
    "agcMaxGain": 30
  },
  "voice": {
    "swallowVoiceHidVk": 116,
    "defaultAction": {
      "mode": "mic_only",
      "hotkey": "",
      "stopHotkey": ""
    },
    "apps": [
      { "process": "Antigravity", "mode": "toggle", "hotkey": "LCTRL+M" },
      { "process": "ChatGPT",     "mode": "toggle", "hotkey": "LCTRL+SHIFT+D" },
      { "process": "Codex",       "mode": "toggle", "hotkey": "LCTRL+SHIFT+D" }
    ]
  },
  "keymap": {
    "enabled": false,
    "bindings": []
  }
}
```

- **新增其他软件听写**：在 `voice.apps` 里增加一项（`process` 为任务管理器里的进程名，不含 `.exe`；`mode` 支持 `toggle` / `hold` / `mic_only`）。如果希望在其他任意软件也能触发 Windows 系统语音键入，可以把 `defaultAction` 改为 `"mode": "toggle", "hotkey": "LWIN+H"`。
- **预留键位映射扩展**：后续如需映射遥控器其他按键（如确定键、返回键、电源键、方向键），可用 `VibeRemote.exe --debug-keys` 获取按键 `vk` 值，并在 `keymap` 中开启 `enabled: true` 添加 `bindings` 规则。

---

## 项目结构

```text
├── src/
│   ├── Program.cs         # 入口、状态协调、单实例锁与优雅退出
│   ├── BleAtvvClient.cs   # BLE 连接、ATVV v1.0 握手、IMA ADPCM 解码、Declip/低通/AGC、自动重连
│   ├── AudioBridge.cs     # VB-Cable waveOut 实时推流、Windows 默认音频设备切换与恢复
│   ├── InputBridge.cs     # 低级键盘钩子（F5 拦截 + keymap 预留）、前台进程识别、SendInput 热键注入
│   ├── TrayIcon.cs        # 系统托盘状态图标与右键菜单
│   └── Config.cs          # config.json 配置加载与进程规则匹配
├── config.json            # 运行配置
├── build.bat              # 一键编译（系统自带 csc.exe）
├── start-tray.vbs         # 日常无窗口后台托盘启动（推荐）
├── start.bat              # 前台控制台调试启动
├── stop.bat               # 停止后台实例并确保默认音频还原
└── LICENSE                # MIT License
```

---

## 致谢与协议

- 本项目以 **MIT License** 开源。
- 小米蓝牙语音遥控器的 BLE ATVV v1.0 协议参数与 IMA ADPCM 实时解码管线思路参考了 MIT 协议开源项目 [QL-4/RemoteMapper](https://github.com/QL-4/RemoteMapper)。
- 虚拟声卡驱动采用第三方免费软件 [VB-Audio Virtual Cable](https://vb-audio.com/Cable/)（本项目不含驱动文件，请从官网获取）。
