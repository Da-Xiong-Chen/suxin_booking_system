# 諮商預約系統 API 合約

使用者已選擇：**選定時段後直接完成預約**。這是以舒心心理諮商所粉紫色視覺為參考的本機 C# 展示專案，預設 http://127.0.0.1:5198。2026/12/16 起，心理師名單改為舒心官網公開的 11 位，姓名與專長依公開介紹整理；排班仍為示範，不連到原網站、不寄送訊息。來源見 counselor-sources.md。

## JSON 約定

欄位 camelCase；日期時間為帶 Z 的 UTC ISO，介面固定 Asia/Taipei。所有示範服務均 50 分鐘，時段整點開始，預留 10 分鐘緩衝。服務代碼 individual/couple/family，名稱個別諮商/伴侶諮商/家庭諮商。顯示「每次 50 分鐘（示範設定）」，不列真實收費。狀態 confirmed/completed/cancelled，送出即 confirmed。

標準錯誤 application/problem+json，title 中文，欄位錯誤 errors 字典。400 輸入不合法；401 未登入；404 找不到或私人管理碼錯誤；409 搶位、重複、狀態衝突；429 頻率限制。任何公共回應不可包含其他訪客的姓名、電話、email、管理碼雜湊或內部備註。

## 公開端

- GET /api/health -> {status:"ok",storage:"PostgreSQL"}
- GET /api/config -> {clinicName:"舒心心理諮商所",isDemo:true,timeZone:"Asia/Taipei",today:"yyyy-MM-dd",services:[{id,name,description,durationMinutes:50}],counselors:[{id,name,specialty,description,initials,color}]}。心理師名單為舒心官網公開 11 位；isDemo 表示預約排班仍為展示設定。選單與可預約時段只提供目前官網名單。
- GET /api/slots?counselorId=1&from=yyyy-MM-dd&to=yyyy-MM-dd -> {items:[{id,counselorId,startAt,endAt,isAvailable}],timeZone:"Asia/Taipei"}。範圍最多 31 天，from/to 必填，可省 counselorId 取得全部；只回傳未來且 isOpen 的時段，已被占用的 isAvailable=false。時間開始至少 15 分鐘後才可預約。
- POST /api/bookings body {slotId,service,name,phone,email,consent} -> 201 {reference,managementToken,booking:GuestBooking}。name 必填<=40；phone 台灣手機 ^09[0-9]{8}$；email 選填<=120、有效 email；consent 必須 true。service 只允許三種。slotId 必須存在、開放、未被 confirmed/completed 占用且至少15分鐘後。立即 confirmed。資料庫唯一限制及交易保證搶位最多一人成功。reference 與 managementToken 後端產生，token 雜湊保存。
- GET /api/bookings/{reference}，Authorization: Bearer <managementToken> -> GuestBooking。
- POST /api/bookings/{reference}/cancel，同上 Authorization，body {} -> GuestBooking。只可取消尚未開始的 confirmed 預約；取消後釋放時段。重複取消回409。
- GET /api/bookings/{reference}/calendar，同上 Authorization -> text/calendar，可由前端 fetch 後以 Blob 下載，不可放 token 在 query。

GuestBooking: {reference,status,service,serviceLabel,counselorId,counselorName,startAt,endAt,name,phone,email,createdAt,updatedAt}。不含 internalNotes/managementTokenHash。

## 管理登入與 CSRF

- GET /api/session -> {authenticated,username:null或"admin",csrfToken}。建立 antiforgery cookie；前端記憶體保存 csrfToken。
- POST /api/admin/login body {username,password}，X-CSRF-TOKEN 標頭 -> {authenticated:true,username:"admin"}；Cookie auth（HttpOnly/SameSite Strict），錯誤帳密401、CSRF缺少400。
- POST /api/admin/logout body {}，X-CSRF-TOKEN -> {authenticated:false}。
- 所有 /api/admin 其他端點必須登入；所有管理端非 GET 請求均須 X-CSRF-TOKEN。登入後重新 GET /api/session 取得登入身分對應 token。
- 第一啟動產生隨機管理員密碼與雜湊帳號檔，明文啟動指引在 data/admin-access.txt，帳號 admin。可用 COUNSELING_ADMIN_PASSWORD 環境變數指定首次建立時的密碼（>=12字）。不在 HTML、JS、README 或 API 回傳密碼。

## 管理端

- GET /api/admin/bookings?status=&search=&from=&to=&counselorId= -> {items:[AdminBooking],summary:{total,confirmed,completed,cancelled},filteredCount}。參數皆可省略，summary 為全部數量；search 最多100，搜尋 reference/name/phone，不搜尋內部備註。
- PATCH /api/admin/bookings/{reference} body {status,internalNotes,version} -> AdminBooking。internalNotes<=1000。version 用來避免兩位管理員覆蓋修改，不符409。confirmed 可取消；開始後才可完成（未開始卻改成 completed 回409）；completed/cancelled 不可改回 confirmed，終止狀態只能更新備註。version 每次更新+1。
- GET /api/admin/slots?counselorId=&from=yyyy-MM-dd&to=yyyy-MM-dd -> {items:[{id,counselorId,counselorName,startAt,endAt,isOpen,isBooked}],timeZone:"Asia/Taipei"}，包含未開放時段，range<=31天。
- POST /api/admin/slots body {counselorId,date:"yyyy-MM-dd",time:"HH:mm"} -> 201 SlotView。只可未來15分鐘後、整點、周一至五13:00–20:00開始、周六10:00–19:00開始、周日不開放，最遠90天。固定50分鐘。相同心理師同一開始時間409。
- PATCH /api/admin/slots/{id} body {isOpen} -> SlotView。已預約的時段不能關閉409；過去時段不可修改。公開預約與關閉時段用資料庫交易避免競態。

AdminBooking = GuestBooking + {id,internalNotes,version}，不得包含 token 雜湊。

## 本機與交付

ASP.NET Core net10.0 + EF Core（Npgsql 10.0.4）＋PostgreSQL。專案名稱 CounselingBooking，namespace CounselingBooking。原始碼資料庫類別用 Persistence 目錄，避免 Windows Data/data 大小寫混用。資料庫由環境變數 ConnectionStrings__Default 指定。管理員帳號與金鑰放在 COUNSELING_DATA_DIR，預設 ContentRoot/data。固定當地時區顯示，時間以 timestamptz（UTC）保存。Public/admin相關回應 Cache-Control:no-store。限制登入/預約頻率，不記錄姓名電話與 token。資料表結構若後續變更要 migrations。

首次建立 DB 加入官網公開的 11 位心理師及接下來90日符合營業時間的示範時段（每人每天至少2個），不加入真實訪客資料。啟動時依姓名同步公開介紹，僅為新加入的心理師建立示範排班；既有排班與預約保留且不重複加入。舊版 A/B/C 示範心理師與歷史預約保留原始關係，避免將舊預約錯誤歸給真實心理師；舊版人員不再提供新預約或新增時段。

前端路徑 /index.html 公開預約；/booking.html 查詢/取消；/admin.html 管理後台。成功頁管理連結 booking.html#reference=...&token=...，token 不放 query 或 localStorage；可提供複製管理連結、ICS下載。訪客填寫內容以 textContent/value 顯示。禁用外部 CDN 依賴。README 含啟動、後端學習、API、demo與正式串接界線。
