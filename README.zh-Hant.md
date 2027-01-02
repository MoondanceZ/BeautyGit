# BeautyGit

[简体中文](./README.md) · **繁體中文** · [English](./README.en.md)

BeautyGit 是一款輕量的 Windows 原生 Git 桌面用戶端，以 .NET 10 和 AwAUI 開發。它直接呼叫本機的 Git 來讀寫儲存庫，透過 Native AOT 編譯成單一執行檔。

![BeautyGit 繁體中文介面，顯示測試儲存庫的提交圖、分支、檔案變更與專案分組](./docs/images/beautygit-zh-Hant.png)

## 主要功能

- **依專案管理多個儲存庫**。掃描或拖入資料夾即可匯入儲存庫，並依專案使用的技術顯示圖示。可固定分頁，重新啟動後會還原分頁和瀏覽位置。再次啟動 BeautyGit 時，會切換到已開啟的視窗。
- **瀏覽提交歷史與管理分支**。在提交圖中比較多筆提交，管理分支、遠端儲存庫、標籤、工作樹和子模組。支援合併、重定基底、互動式重定基底、挑選、回滾、重置，以及透過引用紀錄（reflog）還原提交。
- **在工作區檢視差異**。可切換行內、並排與完整檔案檢視。並排對比時可同步水平捲動，並拖曳分隔線調整欄寬。支援逐行或逐區塊暫存、還原已丟棄的變更、在三欄編輯器中解決衝突，以及管理儲藏。
- **在背景同步儲存庫**。設定全域或個別儲存庫的拉取策略（僅快進、合併或重定基底），選擇推送遭拒時的處理方式，並可啟用自動儲藏與定時擷取。背景佇列可查看多個儲存庫的工作進度。
- **用 AI 撰寫提交說明**。可使用內建範本或在自訂提示詞中插入變數，串接與 OpenAI 相容的 API、Codex CLI 或 agy。傳送前會自動檢查可能含有敏感憑證的檔案。
- **自訂外觀與操作方式**。在「偏好設定 → 外觀設定」中調整主題色、介面與程式碼的字型和大小、作者頭像及審閱標記。可自訂快速鍵和檔案總管右鍵選單。Windows 11 支援按兩下標題列將視窗最大化，以及使用貼齊版面配置。

## 安裝與使用

### 系統需求

- Windows x64
- 本機已安裝 Git。BeautyGit 會從 `PATH` 尋找 Git，也可在「偏好設定 → Git 配置」中手動指定 `git.exe`。

### 下載與更新

