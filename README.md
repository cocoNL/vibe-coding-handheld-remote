# vibe-coding-handheld-remote

把**小米蓝牙语音遥控器（RC001-MS）**接入 Windows 11，用作 **Antigravity / Codex** 等桌面端 AI 编程工具的**手持语音输入与快捷轮盘控制器**：

- **单手按住说话**：在 Antigravity / Codex 输入框聚焦状态下，**按住遥控器右上角「语音键」直接说话，松开即停**，自动复用目标软件自带的听写/语音模型将文字实时输入到输入框；说完后按遥控器中间的**「确定键」**（硬件原生发送 `Enter`）即可直接发送消息；
- **智能默认麦克风切换**：仅在按住语音键期间临时将系统默认麦克风切到虚拟声卡，松开立刻还原原笔记本麦克风，不影响平时开会或语音通话；
- **按需自动启停（`VibeWatcher.exe`）**：开机时不启动 `VibeRemote.exe`，仅在「**Antigravity 或 Codex 运行中**」**且**「**遥控器蓝牙已连接**」两个条件同时满足时自动拉起托盘服务；两个软件连同后台全部退出（或遥控器断开超时）时自动优雅关闭并清理托盘图标；
- **全局液体玻璃多轮盘快捷键 HUD**：只要服务运行中，在任意前台软件下都可使用：
  - **红色电源键** → **`Backspace`**（支持按住连发退格，按 `VK 0xFF / scan 0x5E` 精确匹配，对物理键盘零冲突）；
  - **菜单键（`≡`）** → 在屏幕中央呼出/关闭 HiDPI 半透明液体玻璃 4 分区轮盘（不抢占窗口焦点，支持反复连按方向键触发快捷键，再次按菜单键或点击轮盘右上角圆形 `×` 按钮收起；按住轮盘中心小圆可用鼠标自由拖动整体位置，拖动轮盘左下角缩放手柄可以右上角为不动点等比缩放轮盘与字号，右侧操作提示/编辑规则卡片均支持最小化为小方块并随时点开还原）；
  - **小房子（主页键）** → 轮盘打开时短按循环切换轮盘（`轮盘 1/2`、`轮盘 2/2`…）；**长按 1.5 秒进入/退出编辑模式**，支持在轮盘内直接录制任意**键盘单键/组合键**与**鼠标操作（左键、右键、中键/滚轮按下、滚轮上下、侧键 1/2，以及 `Ctrl + 滚轮` 等键鼠组合）**、长按方向键 1.5 秒清除绑定、以及全轮盘填满后长按菜单键 1.5 秒动态新增轮盘（空轮盘离开时自动删除），右侧悬浮卡片实时显示对应模式的操作规则；
- **零侵入免驱动**：纯 Windows 原生 C#（直接用系统自带 `csc.exe` 编译，免内核驱动、零外部 SDK/运行时依赖）。

---

## 实测验证环境

- **遥控器硬件**：小米蓝牙语音遥控器，认证型号 `RC001-MS`（金属 NFC 款，2 节 7 号电池；蓝牙名称 `小米蓝牙语音遥控器`，VID `2717` / PID `32B8`）
- **操作系统**：Windows 11 x64（3K 200% HiDPI 实测，内置 BLE / WinRT GATT + .NET Framework `csc.exe`）
- **实测客户端**：
  - **Antigravity**（`Antigravity.exe`）：自动触发 `Ctrl+M`（`Record Audio`）
  - **Codex Desktop**（Windows Store `OpenAI.Codex`，前台进程 `ChatGPT.exe`）：自动触发 `Ctrl+Shift+D`（`听写`）

---

## 遥控器操作速查

| 按键 | 场景 | 行为 |
|---|---|---|
| **语音键（右上）** | Antigravity / Codex 前台 | 按住直接开始听写，松开结束并上屏（自动拦截误触 `F5`） |
| **确定键（圆盘中）** | 全局 | 原生 `Enter`（发送消息 / 确认） |
| **电源键（左上红）** | 全局 | `Backspace`（支持按住连发删字，不触发电脑电源动作） |
| **菜单键（`≡`）** | 常规模式 | 短按呼出轮盘 1 / 再次短按关闭轮盘 |
| **菜单键（`≡`）** | 编辑模式 | 短按关闭轮盘并回到常规模式；**所有轮盘全填满后长按 ≥ 1.5 秒**新增空白轮盘并自动切过去 |
| **小房子（主页键）** | 轮盘打开时 | 短按循环切换轮盘（常规与编辑模式均有效）；**长按 ≥ 1.5 秒**进入/退出编辑模式 |
| **方向键（上下左右）** | 轮盘常规模式 | 反复触发当前轮盘对应分区绑定（绑定滚轮上/下时支持按住平滑连滚；轮盘保持打开直到再按菜单键） |
| **方向键（上下左右）** | 轮盘编辑模式 | 短按进入该分区**键盘/鼠标录制**（支持单键、组合键、鼠标左/右/中键/滚轮上下/侧键及键鼠组合；录制完成自动保存到 `config.json` 并留在编辑模式；未录制前再按任意方向键取消）；**长按 ≥ 1.5 秒**清除该分区绑定 |

