# BeautyGit

[简体中文](./README.md) · [繁體中文](./README.zh-Hant.md) · **English**

BeautyGit is a lightweight native Git client for Windows, built with .NET 10 and AwAUI. It uses your local Git installation to read and update repositories. Native AOT lets it run as a single executable.

![BeautyGit in English showing the commit graph, branches, changed files, and project groups in a demo workspace](./docs/images/beautygit-en.png)

## Features

- **Organize repositories into projects.** Scan a folder or drag it into BeautyGit to import repositories. Pin tabs, identify projects by their technology icons, and pick up where you left off after a restart. Launching BeautyGit again brings the existing window to the front.
- **Explore history and manage branches.** Browse the commit graph, compare commits, and manage branches, remotes, tags, worktrees, and submodules. Merge, rebase, run an interactive rebase, cherry-pick, revert, reset, or recover commits from the reflog.
- **Review changes in the workspace.** Switch between inline, side-by-side, and full-file views. Drag the divider to resize the panes and scroll horizontally in sync. Stage lines or hunks, undo a discard, resolve conflicts in a three-pane editor, and manage stashes.
- **Sync repositories in the background.** Set a default pull strategy (fast-forward only, merge, or rebase) and override it per repository. Choose how to handle rejected pushes, enable automatic stashing, and schedule fetches. Track progress across repositories in the background queue.
- **Draft commit messages with AI.** Use a built-in template or customize a prompt with variables. Connect an OpenAI-compatible API, Codex CLI, or agy. BeautyGit checks for files that may contain credentials before sending changes.
- **Customize the Windows interface.** Under **Preferences → Appearance**, choose an accent color, fonts and sizes for the interface and code, author avatars, and review marks. Customize shortcuts and the File Explorer context menu. On Windows 11, double-click the title bar to maximize the window or use Snap Layouts.

## Installation and usage

### Requirements

- Windows x64
- Git installed locally. BeautyGit looks for Git on `PATH`. You can also select `git.exe` under **Preferences → Git settings**.

### Download and update

