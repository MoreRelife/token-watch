# TokenWatch — Windows AI 额度桌面助手（Codex / Gemini 双核自适应）

轻量级 Windows 原生 WPF 桌面小工具，实时监控本机 **GPT / Codex** 与 **Gemini / Antigravity** 剩余额度、重置倒计时与每日工作窗预算分配。

> **本仓库仅包含纯源码（~220 KB），不含任何预编译产物或二进制包。**  
> 下载后可直接使用本机 `.NET 9 SDK` 或交给任意 AI 编程助手（Codex / Claude Code / Cursor / Antigravity）按下方指引一键编译打包。

---

## 核心特性

- **单核 / 双核自动适配**：仅使用 Codex 时自动进入 GPT 单核纯净模式；同时安装 `agy` CLI 时自动开启双核模式（可在设置中手动切换 `自动 / 仅 GPT / 双核`）。
- **单环 / 双环按窗口自适应**：仅含 7 天周额度（如 `ProLite`）显示单环；含 7 天 + 5h 短窗（如 `Pro / Plus / Gemini`）显示双同心环并自动标注模型档位。
- **零外部依赖、零网络直连、零 Token 消耗**：
  - 0 外部 NuGet 包（`NuGet.Config` 清空源，完全离线编译）。
  - 仅静默调用本机已登录的官方原生 CLI（`codex.exe app-server` / `agy.exe usage --json`），离线时自动降级读取 `~/.codex/sessions` 日志；不访问凭据文件，不上传任何数据。
- **桌面体验**：Apple 风格极简界面、8 天每日预算排班、周六上班/半天/休息快切、置顶暗色悬浮胶囊、系统托盘常驻与开机自启。

---

## 给 AI 助手的一键打包指引（推荐）

如果你把本仓库交给 AI 编程助手帮你构建，直接告诉它：

> 「请阅读当前目录的 `README.md`，帮我编译打包 TokenWatch 到 `D:\Apps\TokenWatch`（或任意固定目录）并启动。」

### AI / 开发者构建规范

1. **环境要求**
   - Windows 10/11 (x64)
   - 已安装 [.NET 9.0 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)（运行时需 `.NET 9 Desktop Runtime`）
   - 无需联网拉取任何 NuGet 依赖（项目已配置 `NuGet.Config` 零外部包）

2. **方式一：编译轻量运行版（推荐，产物 ~165 KB，需本机装有 .NET 9 Desktop Runtime）**
   ```powershell
   dotnet publish src/TokenWatch/TokenWatch.csproj -c Release -r win-x64 --no-self-contained -o publish
   ```
   编译完成后，将 `publish\` 目录下的 4 个核心文件复制到任意固定目录（例如 `D:\Apps\TokenWatch\`）双击 `TokenWatch.exe` 即可：
   - `TokenWatch.exe`
   - `TokenWatch.dll`
   - `TokenWatch.deps.json`
   - `TokenWatch.runtimeconfig.json`

3. **方式二：一键脚本打包（输出 `publish/` 与 `dist/TokenWatch-v3.2.0-Win64-Lite.zip`）**
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Build-Release.ps1 -Version "3.2.0"
   ```

4. **方式三：打包免环境单文件版（目标机未装 .NET 9 Desktop Runtime 时）**
   > 注意：由于 `NuGet.Config` 默认清空了外部源以保证离线零依赖，如需打自包含单文件版，请临时指定官方 NuGet 源拉取微软官方 WindowsDesktop 运行时包：
   ```powershell
   dotnet publish src/TokenWatch/TokenWatch.csproj -c Release -r win-x64 --self-contained true `
     -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
     --source https://api.nuget.org/v3/index.json -o publish-portable
   ```

5. **本地配置说明**
   - 所有用户配置与历史缓存均保存在 `%LOCALAPPDATA%\CodexTokenWatch\`。
   - 升级替换程序时，先退出托盘中的旧进程，仅覆盖上述 4 个运行时文件，**不要删除 `%LOCALAPPDATA%\CodexTokenWatch\`**。

---

## 目录结构

```text
├── src/TokenWatch/          # 完整 .NET 9 WPF 源码（Core / UI / App）
├── scripts/Build-Release.ps1 # 一键 Release 编译与打包脚本
├── Directory.Build.props    # 统一编译属性
├── NuGet.Config             # 清空外部源（零 NuGet 依赖）
└── README.md
```