> **默认轮盘配置**：
> - **轮盘 1/2**：上 `Ctrl + A` ｜ 右 `Ctrl + C` ｜ 下 `Ctrl + V` ｜ 左 `Ctrl + Z`
> - **轮盘 2/2**：上 `Ctrl + X` ｜ 右 `Ctrl + Y` ｜ 下 `Ctrl + S` ｜ 左 留空
> - **空轮盘自动清理**：任何轮盘（无论是新增的空轮盘，还是在编辑模式中被清空全部快捷键的已有轮盘），在切换其他轮盘、退出编辑模式或关闭轮盘时若仍无任何按键绑定，都会自动删除不保留（至少保留 1 个轮盘）。

---

## 首次使用准备

### 1. 蓝牙配对遥控器
1. 打开 Windows **设置 → 蓝牙和其他设备 → 添加设备 → 蓝牙**。
2. 同时长按遥控器左侧 **「主页键（小房子）」+「菜单键（≡）」** 约 3~5 秒进入配对模式。
3. 在电脑蓝牙列表中点击 **「小米蓝牙语音遥控器」** 完成配对。

### 2. 安装虚拟声卡 VB-Cable
1. 前往官网免费下载 Windows 版 [VB-Audio Virtual Cable](https://vb-audio.com/Cable/)（`VBCABLE_Driver_Pack`）。
2. **先完整解压**压缩包，右键 **`VBCABLE_Setup_x64.exe`** → **「以管理员身份运行」** → 点击 **Install Driver**。
3. 如安装后默认扬声器/麦克风被切到了 VB-Cable，运行 `VibeRemote.exe --restore-audio` 即可一键切回物理设备。

---

## 编译与日常使用

### 1. 编译
```bat
build.bat
```
直接调用系统自带 `csc.exe` 生成 `VibeRemote.exe` 和 `VibeWatcher.exe`（约 1 秒）。

### 2. 推荐日常用法：按需自动启停
- **开启**：双击 **`install-autostart.bat`**（把无界面 `VibeWatcher.exe` 放进当前用户开机启动目录，免管理员权限；开机时不启 `VibeRemote.exe`，仅在 AGY/Codex 运行且遥控器蓝牙已连接时自动拉起托盘）。
- **取消**：双击 **`uninstall-autostart.bat`**。

### 3. 手动启停与调试
- **`start-tray.vbs`**：手动后台托盘启动（无黑框）
- **`stop.bat`**：优雅停止 `VibeRemote.exe` 并确保恢复默认音频
- **`start.bat`**：前台控制台查看实时日志（支持 `--list-audio` / `--restore-audio` / `--debug-keys` / `--dump` / `--mic-only`）

---

## 项目结构

```text
├── src/
│   ├── Program.cs           # VibeRemote 入口、DPI 感知、语音状态机、单实例锁与优雅退出 IPC
│   ├── BleAtvvClient.cs     # BLE 连接、ATVV v1.0 握手、IMA ADPCM 解码、Declip/低通/AGC、自动重连
│   ├── AudioBridge.cs       # VB-Cable waveOut 实时推流、Windows 默认音频设备切换与恢复
│   ├── InputBridge.cs       # 低级键盘钩子（键盘录制、轮盘按键路由、Power->Backspace、定向 F5 拦截）
│   ├── RadialController.cs  # 多轮盘状态机（编辑模式、3 秒长按进度、单键/组合键持久化、空轮盘自动清理）
│   ├── RadialMenuOverlay.cs # HiDPI 实时磨砂液体玻璃（Liquid Glass）悬浮轮盘 HUD
│   ├── TrayIcon.cs          # 系统托盘状态图标、右键菜单与悬浮窗 UI 线程宿主
│   ├── Watcher.cs           # VibeWatcher 极轻无界面守望（双条件按需自动启停 VibeRemote）
│   └── Config.cs            # config.json 配置加载与格式化持久化保存
├── config.json              # 运行与轮盘配置（编辑模式修改后自动写回）
├── build.bat                # 一键编译 VibeRemote.exe + VibeWatcher.exe
├── install-autostart.bat    # 安装按需自动启停守望到开机启动并立即运行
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
