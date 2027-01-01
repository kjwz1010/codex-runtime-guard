# Codex Runtime Guard

Windows x64 上的 Codex 运行时降级拦截工具。切换 ChatGPT 账号后，如果客户端请求下载低于本机版本的运行时，工具会拦截这次下载，并在活动日志中显示本地版本和请求版本。

[下载 Windows x64 安装包](https://github.com/kjwz1010/codex-runtime-guard/releases/latest/download/CodexRuntimeGuard_Setup.exe) · [版本说明](https://github.com/kjwz1010/codex-runtime-guard/releases) · [反馈问题](https://github.com/kjwz1010/codex-runtime-guard/issues)

这是独立的第三方工具，与 OpenAI 无隶属关系。它不能保证不同账号都能使用同一版本的运行时。

## 安装与启用

升级时请保留原安装位置。自 v2.0.3 起，安装程序会等待代理退出，并复用 SHA-256 相同的 WinDivert 驱动文件。需要替换的驱动仍被占用时，程序会检查驱动来源和其他使用者，无法安全替换时会在覆盖文件前提示。

1. 在运行 ChatGPT 的 Windows 账号下打开 `CodexRuntimeGuard_Setup.exe`。选择可写的空目录，按需勾选桌面快捷方式、登录自启和启动时最小化。安装包自带 Python 和代理依赖，支持离线安装。
2. 打开「Codex Runtime Guard」，确认主页显示本地运行时版本。首次安装默认未启用拦截。若检测到旧脚本版的受信任证书，程序会先询问是否停止旧代理并撤销旧证书信任。
3. 点击「启用拦截」，阅读证书提示并核对指纹。Windows 可能要求确认根证书信任或驱动加载。若不接受，请取消启用。
4. 出现运行时下载请求后，查看「最近捕获」和「活动日志」。代理已就绪只说明引擎已启动，实际捕获结果以日志为准。

> **证书信任范围**
>
> 程序通过本地代理检查 HTTPS 下载，使用本机生成的根证书。当前 Windows 用户对该证书的信任范围不限于过滤域名。请勿上传或分享 `certs` 目录、私钥或整个用户数据目录。

## 哪些请求会被拦截

过滤对象是 `ChatGPT.exe` 向 `persistent.oaistatic.com:443` 发起的 HTTPS GET 请求。只对符合已知命名规则的 Windows x64 运行时压缩包比较版本。

| 下载请求 | 处理方式 |
| --- | --- |
| 请求版本低于本地版本 | 返回 HTTP 403，记录拦截并按设置通知 |
| 请求版本与本地相同或更高 | 放行 |
| 本地版本未知、平台不匹配或关键文件缺失 | 放行 |
| 下载地址或包名无法识别 | 放行 |

程序读取 `%USERPROFILE%\.cache\codex-runtimes\codex-primary-runtime\runtime.json`，核对平台、架构以及 Node.js、Python 和插件目录是否存在。它不会替换本地运行时文件。客户端可能重试被拦截的请求，其他代理或 TUN 网络工具也可能影响捕获。

## 日常使用与卸载

- 默认关闭窗口后保留托盘图标。双击图标重新打开主界面。可在设置中修改主题、自启、通知间隔和日志保留时间。
- 选择「停止拦截」或托盘中的「退出并撤销证书」会停止代理并尝试撤销证书信任。若网络、插件或更新异常，先停止拦截，再重启 ChatGPT。
- 活动日志默认保留 30 天，累计拦截数只统计保留期内的记录。通过「活动日志 → 打开日志目录」查看文件。默认数据目录为 `%LOCALAPPDATA%\CodexRuntimeGuard`，无法创建时会尝试安装目录下的 `UserData`。
- 请使用原安装账号通过 Windows「已安装的应用」卸载。若提示撤销证书失败，请保留程序文件，核对设置中的证书指纹后再处理。
- 2.0.2 卸载时会等待代理和重定向程序退出。若驱动仍被占用，程序会核对 WinDivert 服务路径并检查可见的其他使用者。仅在路径指向本次安装且未发现其他使用者时，才尝试正常停止驱动，Windows 可能要求管理员确认。
- 若代理或驱动文件仍被占用，卸载程序会保留安装文件，尝试安排当前账户下次登录时重试一次。请按提示重启。若重试仍未成功，请关闭其他使用 WinDivert 的程序后重新卸载。重新安装会取消待执行的重试。
- 启用拦截时，程序会在当前用户的注册表中另存根证书指纹。卸载会核对配置、备份指纹和本地 CA 证书，发现冲突时会停止清理。请保留证书文件以便核对。卸载不会清除 Windows 的使用历史。
- 自 v2.0.3 起，卸载程序退出后会通过 Windows PowerShell 核对并删除本次卸载的两个临时文件及其空目录。如果系统策略阻止清理，后续兼容的 Inno Setup 卸载器仍可按自身机制回收。

## 从源码构建

主程序使用 C# 和 WPF，后台引擎使用 Python 和 mitmproxy，安装向导使用 Inno Setup。构建环境为 Windows x64、.NET Framework 4.8、x64 .NET SDK 9.0.321、PowerShell 7 和 Inno Setup 7.1.1（含简体中文语言包）。

只修改桌面界面时，在仓库根目录运行以下命令即可编译主程序。运行完整功能还需要下方的离线依赖。

```powershell
.\build.ps1 -CompileOnly
```

构建完整安装包时，可复用 [v2.0.1](https://github.com/kjwz1010/codex-runtime-guard/releases/tag/v2.0.1) 安装目录中的 `runtime`。只复制该文件夹，不要复制个人配置或证书。以下示例使用默认安装位置。

```powershell
$installedRuntime = Join-Path $env:LOCALAPPDATA 'Programs\CodexRuntimeGuard\runtime'
Copy-Item -LiteralPath $installedRuntime -Destination .\payload\runtime -Recurse
.\build.ps1 -Iscc 'C:\Program Files\Inno Setup 7\ISCC.exe'
```

按实际路径指定 `ISCC.exe`。已有 `payload\runtime` 时跳过复制。构建脚本会在 `out\runtime` 准备依赖副本，移除未用的第三方证书链和私钥，检查常见私钥文件及 PEM 数据，再生成 `out\CodexRuntimeGuard_Setup.exe`。

| 文件 | 用途 |
| --- | --- |
| [App.cs](App.cs)、[Main.xaml](Main.xaml) | 主窗口、托盘、配置和证书管理 |
| [guard.py](payload/engine/guard.py) | 下载请求匹配、版本比较和日志 |
| [launcher.py](payload/engine/launcher.py) | 依赖检查和代理启动 |
| [UninstallSupport.cs](UninstallSupport.cs)、[CleanupUninstaller.ps1](CleanupUninstaller.ps1) | 检查驱动占用、清理卸载临时文件 |
| [build.ps1](build.ps1)、[prepare_runtime.py](prepare_runtime.py)、[setup.iss](setup.iss) | 编译、依赖整理、安装与卸载 |
| [requirements.txt](requirements.txt)、[THIRD_PARTY.md](THIRD_PARTY.md) | Python 包版本和第三方组件来源 |

仓库不包含编译器或预编译运行环境。`requirements.txt` 只列出 Python 包，不能单独替代包含 Python 解释器和 Windows 组件的完整运行环境。
