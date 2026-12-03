# 開發環境建置指引

## 前置需求

| 工具 | 版本 | 說明 |
|------|------|------|
| .NET SDK | 10.0+ | 主要開發框架 |
| Visual Studio / Rider | 2022+ | IDE（VS Code 亦可） |
| PostgreSQL | 16+ | 執行整合測試所需（建議用 Docker，見[整合測試](#整合測試需要-postgresql建議用-docker)） |
| Git | 任意版本 | 版本控制 |

## 取得原始碼

```bash
git clone https://github.com/your-org/PostgresDeployer.git
cd PostgresDeployer
```

## 方案結構

```
PostgresDeployer.sln
├── src/
│   ├── PostgresDeployer.Core/        # 核心邏輯（Class Library, .NET 10.0）
│   ├── PostgresDeployer.Cli/         # CLI 工具（Console App, .NET 10.0）
│   └── PostgresDeployer.Wpf/         # 桌面應用程式（WPF, .NET 10.0-windows）
├── test/
│   ├── PostgresDeployer.Core.Tests/  # 單元測試與整合測試（xUnit；整合測試在 Integration/）
│   └── PostgresDeployer.Cli.Tests/   # CLI 單元測試（xUnit）
├── docs/                             # 開發者文件
└── samples/                          # 範例 SQL Schema 檔案
```

## 建置

### 整個方案

```bash
dotnet build
```

### 個別專案

```bash
dotnet build src/PostgresDeployer.Core/
dotnet build src/PostgresDeployer.Cli/
dotnet build src/PostgresDeployer.Wpf/
```

## 執行

### CLI

```bash
dotnet run --project src/PostgresDeployer.Cli -- --help
dotnet run --project src/PostgresDeployer.Cli -- deploy --config your-config.json --dry-run
```

### WPF

```bash
dotnet run --project src/PostgresDeployer.Wpf/
```

或直接在 Visual Studio 中按 F5 執行。

## 執行測試

### 單元測試（不需要 DB）

```bash
dotnet test PostgresDeployer.sln
```

未設定 `PGD_TEST_CONNECTION` 時，需要 PostgreSQL 的整合測試（Core 與 CLI 測試專案的 `Integration/`，標記為 `[PostgresFact]`）會顯示為 **Skipped**，其餘單元測試照常執行。CLI 整合測試透過實際 CLI 子行程驗證參數解析、dry-run 與群組執行；共用 Core 測試的拋棄式資料庫 helper。

### 整合測試（需要 PostgreSQL，建議用 Docker）

整合測試會以伺服器連線為每個測試建立獨立的拋棄式資料庫（名稱前綴 `pgd_it_`），測試結束後以 `DROP DATABASE ... WITH (FORCE)` 刪除。
建議使用專用的 Docker 容器，避免動到開發用資料庫：

```bash
# 1. 啟動測試用 PostgreSQL（對外 port 55432）
docker run -d --name pgd-test-pg -e POSTGRES_PASSWORD=pgdtest -p 55432:5432 postgis/postgis:18-3.6

# 2. 設定連線字串（伺服器層級，不需要 Database）並執行所有測試
#    bash
PGD_TEST_CONNECTION="Host=localhost;Port=55432;Username=postgres;Password=pgdtest" dotnet test PostgresDeployer.sln
#    PowerShell
$env:PGD_TEST_CONNECTION = "Host=localhost;Port=55432;Username=postgres;Password=pgdtest"; dotnet test PostgresDeployer.sln

# 3. 用完移除容器
docker rm -f pgd-test-pg
```

連線帳號需要 `CREATEDB` 權限。只跑整合測試可加上 `--filter "FullyQualifiedName~Integration"`。

### v1.4.4 回歸測試

`CheckConstraintIntegrationTests` 驗證約束新增／刪除／同名更新、欄位相依順序、IN／ANY 正規化、inline／未命名、字串大小寫與冪等性；`AtomicDeploymentIntegrationTests` 驗證種子失敗後表／欄位／CHECK／資料整體回滾、pgcrypto／postgis 回滾、StopOnError=false、取消及禁止腳本自行 COMMIT；CLI 測試實際執行 diff 與 deploy --dry-run 並確認完全未套用。

整合測試需要支援 postgis 的 PostgreSQL 容器及可安裝 extension 的帳號。務必設定 `PGD_TEST_CONNECTION` 後執行完整測試，不能把略過整合測試當成部署驗證。

### v1.4.5 回歸驗證

`CheckConstraintIntegrationTests` 新增原始五個 varchar 允許值的重複分析案例、varchar／text／integer 的雙向 IN／ANY、顯式 cast 與括號；真實變更涵蓋值增減、運算子、大小寫、varchar 常數／欄位截斷、NO INHERIT 與 NOT VALID，並驗證套用後再次分析無變更。CLI 整合測試實際執行等價 CHECK 的 diff／deploy --dry-run，確認不產生重建。所有資料庫均由 TestDatabase 建立為 pgd_it_*，使用後刪除。

## 發布

### CLI（與 v1.4.2 相同的 Framework-dependent Windows x64 發行）

```bash
dotnet publish src/PostgresDeployer.Cli/ \
  -c Release \
  -r win-x64 \
  --self-contained false \
  -o ./publish/cli
```

### WPF（Framework-dependent Windows x64）

```bash
dotnet publish src/PostgresDeployer.Wpf/ \
  -c Release \
  -r win-x64 \
  --self-contained false \
  -o ./publish/wpf
```

## VS Code 設定

合併前必須取得該 PR 最新 commit 的實際 CI 成功結果；沒有 checks 不等於通過，CI 失敗且無法取得原因時不得合併。

將 `publish/cli` 與 `publish/wpf` 內所有檔案分別打包成 `cli.zip`、`wpf.zip`（執行檔位於 ZIP 根目錄），隨版本 tag 發布 GitHub Release。CLI 需要 .NET 10.0 Runtime，WPF 需要 .NET 10.0 Desktop Runtime。

`.vscode/` 目錄已包含：

- `launch.json` — 除錯設定（CLI 與 WPF）
- `tasks.json` — 建置任務

開啟專案後直接按 `F5` 即可啟動除錯。

## 相關文件

- [架構說明](dev-guide-architecture.md)
- [多語系開發指引](dev-guide-i18n.md)
