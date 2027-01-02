# BeautyGit

**简体中文** · [繁體中文](./README.zh-Hant.md) · [English](./README.en.md)

基于 .NET 10 与 AwAUI 构建的 Windows 轻量级原生 Git 桌面客户端，直接调用本机 Git 读写仓库，支持 Native AOT 单文件运行。

![BeautyGit 简体中文界面，展示测试仓库的提交图、分支、文件变更和项目分组](./docs/images/beautygit-zh-Hans.png)

## 主要特性

- **多仓库与项目分组**：支持文件夹扫描与拖拽导入、多标签页与固定标签、重启自动恢复标签与浏览位置、技术栈图标识别，以及单实例运行（重复启动自动激活已有窗口）。
- **提交历史与分支管理**：提供提交图、多提交对比、分支 / 远程 / 标签 / 工作树 / 子模块管理，支持合并、变基、交互式变基、挑选、回滚、重置与 Reflog 恢复。
- **工作区与差异对比**：支持行内、并排与完整文件视图，并排对比支持同步横向滚动与拖拽调节分栏宽度；支持按行/按块暂存、丢弃撤销、三栏冲突编辑器与储藏管理。
- **Git 同步与后台队列**：点击「拉取」或按 `Ctrl+Alt+L` 直接从上游拉取。右键点击「拉取」可临时更改来源和方式，未设置上游时会提示选择。在「设置 → Git 同步」管理全局和单仓库拉取方式、自动储藏、推送冲突处理及定时获取。获取、拉取和推送时，对应按钮显示进度，切换仓库后进度显示在后台标签上。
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

BeautyGit 默认在启动后检查 GitHub 正式版，之后每小时检查一次。可在「偏好设置 → 关于软件」关闭自动检查或手动检查更新。

发现新版时，点击右上角的「有更新」可查看更新内容或下载对应的安装包、便携包。「稍后提醒」会隐藏该版本的提示 24 小时，期间如发现更高版本会重新提示。关闭卡片后仍可从标题栏和底部状态栏查看下载进度。SHA-256 校验通过后，点击「重启并更新」完成升级。安装版沿用原安装目录，Windows 可能会请求管理员权限。

### 界面语言与 AI 提交语言

BeautyGit 默认跟随系统语言，支持简体中文、繁体中文和英语。系统使用其他语言时，界面默认显示英语。可在「偏好设置 → 外观设置 → 界面语言」中手动切换。

AI 提交说明默认跟随界面语言，也可在「偏好设置 → AI 提交 → 生成语言」中单独指定。

选择「规范提交」「单行摘要」或「详细说明」后，提示词下方会显示对应的提交示例。自定义模板或修改内置提示词后，这里会显示通用示例。如果选择上述三种语言以外的生成语言，示例会用英语显示，AI 仍按你指定的语言撰写提交说明。

### 常用快捷键

| 快捷键 | 功能 |
| --- | --- |
| `Ctrl+P` | 打开仓库搜索 |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | 按顶部标签排列顺序向右 / 向左循环切换仓库 |
| `Alt+1` / `Alt+2` / `Alt+3` | 切换提交历史 / 工作区 / 储藏（可在「偏好设置 → 快捷键」自定义） |
| `Ctrl+F` | 在差异或完整文件中查找代码 |
| `Alt+4` | 打开文件树 |
| `Ctrl+Shift+F` / `Ctrl+Shift+H` | 在文件树中搜索 / 替换当前仓库的文件内容 |
| `Ctrl+F` / `Ctrl+H` | 在编辑器内查找 / 替换当前文件内容 |
| `Ctrl+G` | 在编辑器、文件变更或文件树预览中输入行号，Enter 跳转，Esc 取消。差异按新文件行号定位，已删除文件按删除前行号定位，超出差异块时打开完整文件 |
| `Ctrl+S` | 保存当前偏好设置 |
| `Ctrl+E` / `F5` / `Ctrl+W` | 打开仓库目录 / 刷新当前仓库 / 关闭标签页 |

