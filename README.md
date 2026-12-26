# 諮商預約系統 Counseling Booking

以 C#、ASP.NET Core 與 PostgreSQL 製作的諮商預約網站。訪客可以選擇服務、心理師與時段並立即完成預約，管理員可以在後台管理預約與排班。

> 這是學習與展示用的作品，並非舒心心理諮商所的正式預約服務。心理師姓名與專長依[官網公開資料](https://suxinweb.com/team/)整理，排班、服務時長與預約資料皆為示範設定。請勿填寫真實個資。

![桌面版預約畫面](outputs/counseling-booking-desktop.jpg)

<img src="outputs/counseling-booking-mobile.jpg" alt="手機版預約畫面" width="280">

## 功能

**訪客**

- 三步驟預約：選擇服務、安排心理師與時段、填寫聯絡資料
- 以姓名或專長搜尋心理師
- 免註冊，使用預約編號與私人管理碼查詢或取消預約
- 下載行事曆檔案（.ics）

**管理員**

- 搜尋與篩選預約，更新狀態與行政備註
- 新增、關閉或重新開放時段

## 使用技術

| 部分 | 技術 |
| --- | --- |
| 前端 | HTML、CSS、原生 JavaScript |
| 後端 | C#、ASP.NET Core Minimal API（.NET 10） |
| 資料庫 | PostgreSQL 17、Entity Framework Core（Npgsql） |
| 執行環境 | Docker Compose |
| 登入與防護 | Cookie 驗證、CSRF token、請求頻率限制 |

## 運作流程

```mermaid
sequenceDiagram
    participant B as 瀏覽器
    participant A as ASP.NET Core API
    participant D as PostgreSQL
    B->>A: POST /api/bookings（JSON）
    A->>A: 檢查欄位
    alt 欄位有誤
        A-->>B: 400
    else 欄位正確
        A->>D: 開始交易，鎖定並檢查時段
        alt 時段已被預約或關閉
            A-->>B: 409
        else 時段可預約
            A->>D: 寫入預約
            A-->>B: 201、預約編號與私人管理碼
        end
    end
```

## 設計重點

- **防止重複預約**：後端在交易中以 `SELECT … FOR UPDATE` 鎖定該時段，再檢查並寫入；資料庫另以部分唯一索引限制同一時段只能有一筆有效預約。兩人同時搶同一時段，或後台正要關閉它時，只有一方會成功。
- **保護訪客資料**：私人管理碼只以雜湊值存入資料庫；只知道預約編號，無法查看他人的預約。
- **避免互相覆蓋**：預約帶有版本號。兩位管理員同時編輯同一筆時，較舊的修改會收到 409。
- **時區一致**：時間以 `timestamptz`（UTC）儲存，畫面固定以臺灣時間顯示。

## 在本機執行

需要 [Docker Desktop](https://www.docker.com/products/docker-desktop/)，網站和 PostgreSQL 會一起啟動：

```powershell
docker compose up --build
```

Windows 也可以直接雙擊 `啟動系統.cmd`。啟動後開啟：

- 預約頁面：http://localhost:5198
- 管理後台：http://localhost:5198/admin.html

管理員帳號是 `admin`。第一次啟動會產生隨機密碼，用下面的指令查看：

```powershell
docker compose exec web cat /data/admin-access.txt
```

若要自訂，請在第一次啟動前設定環境變數 `COUNSELING_ADMIN_PASSWORD`，至少 12 個字元。

想直接從原始碼執行時，另外需要 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)：`scripts/start.ps1` 會用 Docker 開資料庫，再執行 `dotnet run`。要連到其他 PostgreSQL，請設定環境變數 `ConnectionStrings__Default`。

首次啟動會建立接下來 21 天的示範時段。重新啟動不會再補，用完後請從後台新增。

## API

| 方法與路徑 | 用途 |
| --- | --- |
| `GET /api/config` | 服務與心理師清單 |
| `GET /api/slots` | 查詢可預約時段 |
| `POST /api/bookings` | 建立預約 |
| `GET /api/bookings/{reference}` | 查詢自己的預約 |
| `POST /api/bookings/{reference}/cancel` | 取消自己的預約 |
| `GET /api/bookings/{reference}/calendar` | 下載行事曆 |
| `/api/admin/*` | 管理端登入、預約與排班 |

| 狀態碼 | 意義 |
| --- | --- |
| `201` | 建立成功 |
| `400` | 輸入資料有誤，或 CSRF 驗證失敗 |
| `401` | 尚未登入後台，或帳號密碼錯誤 |
| `404` | 找不到預約，或管理碼錯誤 |
| `409` | 時段已被預約，或資料狀態衝突 |
| `429` | 請求過於頻繁 |

完整欄位與規則請見 [API 合約](docs/api-contract.md)。

## 專案結構

```text
├─ Program.cs      啟動設定與服務註冊
├─ Endpoints/      公開與管理 API
├─ Contracts/      請求與回應的資料格式
├─ Models/         心理師、時段與預約模型
├─ Persistence/    資料庫設定與示範資料
├─ Services/       驗證、時間與安全相關功能
├─ wwwroot/        前端頁面
├─ scripts/        開發與測試腳本
└─ docs/           詳細文件
```

## 測試

```powershell
docker compose up -d --wait db
dotnet build .\CounselingBooking.csproj -c Release
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify.ps1 -UseBuiltDll
```

每次測試都會建立一個獨立的 `verify_…` 資料庫，內容包含同時搶位、取消後釋出時段、權限、CSRF、版本衝突，以及重新啟動後的資料保存。

## 目前限制

- 適合本機執行與短期展示，尚未針對正式營運部署。
- 不會寄送 email、簡訊或 LINE 通知。
- 只有一組管理員帳號，心理師沒有個別登入。
- 尚未使用 EF Core migrations，更動資料表結構時需另外處理既有資料。

## 其他文件

- [心理師資料來源](docs/counselor-sources.md)

本專案開發過程使用 AI 協助。
