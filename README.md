# citrix-sync-clipboard

面向 **Windows 宿主机 → Citrix 云桌面** 的超轻原生单文件剪贴板同步工具（单向：宿主机写入、云桌面只读）。

针对企业 Citrix 环境常见策略（原生剪贴板禁用、`\\Client\C$` 映射盘对云桌面只读、网络隔离、MCS 镜像更新重置），采用 **C# + 系统自带 .NET Framework 4.8** 零外部依赖构建，编译产物仅约 **43 KB**，免安装双击即用。

## 核心特性

- **纯文本 + 截图（图片）同步**：支持 UTF-8 文本与 PNG 截图（保留透明通道与标准位图格式），原生检测 `CF_HDROP` 自动跳过文件复制。
- **零轮询采集 + 超轻接收**：
  - 宿主机发送端使用 Win32 `AddClipboardFormatListener` 事件驱动监听剪贴板（0 轮询、0 外部子进程），本地原子替换写入带 `CRC32` 校验的二进制信封文件（`.cscb`），杜绝读写撕裂。
  - 云桌面接收端采用轻量 `stat`（`mtime + size`）轮询（默认 `200ms`，映射盘单次仅 ~2ms），仅在内容真正变化时读取并校验回写剪贴板。
- **原生桌面 UI + 系统托盘常驻**：
  - 顶部醒目**同步总开关**（开启/暂停），复制文本或截图即自动同步。
  - **开机自动启动**开关（写入当前用户 `HKCU\...\Run`，带 `--hidden` 静默驻留托盘并自动运行，无需管理员权限）。
  - 关闭窗口自动最小化到托盘（受限环境自动改为直接退出）；全量运行日志采用原生虚拟滚动并按级别着色显示；单实例互斥，再次启动自动唤醒已有窗口。
- **真·单文件零配置分发**：配置文件 `config.ini` 与同步文件 `clipboard.cscb` 统一保存在 Windows 官方 `AppData\LocalLow\citrix-sync-clipboard\` 目录（兼容受限低完整性环境、不弄脏桌面、不限制 `.exe` 放置位置）。发给他人只需发送单个 `CitrixSyncClipboard.exe`，两端放入任意本地目录双击即自动识别角色并自动对齐同步路径。

## 快速使用

### 1. 编译（宿主机）

系统自带 `.NET Framework 4.x` 编译器（`csc.exe`），无需安装 Node.js、Visual Studio 或任何 SDK，直接双击或运行：

```bat
build.bat
```

将在 `dist\CitrixSyncClipboard.exe` 生成单个绿色可执行文件。

### 2. 使用与分发（只需单个 `.exe`）

发给同事或自用时，只需要分发 `dist\CitrixSyncClipboard.exe` 这 **1 个文件**：

1. **发送端（本地电脑）**：将 `CitrixSyncClipboard.exe` 放到任意位置（桌面、下载、任意文件夹均可）直接双击运行
   - 自动识别为「发送端」，配置与同步文件自动保存在 `%USERPROFILE%\AppData\LocalLow\citrix-sync-clipboard\`，不在程序旁边产生多余文件。
   - 首次运行会自动尝试开启开机自启；若宿主机安全软件限制修改注册表或显示托盘，日志会明确提示（后台运行点最小化，手动自启可将快捷方式放入 `shell:startup`）。
2. **接收端（云桌面）**：将 `CitrixSyncClipboard.exe` 放到云桌面本地任意位置（如桌面，无论何种方式传入均可；若从 `\\Client\C$` 映射盘获取，需先复制到本地再打开）双击运行
   - 自动识别为「接收端」，自动扫描宿主机 `\\Client\C$\Users\*\AppData\LocalLow\citrix-sync-clipboard\clipboard.cscb` 并直接开始监听同步。
   - 首次启动自动开启开机自启并支持最小化到系统托盘。

## 命令行参数

- `--hidden`：启动时隐藏主窗口，静默驻留系统托盘（开机自启默认使用）。
- `--mode host` / `--mode citrix`：指定初始运行角色。
- `--self-test`：运行内置端到端协议自检（文本/PNG 编解码、原子替换、截断与 CRC32 校验、路径映射），退出码 `0` 表示全部通过。

## 项目结构

- [src/SyncProtocol.cs](src/SyncProtocol.cs)：`.cscb` 二进制信封协议（24 字节头 + CRC32）、`config.ini` 持久化、环境自动识别与开机自启注册表封装
- [src/SyncEngine.cs](src/SyncEngine.cs)：Win32 剪贴板监听、PNG/文本读写、本地原子写入与云桌面 `stat` 轮询引擎
- [src/MainForm.cs](src/MainForm.cs)：原生 WinForms 界面与系统托盘交互
- [src/Program.cs](src/Program.cs)：入口、单实例唤醒（`EventWaitHandle`）与 `--self-test` 自检
- [build.bat](build.bat)：调用系统自带 `csc.exe` 一键编译