## 构建、打包与发布

在仓库根目录使用 PowerShell 7.2+、.NET 10 SDK 和 Git。Windows 构建还需 MSVC x64 和 Windows SDK，用于编译资源管理器右键菜单组件。打包还需 WiX 5（UI、Util 扩展）。

```powershell
dotnet build BeautyGit.slnx -c Release
dotnet run --project tests/BeautyGit.Tests -c Release
dotnet run --project src/BeautyGit
```

```powershell
# 一键本地发布新版本（自动递增版本号，创建本地 v* 标签并打开输出目录，不推送）
.\scripts\Publish-LocalRelease.ps1 -NewVersion
```

| 操作 | 命令 |
| --- | --- |
| 按当前版本打包 | `.\scripts\Publish-LocalRelease.ps1` |
| 仅生成 MSI | `.\scripts\Build-BeautyGitMsi.ps1` |
| 预览下一版本，不打包 | `.\scripts\Publish-LocalRelease.ps1 -NewVersion -DryRun` |
| 指定版本号打包 | `.\scripts\Publish-LocalRelease.ps1 -Version 0.21.0` |
| 仅推送已有版本标签 | `.\scripts\Publish-LocalRelease.ps1 -PushTag` |
| 打包新版本并推送标签 | `.\scripts\Publish-LocalRelease.ps1 -NewVersion -PushTag` |

MSI、便携版 ZIP 和 SHA256 校验文件保存在 `artifacts/`。给 `Publish-LocalRelease.ps1` 加 `-NoExplorer` 可跳过打开目录，加 `-NoPause` 可跳过回车等待。

**只有加上 `-PushTag` 才会推送标签**，新标签会触发 GitHub Actions 发布流程。

### 目录结构

桌面端、核心库和测试按功能使用同名目录，例如 `Features/Editor/` 和 `Features/History/`。

- `src/BeautyGit/` 包含桌面界面、公共控件、样式（`Styles/`）和界面自动化测试（`Debug/`）
- `src/BeautyGit.Core/` 包含 Git 基础操作（`Git/`）和各功能的核心逻辑
- `tests/BeautyGit.Tests/` 包含基于临时仓库和离线数据的回归测试
- `installer/` 包含 WiX 5 MSI 安装包定义与中文界面文案

## 配置与数据目录

- 在「偏好设置 → Git 配置」中可开启资源管理器右键菜单。「使用 BeautyGit 打开」在 Git 仓库和工作树目录内（含子目录）显示，「使用 BeautyGit 克隆」也可在普通文件夹使用。
- 在「偏好设置 → Git 配置 → 工作树默认目录」中可填写相对路径或绝对路径。默认目录为主仓库根目录下的 `.worktrees`。例如，分支 `feature/login` 默认检出到 `.worktrees/feature-login`。更改设置不会移动已有工作树。
- BeautyGit 会将仓库内新建的工作树子目录加入本地忽略规则（`.git/info/exclude`），保留同级文件的可见性，不修改项目的 `.gitignore`。
- 设置文件默认位于 `%LOCALAPPDATA%\BeautyGit\settings.json`，可通过环境变量 `BEAUTYGIT_SETTINGS` 指定独立路径。
- 提交说明草稿保存在配置文件旁的 `settings.json.drafts`，头像缓存保存在 `avatars` 目录。

## 致谢与许可

- 界面框架：AwAUI 0.3.32 与 AwAUI.Icons.Lucide
- 仓库技术栈图标部分来自 [Devicon 2.18.0](https://github.com/devicons/devicon/tree/v2.18.0)，详见[图标许可清单](src/BeautyGit/Icons/Devicon-LICENSE.txt)
- 作者头像来源与默认样式设计参考了 [Git Extensions](https://git-extensions-documentation.readthedocs.io/en/main/settings.html#author-images)
