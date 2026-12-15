# vibe-coding-handheld-remote

把**小米蓝牙语音遥控器（RC001-MS）**接入 Windows 11，用作 **Antigravity / Codex** 等桌面端 AI 编程工具的**手持语音输入器**：

- 在 Antigravity / Codex 输入框聚焦状态下，**按住遥控器右上角「语音键」直接说话，松开即停**，自动复用目标软件自带的听写/语音模型将文字实时输入到输入框；说完后按遥控器中间的**「确定键」**（硬件原生发送 `Enter`）即可直接发送消息；
- 仅在按住语音键期间临时将系统默认麦克风切到虚拟声卡，松开立刻还原原笔记本麦克风，不影响平时开会或语音通话；
- 按需自动启停（`VibeWatcher.exe`）：**开机时不启动 `VibeRemote.exe`**，仅在「**Antigravity 或 Codex 运行中**」**且**「**遥控器蓝牙已连接**」两个条件同时满足时自动拉起托盘服务；两个软件连同后台全部退出（或遥控器断开超时）时自动优雅关闭并清理托盘图标；
- 仅在前台窗口为配置目标软件（Antigravity / Codex）时拦截语音键附带的误触 `F5`，切回浏览器等软件按物理键盘 `F5` 刷新完全不受影响；同时默认屏蔽遥控器红色电源键（`VK 0xFF / scan 0x5E`），防止误触影响电脑；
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
VibeWatcher.exe（极轻无界面守望，无窗口/无托盘/无钩子）
  └── 每 2 秒检查：
        (Antigravity / ChatGPT / Codex 任一运行) AND (小米遥控器蓝牙 IsConnected=True)
        ├── 同时满足 ──▶ 自动静默拉起 VibeRemote.exe（右下角出现托盘图标）
        └── 全部退出（含后台）或遥控器断开超时 ──▶ 通知 VibeRemote.exe 优雅退出

VibeRemote.exe（按住语音键时的完整链路）
  ├── BLE HID 层发出 F5 ──▶ 前台为 AGY/Codex 时拦截（不干扰其他软件按 F5）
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

### 1. 编译（首次或修改源码后）
双击或命令行运行：
```bat
build.bat
```
直接调用系统自带的 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` 编译生成 `VibeRemote.exe` 和 `VibeWatcher.exe`（约 1 秒，无需安装 Visual Studio 或 .NET SDK）。

### 2. 推荐日常用法：按需自动启停（免每次手动双击）
- **开启**：双击运行一次 **`install-autostart.bat`**
  - 只在当前用户启动目录（`shell:startup`）添加无界面守望程序 `VibeWatcher.exe`（无需管理员权限）；
  - 开机后不会启动 `VibeRemote.exe`；只有同时满足「打开了 Antigravity 或 Codex」且「小米遥控器已连上蓝牙」（闲置休眠时拿起遥控器随手按一下即可唤醒重连）时，才会在 2 秒内自动拉起 `VibeRemote.exe` 托盘图标；
  - 当 Antigravity 和 Codex 连同后台都彻底退出后，`VibeRemote.exe` 自动优雅退出、托盘图标立即消失；
  - 右下角托盘图标颜色含义：**绿色**=已连接就绪，**红色**=正在听写，**灰色**=等待重连；右键可打开配置、查看日志或手动退出。
- **取消**：双击运行 **`uninstall-autostart.bat`** 即可移除开机启动项并停止后台守望。

### 3. 手动启停与调试
- **`start-tray.vbs`**：手动后台托盘启动 `VibeRemote.exe`（无黑框）
- **`stop.bat`**：优雅停止 `VibeRemote.exe` 并确认恢复默认音频设备
- **`start.bat`**：前台控制台运行，查看实时日志
- 常用命令行参数：
  - `VibeRemote.exe --list-audio`：列出当前所有播放/录音设备及默认项
  - `VibeRemote.exe --restore-audio`：将误切到 VB-Cable 的默认扬声器/麦克风还原回物理设备
  - `VibeRemote.exe --debug-keys`：打印物理按键的 VK 码与扫描码（方便后续扩展键位映射）
  - `VibeRemote.exe --dump`：将每次按住语音键解码后的音频保存为 `dump_*.wav` 以便排查音质
  - `VibeRemote.exe --mic-only`：仅桥接虚拟麦克风，不自动发送听写快捷键
  - `VibeWatcher.exe --check`：检测一次当前软件与遥控器连接状态（写入 `VibeWatcher.log`）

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
    "swallowOnlyInConfiguredApps": true,
    "swallowPowerKey": true,
    "swallowPowerScanCode": 94,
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
  "watcher": {
    "targetProcesses": ["Antigravity", "ChatGPT", "Codex"],
    "pollIntervalMs": 2000,
    "disconnectGraceMs": 15000
  },
  "keymap": {
    "enabled": false,
    "bindings": []
  }
}
```

- **新增其他软件听写**：在 `voice.apps` 里增加一项（`process` 为任务管理器里的进程名，不含 `.exe`；`mode` 支持 `toggle` / `hold` / `mic_only`），同时按需将其进程名加入 `watcher.targetProcesses`。
- **预留键位映射扩展**：后续如需映射遥控器其他按键（如返回键、主页键、电源键、方向键），可用 `VibeRemote.exe --debug-keys` 获取按键 `vk` 值，并在 `keymap` 中开启 `enabled: true` 添加 `bindings` 规则。

---

## 项目结构

```text
├── src/
│   ├── Program.cs           # VibeRemote 入口、状态协调、单实例锁与优雅退出 IPC
│   ├── BleAtvvClient.cs     # BLE 连接、ATVV v1.0 握手、IMA ADPCM 解码、Declip/低通/AGC、自动重连
│   ├── AudioBridge.cs       # VB-Cable waveOut 实时推流、Windows 默认音频设备切换与恢复
│   ├── InputBridge.cs       # 低级键盘钩子（前台定向 F5 拦截 + keymap 预留）、SendInput 热键注入
│   ├── TrayIcon.cs          # 系统托盘状态图标与右键菜单
│   ├── Watcher.cs           # VibeWatcher 极轻无界面守望（双条件按需自动启停 VibeRemote）
│   └── Config.cs            # config.json 配置加载与进程规则匹配
├── config.json              # 运行配置
├── build.bat                # 一键编译 VibeRemote.exe + VibeWatcher.exe（系统自带 csc.exe）
├── install-autostart.bat    # 安装按需自动启停守望到当前用户开机启动并立即运行
├── uninstall-autostart.bat  # 卸载开机启动项并停止守望与语音服务
├── start-tray.vbs           # 手动无窗口后台托盘启动
├── start.bat                # 前台控制台调试启动
├── stop.bat                 # 优雅停止 VibeRemote 并确保默认音频还原
└── LICENSE                  # MIT License
```

---

## 致谢与协议

- 本项目以 **MIT License** 开源。
- 小米蓝牙语音遥控器的 BLE ATVV v1.0 协议参数与 IMA ADPCM 实时解码管线思路参考了 MIT 协议开源项目 [QL-4/RemoteMapper](https://github.com/QL-4/RemoteMapper)。
- 虚拟声卡驱动采用第三方免费软件 [VB-Audio Virtual Cable](https://vb-audio.com/Cable/)（本项目不含驱动文件，请从官网获取）。
