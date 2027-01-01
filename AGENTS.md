# BeautyGit 项目协作约定

在这个工作区修改 BeautyGit 时，使用中文向用户说明可见变化和验证结果。用户在当前任务中明确指定的交付方式优先。

## 代码更新后的默认流程

每次完成一批改动并在结束当前会话前，必须主动完成验证、自动提交到当前本地分支并将当前分支推送到远程，无需再次询问是否提交、推送、打包或安装，也不要把本次任务产生的改动以未提交或仅暂存状态遗留在工作区。仅阅读代码、回答问题或用户明确要求暂不提交/暂不推送时不执行对应流程。普通提交仅推送分支，不自动推送 `v*` 标签（用户明确要求发版或推送标签时才推送标签，避免误触发发版流水线）。

- 修改源码、嵌入资源或界面逻辑时，**每次**都通过 `scripts/Update-BeautyGit.ps1 -NoLaunch` 验证、构建、存档并自动提交，随后用本次验证存档自动生成新 MSI、直接安装/升级到系统并**启动安装后的版本**（**不要启动便携版** `artifacts/win-x64/BeautyGit.exe`），再将当前分支推送到远程。
- 仅修改文档、协作规则或非编译脚本（如 `AGENTS.md`、`README.md`）时，核对差异后直接在当前本地分支完成提交并推送到远程，不打包、不安装、不重启应用。

1. 开工时检查 `git status --short --branch`、工作区差异和已暂存内容。多人或多个任务可能同时修改同一个文件。保留已有改动，按路径或按修改块暂存本次工作，不使用全量暂存、重置或清理命令。
2. 先验证受影响的功能。界面修改要检查常规窗口和 1080 × 660 小窗口，覆盖鼠标点击、键盘操作和取消路径。测试使用独立的 `BEAUTYGIT_SETTINGS`、临时仓库和临时 Git 配置。涉及核心逻辑时运行 `dotnet run --project tests/BeautyGit.Tests -c Release`。
3. 检查 `git diff --cached` 和 `git diff --cached --check`。提交只包含本次相关的源码、资源、测试、脚本和文档。不要提交用户的设置、密钥、仓库数据、构建产物或无关设计稿。若已有无关暂存项，保留它们，使用独立的临时 Git 索引处理本次提交。
4. 用 PowerShell 7.2 或更高版本在项目根目录运行 `scripts/Update-BeautyGit.ps1` 并加上 `-NoLaunch`，传入简短的中文提交说明和逐一核对过的仓库相对路径。以下示例仅适用于恰好修改了这两个文件的情况。

   ```powershell
   ./scripts/Update-BeautyGit.ps1 -Message 'fix: 统一下拉框交互' -StagedFiles @('src/BeautyGit/Shared/Controls/Dropdowns.cs','src/BeautyGit/Styles/App.css') -NoLaunch
   ```

5. 脚本从暂存区构建 Release 并发布 Windows x64 单文件版，构建通过后自动执行本地提交并将单文件版存档到 `artifacts/BeautyGit-<版本>-<短哈希>-win-x64/BeautyGit.exe`（加上 `-NoLaunch` 后不启动便携版）。
6. 需要保留其他任务已经交付到本机的改动时，验证当前工作区后可加 `-PublishWorkspace` 发布集成版。这个选项仍单独编译暂存区，仍只提交经核对的内容。集成版会单独存档，并在交付时说明。
7. 按下文「自动发布 MSI 并安装到本机」流程生成新 MSI、安装/升级到系统并启动安装版。如果构建或提交失败，修复后再执行；旧窗口未响应时先检查是否有待处理的对话框，不强制结束进程；已提交后若仅打包或安装失败，使用该提交的发布存档重试，避免重复提交。
8. 将当前分支推送到远程（例如 `git push origin HEAD`；若因远程有新提交被拒绝，先安全同步后再推，不随意强推，也不顺带推送未确认的 `v*` 标签）。会话结束前，最后核对最新提交哈希、远程同步状态、工作区状态（确认本次相关改动均已提交且未遗留临时文件）以及安装版应用路径、版本与窗口响应，并在最终回复中告知用户。

## 自动发布 MSI 并安装到本机

每次涉及源码、嵌入资源或界面逻辑的改动完成后，自动执行以下步骤，无需再次询问：

1. 用本次验证通过的发布存档运行 `./scripts/Build-BeautyGitMsi.ps1 -BinaryPath '<本次存档中的 BeautyGit.exe 完整路径>'`，在 `artifacts/` 生成新 MSI。即使版本号相同也要重新打包，不为本机安装创建或推送标签。
2. 沿用用户选定的非 C 盘安装目录，依次检查 `HKLM\Software\BeautyGit` 和 `HKCU\Software\BeautyGit` 下的 `InstallFolder`。无有效记录时使用本机已选定的 `D:\BeautyGit`，不得自动回退到 C 盘。
3. 正常关闭仍在运行的旧安装版或便携版 BeautyGit 实例（其他项目、编辑器和后台测试进程保持原样）。使用 `msiexec.exe /i "<本次生成的 MSI 路径>" INSTALLFOLDER="<安装目录>" /passive /norestart /L*v ".work\BeautyGit-install.log"` 安装或升级（非管理员会话下 `/qn` 会因无法弹出 UAC 而返回 1603，`/passive` 可自动触发提权且无需人工点击向导），等待完成并检查退出码。
4. 比对安装目录与本次发布存档中 `BeautyGit.exe` 的 SHA-256，确认一致后**仅从安装目录启动**（`<安装目录>\BeautyGit.exe`），最终只保留一个安装版主窗口，**不启动便携版**。交付时说明 MSI 路径、实际安装目录、版本与窗口响应。安装或校验失败时检查安装日志并修复重试，仍受阻时明确说明原因，保留新 MSI。

