[English](README.md) | [繁體中文](README.zh-TW.md)

# PostgresDeployer

目前版本：**1.4.5**（[版本說明](docs/release-notes/v1.4.5.md)）。

![.NET 10.0](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-16+-336791?logo=postgresql)
![Platform](https://img.shields.io/badge/Platform-Windows-0078D6?logo=windows)
![License](https://img.shields.io/badge/License-MIT-green.svg)

通用 PostgreSQL Schema 部署工具 — 將資料庫結構定義在 SQL 檔案中，每次部署時自動偵測差異並套用變更。

靈感來自 MSSQL SSDT/DACPAC，專為 PostgreSQL 打造。

## 目錄

- [為什麼需要 PostgresDeployer？](#為什麼需要-postgresdeployer)
- [功能特色](#功能特色)
- [功能展示](#功能展示)
- [快速開始](#快速開始)
- [快速體驗：範例專案](#快速體驗範例專案)
- [CLI 使用說明](#cli-使用說明)
- [WPF 桌面應用程式](#wpf-桌面應用程式)
- [支援的 Schema 變更類型](#支援的-schema-變更類型)
- [開發者文件](#開發者文件)
- [授權](#授權)

## 為什麼需要 PostgresDeployer？

Visual Studio 的 **SQL Server Database Projects** 提供了極佳的資料庫 Schema 管理體驗 — 每個資料庫物件都是獨立的檔案，透過 Git 追蹤變更，部署時自動計算差異。然而這套機制只能用於 **Microsoft SQL Server**，無法支援 PostgreSQL。

**Flyway**、**Liquibase** 等遷移式工具雖然支援 PostgreSQL 且廣為使用，但採用了截然不同的方式：每次變更都是一個版本化的遷移腳本，一張資料表的當前定義可能散落在數十甚至數百個腳本中。

PostgresDeployer 採用**期望狀態（Desired State）**方式：

- **單一事實：** 每張資料表只有一個 `.sql` 檔案，永遠反映**完整、最新的結構**。
- **清晰歷程：** 該檔案的 Git 歷史紀錄即是資料表的完整演變歷程，打開就能看懂全貌。
- **自動比對：** 無需手寫升級腳本，工具會比對你的 **期望 Schema** 與 **實際資料庫 Schema**，自動產生必要的增量變更（Diff）。
- **冪等性（Idempotent）：** 多次執行產生相同結果，大幅降低人為介入成本。

## 功能特色

- 自動偵測 Schema 差異（資料表、欄位、型別、Nullable、預設值、索引、主鍵）
- 所有部署群組共用單一交易，任一群組失敗或取消時整體 Rollback
- Dry-run 模式，可預覽變更而不實際執行
- 高風險操作的 Caution 警告機制
- `DROP VIEW ... CASCADE` 會連帶刪除 schema 目錄外的 View 時阻擋部署（exit code 1），需以 `--allow-cascade-drop` 明確放行
- 支援 MERGE 陳述式的種子資料（Seed Data）
- PostgreSQL Extension 管理（例如 `pgcrypto`）
- CLI 工具，適用於腳本化與 CI/CD 部署
- WPF 桌面應用程式，適用於互動式操作
- 執行時語系切換（English / 繁體中文）
- 連線字串支援，簡化 CI/CD 設定（`--connection-string`）
- 資料庫不存在時自動建立（`--create-db-if-not-exists`）

## 功能展示

### CLI 應用程式

![CLI Demo](docs/screenshots/demo_cli.png)

### WPF 應用程式

#### 設定
![Settings](docs/screenshots/demo_wpf_settings.png)

#### 部署
![Deploy](docs/screenshots/demo_wpf_deploy.png)

#### 日誌
![Log](docs/screenshots/demo_wpf_log.png)

## 快速開始

### 前置需求

- .NET 10.0 Runtime
- PostgreSQL 16+

### 下載

從 [Releases](https://github.com/lawrence8358/PostgresDeployer/releases) 頁面下載最新版本：

- `cli.zip` — CLI（Windows x64，需 .NET 10.0 Runtime）
- `wpf.zip` — WPF 桌面應用程式（Windows x64，需 .NET 10.0 Desktop Runtime）

## 快速體驗：範例專案

[`samples/`](samples/) 目錄包含一套完整的範例資料庫 Schema，可直接部署：

```
samples/
├── Schema/
│   ├── Tables/       # 資料表定義（含 UUID PK、IDENTITY 欄位、複合主鍵範例）
│   ├── Views/        # View 定義（複雜的 JOIN 查詢）
│   ├── Functions/    # Function 定義（密碼雜湊、使用者查詢）
│   ├── Procedures/   # Stored Procedure（鎖定使用者、重設失敗計數）
│   └── Sequences/    # Sequence 定義
└── InitData/         # 種子資料（參考資料的 MERGE 陳述式）
```

部署範例 Schema：

```bash
# 1. 為範例資料庫產生設定檔
pgdeploy init --output samples/PostgresDeployer.json

# 2. 編輯 samples/PostgresDeployer.json 中的連線資訊

# 3. 執行部署
pgdeploy deploy --config samples/PostgresDeployer.json
```

## CLI 使用說明

### 常用指令

```bash
# 產生設定檔範本
pgdeploy init

# 測試資料庫連線
pgdeploy test-connection --config PostgresDeployer.json

# 預覽 Schema 差異（不套用任何變更）
pgdeploy diff --config PostgresDeployer.json

# 部署 Schema 變更（會詢問確認）
pgdeploy deploy --config PostgresDeployer.json

# Dry run — 預覽變更而不實際執行
pgdeploy deploy --config PostgresDeployer.json --dry-run
```

### 進階範例

```bash
# 跳過確認提示直接部署
pgdeploy deploy --config PostgresDeployer.json --yes

# 只部署資料表（跳過 View 與種子資料）
pgdeploy deploy --config PostgresDeployer.json --only tables

# 將部署日誌寫入檔案
pgdeploy deploy --config PostgresDeployer.json --log-file deploy.log
```

### 指令參考

| 指令 | 說明 |
|------|------|
| `deploy` | 偵測 Schema 差異並套用變更 |
| `diff` | 分析差異並輸出報告（不套用變更） |
| `test-connection` | 測試資料庫連線 |
| `init` | 產生設定檔範本 |

**公用選項**
所有指令均支援直接傳入連線參數（優先於設定檔）：

| 選項 | 縮寫 | 說明 |
|------|------|------|
| `--config` | `-c` | JSON 設定檔路徑 |
| `--host` | `-H` | PostgreSQL 主機位址 |
| `--port` | `-P` | PostgreSQL 連接埠 |
| `--database` | `-d` | 資料庫名稱 |
| `--username` | `-u` | 使用者名稱 |
| `--password` | `-p` | 密碼 |
| `--connection-string` | `-s` | 完整連線字串（覆蓋所有個別連線選項） |
| `--create-db-if-not-exists` | | 若目標資料庫不存在則自動建立 |

**`deploy` 專用選項**

| 選項 | 說明 |
|------|------|
| `--dry-run` | 僅預覽變更，不實際執行 |
| `--yes` | 跳過確認提示 |
| `--only` | 只部署 `tables`、`views`、`seeds` 或 `all`（預設：`all`）|
| `--log-file` | 將部署日誌寫入指定檔案 |
| `--stop-on-error` | 首個群組失敗即停止（預設 true）；false 以 savepoint 繼續收集錯誤，但有任一錯誤仍整體回滾 |
| `--allow-cascade-drop` | 允許 `DROP VIEW ... CASCADE` 連帶刪除不在 schema 目錄中的相依 View（未加時會阻擋部署，見[部署被阻擋](#部署被阻擋cascade-會刪除-schema-目錄外的物件)）|
| `--schema` | Schema DDL 目錄路徑（包含 Tables/、Views/、Functions/ 等） |
| `--init-data` | 種子資料目錄路徑 |
| `--extensions` | 要確保安裝的 PostgreSQL Extension（逗號分隔）|

`--only` 不分大小寫，只接受一個值；無效值會在連線前回傳 exit code 1。預覽、確認提示、實際執行與 RunScript 都使用相同範圍的計畫：

| 值 | 包含群組 |
|----|----------|
| `all` | 所有群組；種子資料仍遵守設定檔的 `executeSeedData` |
| `tables` | New Tables、Table Changes、Indexes |
| `views` | Views，以及必要的 Drop Views (Pre-Alter)；CASCADE 阻擋規則仍有效 |
| `seeds` | 僅 Init Data，即使設定檔的 `executeSeedData` 為 false 也會執行；不解析 Schema 定義 |

限定範圍不會自動部署其他群組的相依物件（包括 Extensions、Sequences、Functions、Procedures）。請先確保所需物件存在；若資料表異動需要先刪除並重建相依 View，請使用 `all`。`diff` 顯示完整計畫；要預覽限定範圍，請使用 `deploy --dry-run --only seeds`（或 `tables`／`views`）。

**部署紀錄（RunScript）**
每次執行部署完成後，PostgresDeployer 會自動將本次實際執行的 SQL 語句，依執行順序合併輸出至執行程式目錄下的 `RunScripts/` 資料夾：

```
RunScripts/
└── 20260304152233.sql
```

此紀錄包含所有變更與種子資料，方便事後追蹤、審查或供其他平台使用。

**`diff` 專用選項**

| 選項 | 說明 |
|------|------|
| `--output` / `-o` | 將差異報告輸出至檔案 |
| `--allow-cascade-drop` | 將「CASCADE 會刪除 schema 目錄外的物件」列為注意事項而非阻擋項目 |

### 設定檔格式

使用 `pgdeploy init` 產生設定檔後，依環境修改資訊：

```json
{
  "connection": {
    "host": "localhost",
    "port": 5432,
    "database": "MyDatabase",
    "username": "postgres",
    "password": ""
  },
  "paths": {
    "schema": "C:/Projects/MyApp/Schema",
    "initData": "C:/Projects/MyApp/InitData"
  },
  "extensions": ["pgcrypto"],
  "options": {
    "executeSeedData": true,
    "stopOnError": true,
    "createDatabaseIfNotExists": false,
    "allowCascadeDrop": false
  }
}
```

也可以改用連線字串取代個別欄位：

```json
{
  "connection": {
    "connectionString": "Host=localhost;Port=5432;Database=MyDatabase;Username=postgres;Password=secret"
  },
  "paths": {
    "schema": "C:/Projects/MyApp/Schema",
    "initData": "C:/Projects/MyApp/InitData"
  },
  "extensions": ["pgcrypto"],
  "options": {
    "executeSeedData": true,
    "stopOnError": true,
    "createDatabaseIfNotExists": false
  }
}
```

> **備註**：`schema` 與 `initData` 必須為絕對路徑（例如 `C:\Projects\MyApp\Schema`），不支援相對路徑。

**參數優先順序**：CLI `--connection-string` > CLI 個別連線參數 > 設定檔 `connectionString` > 設定檔個別欄位 > 預設值

### 自動建立資料庫

當啟用 `--create-db-if-not-exists`（或設定檔 `"createDatabaseIfNotExists": true`）時，PostgresDeployer 會：

- **`deploy` / `diff`**：先連線至 PostgreSQL 伺服器，若目標資料庫不存在則自動建立後再繼續。空資料庫代表所有 Schema 物件都將被視為新增。
- **`test-connection`**：改為測試伺服器連線（不指定目標資料庫），若伺服器可連線，則回報目標資料庫是否已存在、或將於下次部署時建立。

> **注意**：PostgreSQL 使用者需具備 `CREATEDB` 權限，自動建立資料庫才能成功。

### 部署被阻擋：CASCADE 會刪除 schema 目錄外的物件

當 View 的欄位清單變更是 `CREATE OR REPLACE VIEW` 無法處理的情況時，PostgresDeployer 會先以 `DROP VIEW ... CASCADE` 刪除它（群組 `Drop Views (Pre-Alter)`）。`CASCADE` 會連帶刪除所有依賴它的 View / Materialized View（不限 schema）。schema 目錄中有定義的 View 之後會重建，但**不在 schema 目錄中的物件（例如他人直接在資料庫建立的 View）會被刪除且不會重建**。

預設情況下，PostgresDeployer 在分析階段偵測到此情況就會**阻擋部署**：

| 指令 | 被阻擋時的結果 |
|------|----------------|
| `deploy --dry-run` | 顯示部署計畫與 `[BLOCKED]` 區塊（輸出至 stderr），exit code **1** |
| `deploy` / `deploy --yes` | 不執行任何群組、不寫入 RunScript，exit code **1** |
| `diff` | 報告列出 `[BLOCKED]` 項目，exit code **1** |

非 0 的 exit code 會讓 CI/CD 步驟失敗，避免流程在沒人察覺的情況下刪掉不受管理的物件。

處理方式：

1. **建議**：將清單中列出的 View 定義檔納入 schema 目錄，刪除後即會重建。
2. 若確定可以失去這些物件，請明確放行：CLI 加 `--allow-cascade-drop`、設定檔 `options` 設定 `"allowCascadeDrop": true`，或在 WPF 設定頁勾選「**允許 CASCADE 刪除 schema 目錄外的 View**」。放行後會照常部署，受影響的物件以 `[!]` 注意事項列出。

### CI/CD 自動化部署

在自動化流程中，將資料庫密碼存放在提交至版本庫的設定檔裡會有資安風險。建議設定檔只保留非敏感設定，連線憑證在執行時由平台 Secret 機制注入。

**GitHub Actions — 使用 `--connection-string`：**

```yaml
- name: Deploy database schema
  run: |
    pgdeploy deploy \
      --config PostgresDeployer.json \
      --connection-string "Host=${{ secrets.DB_HOST }};Database=${{ secrets.DB_NAME }};Username=${{ secrets.DB_USER }};Password=${{ secrets.DB_PASSWORD }}" \
      --yes
```

**GitHub Actions — 使用個別選項：**

```yaml
- name: Deploy database schema
  run: |
    pgdeploy deploy \
      --config PostgresDeployer.json \
      --host ${{ secrets.DB_HOST }} \
      --database ${{ secrets.DB_NAME }} \
      --username ${{ secrets.DB_USER }} \
      --password ${{ secrets.DB_PASSWORD }} \
      --yes
```

**首次部署自動建立資料庫：**

```yaml
- name: Deploy database schema
  run: |
    pgdeploy deploy \
      --connection-string "${{ secrets.DB_CONNECTION_STRING }}" \
      --schema "C:\SqlScripts\Schema" \
      --init-data "C:\SqlScripts\InitData" \
      --create-db-if-not-exists \
      --yes
```

**GitLab CI / 一般 Shell 腳本範例：**

```bash
pgdeploy deploy \
  --config PostgresDeployer.json \
  --host "$DB_HOST" \
  --database "$DB_NAME" \
  --username "$DB_USER" \
  --password "$DB_PASSWORD" \
  --yes
```

**完全無 config 檔的範例**（所有設定透過 CLI 參數傳入）：

```bash
pgdeploy deploy \
  --connection-string "Host=$DB_HOST;Port=5432;Database=$DB_NAME;Username=$DB_USER;Password=$DB_PASSWORD" \
  --schema "C:\SqlScripts\Schema" \
  --init-data "C:\SqlScripts\InitData" \
  --extensions "pgcrypto,uuid-ossp" \
  --create-db-if-not-exists \
  --stop-on-error \
  --yes
```

> **提示**：`--yes` 可跳過互動式確認提示，在 CI 非互動環境中為必要選項。

## WPF 桌面應用程式

WPF 應用程式提供互動式的 Schema 部署與管理介面，與指令列享有完全相同的功能核心：

1. **設定** — 載入或建立設定檔、視覺化編輯連線與路徑、進行快速連線測試
2. **部署** — 分析 Schema 差異、以明確的警告與顏色標示檢視變更清單，最後一鍵執行
3. **日誌** — 顯示包含詳細流程與警示的即時部署日誌

設定頁的**部署選項**區塊包含：
- **執行初始資料腳本** — 是否於部署時執行 Seed Data
- **發生錯誤時停止** — 任一群組失敗時是否停止後續部署
- **資料庫不存在時自動建立** — 啟用後，部署與比對前會自動確認資料庫存在；測試連線時改為測試伺服器連線，並回報目標資料庫是否需要建立
- **允許 CASCADE 刪除 schema 目錄外的 View** — 預設不勾選；部署會刪除此類 View 時，部署頁會以醒目的「已阻擋」群組標示，且「執行部署」按鈕不可用。變更此選項後請重新分析（見[部署被阻擋](#部署被阻擋cascade-會刪除-schema-目錄外的物件)）

可從左邊欄位設定鈕在執行時切換語系（English / 繁體中文）。所有編輯後的設定也可以存成 json 設定檔供日後或 CI/CD 使用。

## 支援的 Schema 變更類型

所有變更皆會自動偵測，並依正確順序套用：

| 符號 | 變更類型 | 說明 |
|------|---------|------|
| `[+TABLE]` | 建立資料表 | SQL 定義檔中有，但 DB 中不存在的資料表 |
| `[+COL]` | 新增欄位 | 資料表中新增的欄位 |
| `[~TYPE]` | 變更欄位型別 | 欄位資料型別已改變 |
| `[~NULL]` | 變更 Nullable | NULL / NOT NULL 條件約束改變 |
| `[~DFLT]` | 變更預設值 | DEFAULT 值改變或移除 |
| `[+IDX]` | 建立索引 | 新增的索引 |
| `[~IDX]` | 重建索引 | 索引定義改變：欄位、排序、`UNIQUE`、`USING`、`INCLUDE` 或部分索引的 `WHERE` 條件（先 DROP 再 CREATE）|
| `[-IDX]` | 刪除索引 | 定義中已移除的索引 |
| `[-COL]` | 刪除欄位 | 定義中已移除的欄位 |
| `[~PK]` | 重建主鍵 | 主鍵定義已改變 |
| `[+CHECK]` | 新增 CHECK | 既有表新增 CHECK 約束 |
| `[~CHECK]` | 重建 CHECK | 同名但定義變更，先刪約束再改欄位，於 Init Data 前重建 |
| `[-CHECK]` | 刪除 CHECK | 完整來源定義已移除 CHECK 約束 |
| `[~CMT]` | 變更註解 | `COMMENT ON TABLE` / `COMMENT ON COLUMN` 改變 |
| `[+VIEW]` | 建立視圖 | DB 中尚不存在的 View |
| `[+VCOL]` | 擴充視圖 | 既有 View 只在尾端新增欄位（既有欄位名稱、順序不變），直接 `CREATE OR REPLACE VIEW`，不刪除 |
| `[~VIEW]` | 取代視圖 | View 欄位改名／刪除／改順序／在中間插入，或依賴的資料表欄位要變更型別／刪除（於資料表變更前 `DROP VIEW ... CASCADE`，之後重建）|

> **Caution 操作** — 可能造成資料遺失或部署失敗的變更（刪除欄位、主鍵變更、型別縮減、在無預設值的情況下加入 NOT NULL、在既有資料表建立唯一索引）會以 `[!]` 警告標示，需明確確認後才會套用。
>
> **阻擋操作** — `DROP VIEW ... CASCADE` 會連帶刪除不在 schema 目錄中的相依 View 時，已不只是 Caution：整個部署會被阻擋（`[BLOCKED]`、exit code 1），除非以 `--allow-cascade-drop` / `"allowCascadeDrop": true` 明確放行，此時改以 `[!]` 注意事項顯示。詳見[部署被阻擋](#部署被阻擋cascade-會刪除-schema-目錄外的物件)。
>
> **索引比對** — SQL 檔中的索引寫法與 PostgreSQL 儲存的寫法不同時（例如部分索引 `WHERE` 中的 `IN (...)`、運算式索引），分析階段會在交易內於暫存表建立同樣的索引，請 PostgreSQL 正規化後再比對，結束時整個交易回滾（不留下任何物件）。`--dry-run`／`diff` 也會這麼做，因此資料庫帳號需要 `TEMP` 權限；沒有權限時改以 SQL 原文比對，該索引可能顯示為 `[~IDX]`。SQL 檔中的 `CREATE INDEX CONCURRENTLY` 會去掉 `CONCURRENTLY` 後執行（部署群組在交易內執行）。

## 開發者文件

約束索引由其約束管理：PRIMARY KEY 索引不參與獨立索引比對，UNIQUE／EXCLUDE 的底層索引也不會被獨立刪除。來源同名且等價的 `CREATE UNIQUE INDEX` 可對應目標 UNIQUE 約束索引；定義衝突時會停止分析，避免產生無法執行的重建。本版未新增通用 UNIQUE／EXCLUDE 約束遷移功能。

請參閱 [docs/](docs/) 目錄中的開發者指引。

執行 PostgreSQL 整合測試：啟動拋棄式容器並設定 `PGD_TEST_CONNECTION`（未設定時這些測試會顯示為略過）：

```bash
docker run -d --name pgd-test-pg -e POSTGRES_PASSWORD=pgdtest -p 55432:5432 postgis/postgis:18-3.6
PGD_TEST_CONNECTION="Host=localhost;Port=55432;Username=postgres;Password=pgdtest" dotnet test PostgresDeployer.sln
```

詳見 [docs/dev-guide-getting-started.md](docs/dev-guide-getting-started.md)。


### CHECK 比對與完整部署交易（v1.4.5）

支援 `CREATE TABLE` 中具名、未命名及 inline 欄位 CHECK，以約束名稱比對。來源與 catalog 定義分別依各側欄位型別在空暫存表重建，讀取 `pg_get_constraintdef` 後，再用不含 `ANALYZE` 的 `EXPLAIN (VERBOSE, FORMAT JSON)` 取得計畫器正規化運算式。伺服器折疊常數 cast 與陣列，避免 varchar、text、integer 欄位的等價 `IN`／`ANY` 每次部署都重建；保留欄位 cast、varchar 長度截斷、運算子、大小寫及約束屬性的差異。可執行定義與比較運算式分開保存。需要 `TEMP` 權限及已存在的相依型別／函數；無法正規化時停止分析。暫存物件一律回滾，不掃描正式表資料。計畫階段可能求值 `IMMUTABLE` 函數，其 volatility 宣告必須正確。此為伺服器正規化後相等，並非任意布林式的邏輯等價證明。請把完整 CHECK 宣告放在 `CREATE TABLE`；不解析另外的 `ALTER TABLE ... ADD CHECK` 宣告。

部署預設使用**同一連線、單一交易**執行 Extensions、所有 Schema 群組、View 及 Init Data，最後一次 COMMIT；任何 SQL 失敗或取消都整體 ROLLBACK。已回滾的群組回報失敗、`RolledBack=true` 及 0 已提交語句。`--stop-on-error false` 以群組 savepoint 繼續收集錯誤，只要有任一群組失敗，最終仍全部回滾。不需額外旗標，CLI／WPF 行為一致。DDL 鎖會持續到最後提交，大型部署請安排適當時段。

`CREATE EXTENSION` 在擴充腳本允許時納入同一交易，已實測 pgcrypto／postgis；不相容的擴充腳本或 SQL 直接失敗並回滾，不會自動改成交易外執行。既有表的索引生成器會移除 `CONCURRENTLY`；原始腳本（含新表 SQL）若使用 `CREATE INDEX CONCURRENTLY`、`VACUUM` 等交易不相容指令，會失敗並回滾。腳本不得自行 `BEGIN`／`COMMIT` 等控制交易，執行前會檢查並拒絕。`--create-db-if-not-exists` 的建庫在交易之前，因此失敗後可能保留空資料庫；PostgreSQL sequence 值（`nextval`／`setval`）及自訂函數對外部系統的副作用無法回復。參考 [PostgreSQL CREATE INDEX](https://www.postgresql.org/docs/18/sql-createindex.html) 與 [sequence 函數](https://www.postgresql.org/docs/18/functions-sequence.html)。

RunScript 即使失敗也會記錄完整計畫 SQL，不代表已提交結果；手動重播須自行包交易並設定遇錯停止。

## 授權

MIT
