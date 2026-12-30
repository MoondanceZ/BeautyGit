# BeautyGit

基于 .NET 10 与 AwAUI 构建的 Windows 轻量级原生 Git 桌面客户端，直接调用本机 Git 读写仓库，支持 Native AOT 单文件运行。

## 主要特性

- **多仓库与项目分组**：支持文件夹扫描与拖拽导入、多标签页与固定标签、重启自动恢复标签与浏览位置、技术栈图标识别，以及单实例运行（重复启动自动激活已有窗口）。
- **提交历史与分支管理**：提供提交图、多提交对比、分支 / 远程 / 标签 / 工作树 / 子模块管理，支持合并、变基、交互式变基、挑选、回滚、重置与 Reflog 恢复。
- **工作区与差异对比**：支持行内、并排与完整文件视图，并排对比支持同步横向滚动与拖拽调节分栏宽度；支持按行/按块暂存、丢弃撤销、三栏冲突编辑器与储藏管理。
- **Git 同步与后台队列**：可按全局或单仓库配置拉取策略（仅快进 / 合并 / 变基）、推送冲突处理、自动储藏、定时获取与多仓库后台任务进度管理。
- **AI 提交说明**：内置提交模板并支持自定义变量，可接入 OpenAI 兼容接口、Codex CLI 或 agy，发送前自动检测敏感凭据文件。
- **外观与原生体验**：支持在「偏好设置 → 外观设置」中自定义主题色、界面/代码字体与字号、作者头像与审阅标记；支持自定义快捷键、资源管理器右键菜单，以及 Windows 11 标题栏双击最大化与贴靠布局。

## 安装与使用

### 运行要求

- Windows x64
- 本机已安装 Git（自动从 `PATH` 检测，也可在「偏好设置 → Git 配置」中手动指定 `git.exe`）

### 获取应用