## 目录与归类规则

桌面端 `src/BeautyGit`、核心库 `src/BeautyGit.Core`、回归测试 `tests/BeautyGit.Tests` 按主要职责使用同名的 `Features/<功能名>/`。例如编辑器界面、文档读写和对应测试分别放在三个工程的 `Features/Editor/`。优先沿用已有目录，新功能用英文 PascalCase 命名，按需建目录。

| 功能 | 目录 |
| --- | --- |
| 项目管理、标签页与会话 | `Projects`、`Tabs` |
| 工作区与提交、历史与提交图、差异与冲突、文件树与编辑器 | `Workspace`、`History`、`Diff`、`Editor` |
| 分支与标签、远程同步、工作树、子模块、储藏 | `Branches`、`Sync`、`Worktrees`、`Submodules`、`Stashes` |
| AI 提交与模板、偏好设置、软件更新、命令日志 | `AiCommit`、`Settings`、`Updates`、`CommandLog` |

- 桌面端的启动和主窗口放在 `App/`。共用控件、导航和显示逻辑分别放在 `Shared/Controls/`、`Shared/Navigation/`、`Shared/Presentation/`。
- 样式集中放在 `Styles/`，保持 `BeautyGit.<文件名>.css` 资源名。SVG 和许可放在 `Icons/`。界面自动化入口为 `Debug/DebugView.cs`，用例放在 `Debug/<功能名>/`，保留 `#if DEBUG`。
- 核心库的仓库基础操作和命令执行放在 `Git/`，跨功能共用的模型和工具放在 `Shared/`。资源管理器集成统一放在 `Explorer/`。对应测试沿用同名目录。
- 工程根目录只保留工程文件、入口和应用图标。目录分组不改变现有命名空间及 `MainPage`、`Repository` 等分部类。WiX 5 安装包工程保留在 `installer/`。

## 多语言与翻译约定

- 新增、修改或删除用户可见文案时，同一次改动同步维护 `src/BeautyGit.Core/Shared/Localization/Locales/` 的 `en.json`、`zh-Hans.json` 和 `zh-Hant.json`。英文为基准和兜底，三份资源文件使用相同的键集，按键排序，保存为 UTF-8。菜单、快捷键说明、占位符、无障碍标签、空状态、错误、通知、资源管理器集成和内置 AI 提示词都要覆盖。
- 通过 `Strings` 访问构建时生成的资源，生成器位于 `tools/BeautyGit.Localization/`。不手改生成文件，不在业务代码中硬编码可翻译的文案。优先复用语义一致的键，语境不同的同形词分别命名。以完整句子为翻译单位，保留参数编号、出现次数和格式（如 `{0:F1}`），按语序调整参数位置，核对换行和空格。双花括号内的模板变量保留原名和数量。
- 翻译应简洁自然，同一操作在菜单、弹窗和错误提示中使用相同的 Git 术语。繁体中文按实际语境校对用词，避免只做字形转换。保留产品名、命令、代码、路径、分支名、提交原文、用户输入及 Git 原始输出。逻辑判断、配置、缓存和协议使用稳定标识，不能依赖翻译后的文本。
- 界面语言统一使用 `UiLocale`。默认跟随系统，区分简繁中文，其他未支持语言回退到英文。切换或取消预览时同步刷新已有界面和缓存内容，避免静态缓存本地化字符串。保存后重启应恢复选择，切换语言不得改动仓库数据、Git 环境或用户草稿。
- AI 内置模板按稳定 ID 解析名称和正文，分别保留用户改过的字段。生成语言默认跟随界面，显式选择优先。旧配置迁移、切换语言、复制和重置模板都要验证。保留各模板的 `{{language}}`、`{{branch}}`、`{{files}}`、`{{diff}}` 等变量及安全指令，检查完整预览与生成请求的语言一致，禁止翻译用户自定义提示词或差异内容。
- 提交前确认构建没有 `BG001` 错误或 `BG002` 缺译警告。修改语言解析、格式化或模板逻辑时，补充对应回归测试并运行上文的 Release 测试。界面改动在独立配置下检查三种语言、跟随系统、保存、取消和重启，常规窗口与 1080 × 660 小窗口都需核对长文本换行、按钮和菜单是否完整可用。

## 开发约定

- 新的单选下拉优先复用桌面端的 `Shared/Controls/Dropdowns.cs`。列表与控件等宽，选项之间留 4 像素间距。点击外部或按 Esc 先收起列表，选中后再由所在表单决定何时保存。多选列表保留连续选择能力。
- 版本号统一以 `v*` Git 标签为准（`src/BeautyGit/BeautyGit.csproj` 不写死 `<Version>`），本地与 CI 脚本自动读取最近标签；发版时按需同步更新 `README.md`。临时构建和测试放在 `.work/`，发布存档和 MSI 安装包放在 `artifacts/`，需要生成或刷新 MSI 时运行 `scripts/Build-BeautyGitMsi.ps1`。
- C# 代码统一使用项目本地工具 CSharpier（`.csharpierrc.json`，行宽 180、4 空格缩进）和 `.editorconfig` 格式化，局部变量优先使用 `var`（`IDE0007`）；修改 `.cs` 文件后在提交前运行 `dotnet format style BeautyGit.slnx --diagnostics IDE0007 --severity info`（如有需要）及 `dotnet csharpier format <修改的文件>`（首次使用先执行 `dotnet tool restore`），可用 `dotnet csharpier check src tests` 校验。

<!-- postman-cli:installation:start -->
Postman CLI is installed on this device, and can be used for API Engineering work.
<!-- postman-cli:installation:end -->