Get the latest version from [GitHub Releases](https://github.com/MoondanceZ/BeautyGit/releases).

- **Installer (recommended)** — Run `BeautyGit-<version>-win-x64.msi`. Upgrades reuse your previous installation folder.
- **Portable** — Extract `BeautyGit-<version>-win-x64.zip` and run `BeautyGit.exe`. The executable includes the runtime, so you don't need to install .NET separately.

BeautyGit checks GitHub for stable releases at startup and once an hour after that. Under **Preferences → About**, you can turn off automatic checks or check for updates manually.

When a new version is available, select **Update available** in the upper-right corner to read the release notes or download the installer or portable package. **Remind later** hides the notification for that version for 24 hours. A newer release will trigger a new notification.

You can close the update panel and follow the download in the title bar or status bar. Once BeautyGit verifies the SHA-256 checksum, select **Restart and update**. The installer keeps the current installation folder. Windows may ask for administrator permission.

### Interface and AI commit languages

BeautyGit follows your system language by default. It supports Simplified Chinese, Traditional Chinese, and English, and falls back to English for other system languages. To choose a language manually, go to **Preferences → Appearance → Language**.

AI commit messages follow the interface language by default. To choose a different language, go to **Preferences → AI commit → Output language**.

Select **Conventional Commits**, **Single line**, or **Detailed message** to see an example below the prompt. Custom templates and edited prompts show a generic example. If you choose an output language other than the three listed above, the example appears in English and the AI still uses your chosen language.

### Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| `Ctrl+P` | Open repository search |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | Cycle through repository tabs to the right or left in tab order |
| `Alt+1` / `Alt+2` / `Alt+3` | Open History, Workspace, or Stash. Customize these bindings under **Preferences → Shortcuts**. |
| `Ctrl+F` | Find code in a diff or a full file |
| `Alt+4` | Open the file tree |
| `Ctrl+Shift+F` / `Ctrl+Shift+H` | Search or replace text across the current repository from the file tree |
| `Ctrl+F` / `Ctrl+H` | Find or replace text in the current editor file |
| `Ctrl+G` | Go to a line in the editor, Changes view, or file tree preview. Enter a line number and press Enter to jump or Esc to cancel. Diffs use the new file's line numbers, or the original numbers for deleted files. Jumping outside a diff hunk opens the full file. |
| `Ctrl+S` | Save preferences |
| `Ctrl+E` / `F5` / `Ctrl+W` | Open the repository folder, refresh the current repository, or close the tab |

## Build, package, and release

Run the commands from the repository root with PowerShell 7.2+, the .NET 10 SDK, and Git. Windows builds also require MSVC x64 and the Windows SDK to compile the File Explorer context menu component. Packaging requires WiX 5 with the UI and Util extensions.

```powershell
dotnet build BeautyGit.slnx -c Release
dotnet run --project tests/BeautyGit.Tests -c Release
dotnet run --project src/BeautyGit
```

```powershell
# Bump the version, build packages, create a local v* tag, and open the output folder without pushing.
.\scripts\Publish-LocalRelease.ps1 -NewVersion
```

| Task | Command |
| --- | --- |
| Package the current version | `.\scripts\Publish-LocalRelease.ps1` |
| Build only the MSI | `.\scripts\Build-BeautyGitMsi.ps1` |
| Preview the next version without building | `.\scripts\Publish-LocalRelease.ps1 -NewVersion -DryRun` |
| Package a specific version | `.\scripts\Publish-LocalRelease.ps1 -Version 0.21.0` |
| Push an existing release tag only | `.\scripts\Publish-LocalRelease.ps1 -PushTag` |
| Package a new version and push its tag | `.\scripts\Publish-LocalRelease.ps1 -NewVersion -PushTag` |

The MSI, portable ZIP, and SHA-256 checksums are saved in `artifacts/`. When running `Publish-LocalRelease.ps1`, use `-NoExplorer` to keep the folder closed or `-NoPause` to finish without waiting for Enter.

**The script pushes a tag only when you specify `-PushTag`.** Pushing a new release tag triggers the GitHub Actions release workflow.

### Repository layout

The desktop app, core library, and tests share feature directory names such as `Features/Editor/` and `Features/History/`.

- `src/BeautyGit/` contains the desktop UI, shared controls, styles (`Styles/`), and automated UI tests (`Debug/`).
- `src/BeautyGit.Core/` contains Git operations (`Git/`) and the core logic for each feature.
- `tests/BeautyGit.Tests/` contains regression tests that use temporary repositories and offline data.
- `installer/` contains the WiX 5 MSI definitions and Chinese installer strings.

## Settings and data locations

- Enable the File Explorer context menu under **Preferences → Git settings**. **Open with BeautyGit** appears inside Git repositories and worktrees (including subdirectories). **Clone with BeautyGit** is also available in regular folders.
- Under **Preferences → Git settings → Worktree folder**, enter a relative or absolute path. The default is `.worktrees` under the main repository root. For example, `feature/login` checks out to `.worktrees/feature-login` by default. Changing this setting leaves existing worktrees in place.
- When BeautyGit creates a worktree inside the repository, it adds the new subdirectory to the local exclusion list (`.git/info/exclude`). Sibling files stay visible and the project's `.gitignore` stays unchanged.
- Settings are stored in `%LOCALAPPDATA%\BeautyGit\settings.json` by default. Set the `BEAUTYGIT_SETTINGS` environment variable to use a different path.
- Commit message drafts are stored next to the settings file in `settings.json.drafts`. The `avatars` folder holds cached author images.

## Credits and licenses

- The interface uses AwAUI 0.3.32 and AwAUI.Icons.Lucide.
- Some technology icons come from [Devicon 2.18.0](https://github.com/devicons/devicon/tree/v2.18.0). See the [icon license list](src/BeautyGit/Icons/Devicon-LICENSE.txt).
- [Git Extensions](https://git-extensions-documentation.readthedocs.io/en/main/settings.html#author-images) inspired the choice of author avatar sources and default styles.