前往 [GitHub Releases](https://github.com/MoondanceZ/BeautyGit/releases) 下载最新版本：

- **安装版（推荐）**：`BeautyGit-<版本>-win-x64.msi`，安装及升级时自动记住上次安装目录。
- **便携版**：`BeautyGit-<版本>-win-x64.zip`，解压后直接运行 `BeautyGit.exe`（已内嵌运行时，无需额外安装 .NET）。

### 常用快捷键

| 快捷键 | 功能 |
| --- | --- |
| `Ctrl+P` | 打开仓库搜索 |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | 按最近使用顺序切换仓库标签 |
| `Alt+1` / `Alt+2` / `Alt+3` | 切换提交历史 / 工作区 / 储藏（可在「偏好设置 → 快捷键」自定义） |
| `Ctrl+F` | 在差异或完整文件中查找代码 |
| `Ctrl+Shift+F` | 在提交详情中按文件名筛选变更 |
| `Ctrl+S` | 保存当前偏好设置 |
| `Ctrl+E` / `F5` / `Ctrl+W` | 打开仓库目录 / 刷新当前仓库 / 关闭标签页 |

## 构建、打包与发布

### 开发环境

以下命令在 Windows x64 上使用 **PowerShell 7.2 或更高版本**，从仓库根目录执行。如果已进入 `scripts` 目录，可直接运行 `.\Publish-LocalRelease.ps1` 等脚本。

- 构建和测试需要 .NET 10 SDK 与 Git。
- 发布 Native AOT 单文件版需要 Visual Studio 或 Build Tools 的「使用 C++ 的桌面开发」工作负载及 Windows SDK。
- 生成 MSI 需要 WiX 5 及 UI、Util 扩展。首次安装可使用与项目 CI 相同的版本。

```powershell
dotnet tool install -g wix --version 5.0.2
wix extension add -g WixToolset.UI.wixext/5.0.2
wix extension add -g WixToolset.Util.wixext/5.0.2
```

### 构建与测试

```powershell
dotnet build BeautyGit.slnx -c Release
dotnet run --project tests/BeautyGit.Tests -c Release
dotnet run --project src/BeautyGit
```

### 选择打包方式

**默认只按当前版本重新打包。** `-NewVersion` 用于新增本地版本，只有显式加上 `-PushTag` 才会向 `origin` 推送标签。

| 目的 | 在仓库根目录执行 | 对 Git 的影响 |
| --- | --- | --- |
| 按当前版本生成 MSI、ZIP 和校验文件 | `.\scripts\Publish-LocalRelease.ps1` | 不递增版本，不创建或推送标签 |
| 只生成 MSI | `.\scripts\Build-BeautyGitMsi.ps1` | 不创建或推送标签 |
| 预览下一个版本和输出路径 | `.\scripts\Publish-LocalRelease.ps1 -NewVersion -DryRun` | 不构建、不创建标签、不连接远程 |
| 用下一个版本号试打包 | `.\scripts\Publish-LocalRelease.ps1 -NewVersion -SkipTag` | 不创建或推送标签，下次仍可用该版本号 |
| 只在本地创建新版本 | `.\scripts\Publish-LocalRelease.ps1 -NewVersion` | 创建本地标签，不推送 |
| 推送已有版本 | `.\scripts\Publish-LocalRelease.ps1 -PushTag` | 只推送当前版本标签，不重新打包 |
| 打包并发布新版本 | `.\scripts\Publish-LocalRelease.ps1 -NewVersion -PushTag` | 创建并推送本次标签，触发 GitHub Actions |

这些打包命令均不会安装 MSI 或重启应用。产物默认保存在 `artifacts/`。编译日志中的 `.work/local-release-*/` 和 `.work/msi-*/` 是本次运行的临时目录，脚本退出时会尝试清理。

### 本地打包与正式发布

[Publish-LocalRelease.ps1](scripts/Publish-LocalRelease.ps1) 默认沿用当前提交历史中的最高版本标签，没有标签时使用 `0.0.0`。重复打包会更新 `artifacts/` 下的同名文件。用 `-Version` 可以指定本次打包版本，单独使用时仍只在本地打包。

```powershell
# 日常打包，沿用当前版本
.\scripts\Publish-LocalRelease.ps1

# 指定版本，仅在本地打包，不打开资源管理器、不等待按回车
.\scripts\Publish-LocalRelease.ps1 -Version 0.21.0 -NoExplorer -NoPause
```

加上 `-NewVersion` 后，脚本按本地最高版本标签递增版本，例如 `v0.20.6` → `v0.20.7`。没有版本标签时从 `0.1.0` 开始。打包成功后才创建本地标签。多台机器协作时，可先执行 `git fetch origin --tags` 同步标签。

**创建标签前请先提交要发布的改动。** 本地打包读取工作区文件，新标签指向脚本启动时的 `HEAD` 提交。GitHub 按标签重新构建，未提交的改动不会进入 GitHub Release。

可以先创建本地版本，验证安装包后再单独推送。单独使用 `-PushTag` 默认选择当前提交历史中的最高版本标签。要推送某个特定的已有标签，加上 `-Version` 即可。

```powershell
# 递增版本、打包并创建本地标签，不推送
.\scripts\Publish-LocalRelease.ps1 -NewVersion

# 只预览将推送的标签及其目标提交
.\scripts\Publish-LocalRelease.ps1 -PushTag -DryRun
```

确认后推送已有标签，例如 `v0.20.7`。此操作需要对 `origin` 有标签推送权限。

```powershell
.\scripts\Publish-LocalRelease.ps1 -PushTag -Version 0.20.7
```

如果希望一次完成打包、创建标签和推送，运行 `.\scripts\Publish-LocalRelease.ps1 -NewVersion -PushTag`。还可追加 `-Version 0.21.0` 指定版本，支持小写 `v` 前缀和 `0.21.0-rc.1` 等预发布版本。

本地完整打包生成 `BeautyGit-<版本>-win-x64.msi`、`BeautyGit-<版本>-win-x64.zip` 和 `BeautyGit-<版本>-SHA256SUMS.txt`。脚本只推送选中的标签，分支和其他标签保持不变。远程收到新标签后，[Release MSI 工作流](.github/workflows/release-msi.yml) 会运行测试、重新构建并发布附件。可在 [GitHub Actions](https://github.com/MoondanceZ/BeautyGit/actions/workflows/release-msi.yml) 查看进度。

- **标签已存在**时，脚本不会覆盖它。只需重新打包时，去掉 `-NewVersion` 和 `-PushTag`。
- **推送失败**时，安装包和本地标签会保留。解决网络或权限问题后，使用 `-PushTag -Version <版本号>` 单独重试。再次运行 `-NewVersion` 会计算下一个版本。
- `-SkipTag` 会跳过标签操作，不能和 `-PushTag` 同时使用。`-DryRun` 可用于预览任一模式，不执行构建、创建标签或推送。

### 只生成 MSI

[Build-BeautyGitMsi.ps1](scripts/Build-BeautyGitMsi.ps1) 默认按当前提交历史中的最高版本标签重新编译并打包，没有标签时使用 `0.0.0`。以下三种方式任选其一。

```powershell
# 从源码构建，输出到 artifacts/BeautyGit-<版本>-win-x64.msi
.\scripts\Build-BeautyGitMsi.ps1

# 复用 artifacts/win-x64/BeautyGit.exe，跳过编译
.\scripts\Build-BeautyGitMsi.ps1 -SkipPublish

# 指定已有 EXE，读取其版本并自定义输出路径
$exe = Get-Item '.\artifacts\win-x64\BeautyGit.exe'
.\scripts\Build-BeautyGitMsi.ps1 -BinaryPath $exe.FullName -Version $exe.VersionInfo.ProductVersion -OutputPath '.\artifacts\BeautyGit-test.msi'
```

复用 EXE 时，`-Version` 只设置安装包版本。请确保它与所选 EXE 的版本一致。

### 开发更新与发布说明

[Update-BeautyGit.ps1](scripts/Update-BeautyGit.ps1) 用于本地开发。它核对暂存文件，从暂存区构建，成功后**自动提交并重启便携版** `artifacts/win-x64/BeautyGit.exe`。脚本本身不推送分支、不创建标签，也不安装 MSI。

```powershell
# 仅当暂存区恰好包含下列两个文件时使用此示例
git diff --cached --name-only
.\scripts\Update-BeautyGit.ps1 -Message 'fix: 统一下拉框交互' -StagedFiles @('src/BeautyGit/Dropdowns.cs', 'src/BeautyGit/App.css')
```

需要在本机验证包含未提交改动的集成版时，可加 `-PublishWorkspace`。脚本仍单独编译并提交暂存内容，运行的程序则来自整个工作区。

[New-ReleaseNotes.ps1](scripts/New-ReleaseNotes.ps1) 根据提交历史生成 Markdown 发布说明。省略 `-OutputPath` 时直接显示在终端，`-TargetRef` 默认使用 `HEAD`。该脚本不会创建标签或发布到 GitHub。

```powershell
.\scripts\New-ReleaseNotes.ps1 -Tag v0.21.0 -TargetRef HEAD -OutputPath '.\artifacts\release-notes.md'
```

### 目录结构

- `src/BeautyGit`：桌面界面、样式与内置 SVG 资源
- `src/BeautyGit.Core`：Git 操作、提交图、技术栈识别、三方合并与 AI 提交说明核心逻辑
- `tests/BeautyGit.Tests`：自动化回归测试（基于临时仓库与离线 mock）
- `installer/`：WiX 5 MSI 安装包定义与中文界面文案

## 配置与数据目录

- 设置文件默认位于 `%LOCALAPPDATA%\BeautyGit\settings.json`，可通过环境变量 `BEAUTYGIT_SETTINGS` 指定独立路径。
- 提交说明草稿保存在配置文件旁的 `settings.json.drafts`，头像缓存保存在 `avatars` 目录。

## 致谢与许可

- 界面框架：AwAUI 0.3.32 与 AwAUI.Icons.Lucide
- 仓库技术栈图标部分来自 [Devicon 2.18.0](https://github.com/devicons/devicon/tree/v2.18.0)，详见[图标许可清单](src/BeautyGit/Icons/Devicon-LICENSE.txt)
- 作者头像来源与默认样式设计参考了 [Git Extensions](https://git-extensions-documentation.readthedocs.io/en/main/settings.html#author-images)