前往 [GitHub Releases](https://github.com/MoondanceZ/BeautyGit/releases) 下載最新版本。

- **安裝版（建議）**　執行 `BeautyGit-<版本>-win-x64.msi`，升級時會沿用上次的安裝目錄。
- **免安裝版**　解壓縮 `BeautyGit-<版本>-win-x64.zip` 後直接執行 `BeautyGit.exe`，無須另外安裝 .NET 執行階段。

BeautyGit 預設會在啟動時檢查 GitHub 上的正式版本，之後每小時檢查一次。可在「偏好設定 → 關於軟體」關閉自動檢查或手動檢查更新。

有新版本時，點選右上角的「有更新」即可查看更新內容，或下載安裝版及免安裝版。「稍後提醒」會隱藏該版本的通知 24 小時，期間若有更新的版本，仍會收到通知。

關閉更新面板後，仍可從標題列和底部狀態列查看下載進度。通過 SHA-256 驗證後，點選「重啟並更新」即可完成升級。安裝版會沿用原本的安裝目錄，Windows 可能會要求系統管理員權限。

### 介面語言與 AI 提交語言

BeautyGit 預設會跟隨系統語言，支援簡體中文、繁體中文和英文。系統語言不在支援範圍內時，介面會使用英文。可在「偏好設定 → 外觀設定 → 介面語言」中手動切換。

AI 提交說明預設會跟隨介面語言，也可在「偏好設定 → AI 提交 → 生成語言」中另外指定。

選擇「規範提交」「單行摘要」或「詳細說明」後，提示詞下方會顯示對應的提交範例。自訂範本或修改內建提示詞後，這裡會顯示通用範例。選擇上述三種語言以外的生成語言時，範例會以英文顯示，AI 仍會使用你指定的語言撰寫提交說明。

### 常用快速鍵

| 快速鍵 | 功能 |
| --- | --- |
| `Ctrl+P` | 開啟儲存庫搜尋 |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | 依頂部分頁的排列順序向右或向左循環切換儲存庫 |
| `Alt+1` / `Alt+2` / `Alt+3` | 切換至提交歷史、工作區或儲藏，可在「偏好設定 → 快速鍵」自訂 |
| `Ctrl+F` | 在差異或完整檔案中尋找程式碼 |
| `Alt+4` | 開啟檔案樹 |
| `Ctrl+Shift+F` / `Ctrl+Shift+H` | 從檔案樹搜尋或取代目前儲存庫中的檔案內容 |
| `Ctrl+F` / `Ctrl+H` | 在編輯器中尋找或取代目前檔案的內容 |
| `Ctrl+G` | 在編輯器、檔案變更或檔案樹預覽中輸入行號，按 Enter 跳至該行，按 Esc 取消。差異檢視使用新檔案的行號，已刪除的檔案則使用刪除前的行號。如果該行不在差異區塊內，會開啟完整檔案。 |
| `Ctrl+S` | 儲存目前的偏好設定 |
| `Ctrl+E` / `F5` / `Ctrl+W` | 開啟儲存庫資料夾、重新整理目前的儲存庫或關閉分頁 |

## 建置、封裝與發佈

請在儲存庫根目錄使用 PowerShell 7.2 以上版本、.NET 10 SDK 和 Git。在 Windows 上建置時，還需要 MSVC x64 和 Windows SDK 來編譯檔案總管右鍵選單元件。封裝時需要 WiX 5 及其 UI、Util 擴充功能。

```powershell
dotnet build BeautyGit.slnx -c Release
dotnet run --project tests/BeautyGit.Tests -c Release
dotnet run --project src/BeautyGit
```

```powershell
# 自動遞增版本號、封裝、建立本機 v* 標籤並開啟輸出資料夾，不會推送標籤
.\scripts\Publish-LocalRelease.ps1 -NewVersion
```

| 操作 | 指令 |
| --- | --- |
| 封裝目前版本 | `.\scripts\Publish-LocalRelease.ps1` |
| 僅產生 MSI | `.\scripts\Build-BeautyGitMsi.ps1` |
| 預覽下一版本，略過封裝 | `.\scripts\Publish-LocalRelease.ps1 -NewVersion -DryRun` |
| 指定版本號封裝 | `.\scripts\Publish-LocalRelease.ps1 -Version 0.21.0` |
| 僅推送已有的版本標籤 | `.\scripts\Publish-LocalRelease.ps1 -PushTag` |
| 封裝新版本並推送標籤 | `.\scripts\Publish-LocalRelease.ps1 -NewVersion -PushTag` |

MSI、免安裝版 ZIP 和 SHA-256 校驗碼檔案會存放在 `artifacts/`。執行 `Publish-LocalRelease.ps1` 時，加上 `-NoExplorer` 可略過開啟資料夾，加上 `-NoPause` 可略過等待按下 Enter 的步驟。

**只有加上 `-PushTag` 才會推送標籤**。推送新的版本標籤會觸發 GitHub Actions 發佈流程。

### 目錄結構

桌面應用程式、核心程式庫和測試依功能使用同名目錄，例如 `Features/Editor/` 和 `Features/History/`。

- `src/BeautyGit/` 包含桌面介面、共用控制項、樣式（`Styles/`）和介面自動化測試（`Debug/`）。
- `src/BeautyGit.Core/` 包含 Git 基本操作（`Git/`）和各項功能的核心邏輯。
- `tests/BeautyGit.Tests/` 包含使用暫存儲存庫和離線資料的迴歸測試。
- `installer/` 包含 WiX 5 MSI 安裝程式定義與中文介面文字。

## 設定與資料目錄

- 在「偏好設定 → Git 配置」中可啟用檔案總管右鍵選單。「使用 BeautyGit 開啟」會在 Git 儲存庫與工作樹目錄內（含子目錄）顯示。「使用 BeautyGit 複製」也可以在一般資料夾中使用。
- 在「偏好設定 → Git 配置 → 工作樹預設目錄」中可填入相對或絕對路徑。預設目錄為主要儲存庫根目錄下的 `.worktrees`。例如，分支 `feature/login` 預設會簽出至 `.worktrees/feature-login`。變更設定不會移動現有的工作樹。
- BeautyGit 會將儲存庫內新建的工作樹子目錄加入本機排除清單（`.git/info/exclude`）。同層檔案仍會顯示，專案的 `.gitignore` 也會保持不變。
- 設定檔預設位於 `%LOCALAPPDATA%\BeautyGit\settings.json`，可透過環境變數 `BEAUTYGIT_SETTINGS` 指定其他路徑。
- 提交說明草稿存放在設定檔旁的 `settings.json.drafts`，作者頭像快取則存放在 `avatars` 目錄。

## 致謝與授權

- 介面使用 AwAUI 0.3.32 與 AwAUI.Icons.Lucide。
- 部分技術圖示來自 [Devicon 2.18.0](https://github.com/devicons/devicon/tree/v2.18.0)，詳見[圖示授權清單](src/BeautyGit/Icons/Devicon-LICENSE.txt)。
- 作者頭像來源與預設樣式參考了 [Git Extensions](https://git-extensions-documentation.readthedocs.io/en/main/settings.html#author-images)。
