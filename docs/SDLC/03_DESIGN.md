# 3. Design — ULT-003

- **Trạng thái**: **DONE** (`2026-12-10`)
- **Phạm vi**: Thiết kế chi tiết cho MVP **R1** (lát cắt dọc: quản lý dự án, đa nhà cung cấp/tài khoản/model, credit guard, gửi job API thật hoặc dự phòng Google Flow Handoff + Import MP4, preview và xuất MP4), tham chiếu [ARCHITECTURE.md](../ARCHITECTURE.md), [PRODUCT.md](../PRODUCT.md), [PROVIDERS.md](../PROVIDERS.md) và [02_ANALYSIS.md](02_ANALYSIS.md).

---

## 1. Quyết định chốt Stack kỹ thuật (sau Analysis)

**Lựa chọn chính thức**: **`.NET 9 WPF + Microsoft Edge WebView2` (shell Windows) + `HTML5/CSS/ES6` (UI dark mode) + `Microsoft.Data.Sqlite` + Windows `DPAPI` (`ProtectedData`)**.

| Tiêu chí | Lý do chọn `.NET 9 WPF + WebView2` | So sánh với ứng viên khác |
|---|---|---|
| Tài nguyên máy thực tế | Trên máy có sẵn `.NET SDK 9.0.313` và `WebView2 158.0.4370.61`; không đóng gói thêm Chromium nên RAM nền nhẹ (~70–120 MB), phù hợp ràng buộc RAM trống thấp (**1.79 GB / 11.71 GB**) | Electron tốn ~200–350 MB RAM và tải binary lớn; Tauri yêu cầu cài Rust + MSVC Build Tools vài GB |
| Đóng gói Windows `.exe` | Xuất trực tiếp `.exe` Windows chuẩn (không mở CMD hay trình duyệt localhost thủ công) | Gọn, dễ tạo bản chạy độc lập và rollback |
| Bảo mật & Secret | Tích hợp sẵn Windows DPAPI (`DataProtectionScope.CurrentUser`), hộp thoại file hệ điều hành chuẩn (`OpenFileDialog`/`SaveFileDialog`), giao tiếp WebView2 qua `WebMessageReceived` (không cần mở cổng HTTP mạng) | Không phơi secret ra frontend hay biến môi trường |
| Phát triển & Kiểm thử | `dotnet build` / `dotnet test` (xUnit) kiểm thử độc lập từng module nghiệp vụ + kiểm thử giao diện Desktop thực tế | Tách biệt hoàn toàn UI với Core/Adapters/Storage |

---

## 2. Kiến trúc Modular (5 thành phần cốt lõi tách biệt)

```
UltimateStudio.sln
├── src/UltimateStudio.Core/          # Entities, State Machine, Contracts, CreditManager, ProductionEngine, FallbackRouter
├── src/UltimateStudio.Providers/     # Config-driven Registry + IVideoProviderAdapter implementations
├── src/UltimateStudio.Storage/       # SQLite Migrations, Repositories, DpapiSecretStore, AssetStore, RedactedLogger
├── src/UltimateStudio.App/           # WPF + WebView2 Host, Strict IPC Allowlist Dispatcher, Native Dialogs, Dark UI assets
└── tests/UltimateStudio.Tests/       # xUnit: Contracts, Budget Concurrency, Recovery, Fault Injection, Migrations, Redaction
```

### 2.1 Ranh giới 5 thành phần bắt buộc (theo D010)
1. **Provider Adapter (`IVideoProviderAdapter` + `ProviderRegistry`)**:
   - Không hardcode nguồn AI trong engine hay UI. Danh sách provider/model được nạp từ cấu hình JSON có version (`providers.catalog.json`) + đồng bộ vào SQLite (`provider_configs`, `model_capabilities`).
   - Hợp đồng chuẩn:
     - `Capabilities()`, `HealthAsync(ct)`, `ListModels()`, `Estimate(request)` → trả về `CostEstimate(Amount, Unit, Confidence)` (`EXACT` / `ESTIMATED` / `UNKNOWN`).
     - `QuotaAsync(account, secret, ct)` → trả về hạn mức hoặc `UNKNOWN` nếu API không cung cấp endpoint truy vấn số dư.
     - `SubmitAsync(request, account, secret, idempotencyKey, ct)` → trả về `ProviderSubmissionResult(ProviderJobId, InitialStatus, NormalizedError?)`.
     - `GetStatusAsync(providerJobId, account, secret, ct)` → `ProviderJobStatusResult(State, ProgressPct, ResultUrl?, Error?)`.
     - `DownloadResultAsync(statusResult, targetPath, account, secret, ct)` & `CancelAsync(...)` (khi hỗ trợ).
   - Các adapter triển khai cho R1:
     - `gemini_omni`: **Gemini Omni 1.2 Flash** (`gemini-omni-1.2-flash`, Interactions API `/v1beta/interactions`) — `DIRECT_API`.
     - `vertex_veo`: **Google Cloud Vertex AI Veo 3.1** (`veo-3.1-generate-001` / Fast / Lite) — `DIRECT_API`.
     - `minimax_hailuo`: **MiniMax Hailuo** (`MiniMax-H3`, `MiniMax-H3-Highspeed`, `/v1/video_generation`) — `DIRECT_API`.
     - `kling_ai`: **Kling AI** (`kling-v2-5` / `kling-v3` theo catalog config) — `DIRECT_API` (skeleton cấu hình qua HTTP, bật khi có key & gói pack).
     - `google_flow_handoff`: **Google Flow** (`https://labs.google/fx/tools/flow`) — `HANDOFF_ONLY` (chỉ tạo gói prompt/tham số, mở trình duyệt cho người dùng tự thao tác và nhập lại MP4; **không** gọi API ẩn, **không** gán nhãn tạo tự động).
2. **Account Manager (`IAccountManager`)**:
   - Quản lý nhiều tài khoản cho mỗi provider (vd. `Google Paid Key #1`, `Vertex Project A`, `MiniMax Wallet #1`, `Flow Personal`, `Flow Work`), chọn tài khoản theo từng project/lần chạy.
   - Lưu `secret_ref` trong SQLite; chuỗi key/token thật lưu mã hóa DPAPI theo `AccountId`.
   - Không tự động chuyển tài khoản để né quota.
3. **Credit Manager (`ICreditManager`)**:
   - Chính sách ngân sách theo project: `Mode` (`FREE` = giới hạn chi `0`, `ECONOMY`, `BALANCED`, `QUALITY`), `ApprovedLimitUsd` (mặc định `0`), `ReservedUsd`, `SpentUsd`.
   - Quy tắc bất biến:
     - Trước mọi lệnh `DIRECT_API`, bắt buộc gọi `TryReserve(projectId, jobId, estimate)` trong transaction SQLite atomic.
     - Nếu `Mode == FREE` hoặc `ApprovedLimitUsd <= 0` hoặc `Reserved + Spent + Estimate > ApprovedLimitUsd` hoặc `Estimate == UNKNOWN` khi `AllowUnknownCost == false` → **CHẶN (`BLOCKED_BUDGET`)**.
     - Không quy đổi tùy tiện giữa `USD`, `TOKENS` và `FLOW_CREDITS`; `BudgetLedger` ghi tách bạch `unit` và `amount` (hoặc `UNKNOWN`).
4. **Production Engine (`IProductionEngine`)**:
   - Điều phối lát cắt dọc R1:
     - `CreateDirectGenerationJobAsync(...)`: Validate input → Kiểm tra account/secret → Estimate → Persist job ở trạng thái `DRAFT → READY → QUEUED` **trước khi** gọi mạng → Reserve budget → Gọi `SubmitAsync` → Cập nhật `RUNNING` + `provider_job_id` → Poll bất đồng bộ có hủy an toàn → Tải MP4 về `assets/<projectId>/` → Ghi `Asset(origin = API_GENERATED)` → `COMPLETED` + `CommitActualCost`.
     - `PrepareHandoffPackage(...)`: Sinh gói prompt + thông số + checklist để người dùng mở Google Flow thủ công, ghi nhận sự kiện `HANDOFF_OPENED` (không đánh dấu thành công tạo video).
     - `ImportRealVideoAsync(projectId, sourceFilePath, metadata)`: Kiểm tra file `.mp4`/`.webm`/`.mov` tồn tại, size > 0, tính SHA-256, sao chép vào `assets/<projectId>/`, tạo `Job/Asset` với `origin = IMPORTED_HANDOFF` hoặc `IMPORTED_LOCAL` — tách biệt hoàn toàn với `API_GENERATED`.
   - Khởi động lại app (`ReconcileOnStartupAsync`): quét các job ở `QUEUED` / `RUNNING` / `UNKNOWN_SUBMISSION` trước khi cho phép gửi job mới; không tự gửi trùng.
5. **Fallback Router (`IFallbackRouter`)**:
   - Phân loại lỗi chuẩn: `AUTH`, `QUOTA`, `RATE_LIMIT`, `TRANSIENT`, `UNKNOWN_SUBMISSION`, `POLICY`, `UNSUPPORTED`, `INVALID_INPUT`, `STORAGE`, `FATAL`.
   - Chính sách xử lý:
     - `RATE_LIMIT` / `TRANSIENT`: retry có giới hạn (tối đa 3 lần, tôn trọng `Retry-After` / exponential backoff) trên **cùng tài khoản**.
     - `UNKNOWN_SUBMISSION` (timeout khi submit): chuyển `UNKNOWN_SUBMISSION`, không retry mù; cho phép người dùng bấm `Đối soát trạng thái` bằng `idempotency_key` / `provider_job_id`.
     - `POLICY` / `INVALID_INPUT` / `AUTH`: **không retry**; chuyển `FAILED` hoặc `BLOCKED`, hiển thị nguyên nhân tiếng Việt rõ ràng.
     - `QUOTA` / `AUTH` / `NO_PROVIDER`: đề xuất danh sách hành động thay thế hợp lệ (chọn provider/model khác đã cấu hình và đủ ngân sách, hoặc mở dự phòng **Google Flow Handoff + Import MP4**). Không tự chuyển ngầm sang nguồn đắt tiền hơn.

---

## 3. Thiết kế UX lát cắt MVP R1 (Dark Mode, tiếng Việt)

Tham chiếu bố cục 2 vùng của VEO3 Flow Studio (không sao chép tài nguyên bên thứ ba):
- **Thanh Sidebar trái**:
  - Hoạt động trong R1: `Tổng quan`, `Dự án`, `Video PRO`, `Tài khoản & Credit`, `Cài đặt`.
  - Hiển thị trạng thái chưa khả dụng (khóa kèm nhãn `R2`): `AI Director`, `Nhân vật`, `Tạo ảnh`, `Giọng AI`, `Thư viện`, `Editor`.
- **Màn hình `Video PRO` (trung tâm R1)**:
  - **Cột trái (Cấu hình & Điều khiển)**:
    - Chọn Dự án hiện hành, nhập Prompt, chọn ảnh tham chiếu (chỉ bật khi model hỗ trợ I2V).
    - Chọn **Provider → Model → Tài khoản** (hiển thị badge trạng thái thật: `API sẵn sàng`, `Thiếu API Key`, `Chỉ Handoff thủ công`).
    - Thông số clip: thời lượng, tỉ lệ khung hình, độ phân giải (render động theo `ModelCapability`, không hardcode).
    - Khối **Credit Guard**: hiển thị ước tính chi phí (`~$0.40 USD` hoặc `UNKNOWN`), ngân sách đã duyệt của project, nút xin cấp hạn mức (chỉ lưu local cap của người dùng, mặc định `0`).
    - Nút chính: `Tạo video qua API` (khóa kèm lý do nếu chưa có key hoặc ngân sách = `0`).
    - Khối dự phòng (đóng khung riêng): `Dự phòng thủ công: Mở Google Flow` + `Nhập file MP4 thật`.
  - **Cột phải (Hàng đợi, Lịch sử & Preview)**:
    - Danh sách job của dự án với trạng thái thật, thanh tiến độ khi đang poll, nút `Hủy` / `Đối soát` (cho `UNKNOWN_SUBMISSION`) / `Thử lại`.
    - Trình phát `<video controls>` đọc qua WebView2 virtual host an toàn `https://assets.ultimate.local/<relPath>`, kèm nhãn nguồn nổi bật (`Tạo qua API: <provider/model>` vs `Nhập thủ công (Handoff/Local)`).
    - Nút `Lưu / Xuất MP4...` mở hộp thoại Save của Windows để xuất bản sao MP4 ra thư mục người dùng chọn.

---

## 4. Schema SQLite & Migration (`v1`)

File DB mặc định: `%LOCALAPPDATA%\UltimateStudio\data\studio.db` (hoặc thư mục cấu hình được trong `Cài đặt`, ngoài repo Git). Bật `PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;`.

- `schema_migrations(version INTEGER PK, name TEXT, applied_at TEXT)`
- `projects(id TEXT PK, name TEXT, description TEXT, default_provider_id TEXT, default_account_id TEXT, created_at TEXT, updated_at TEXT)`
- `provider_configs(id TEXT PK, display_name TEXT, integration_mode TEXT, base_url TEXT, is_enabled INTEGER, catalog_version TEXT, updated_at TEXT)`
- `model_capabilities(id TEXT PK, provider_id TEXT FK, display_name TEXT, supports_t2v INTEGER, supports_i2v INTEGER, supported_durations_json TEXT, supported_ratios_json TEXT, supported_resolutions_json TEXT, supports_audio INTEGER, pricing_unit TEXT, estimated_unit_price REAL, quota_scope TEXT, last_verified TEXT, doc_url TEXT)`
- `account_references(id TEXT PK, provider_id TEXT FK, label TEXT, auth_type TEXT, secret_ref TEXT, status TEXT, scope_note TEXT, created_at TEXT, updated_at TEXT)`
- `budget_policies(project_id TEXT PK FK, mode TEXT, approved_limit_usd REAL, allow_unknown_cost INTEGER, updated_at TEXT)`
- `budget_ledger(id TEXT PK, project_id TEXT FK, job_id TEXT, entry_type TEXT, amount REAL, unit TEXT, note TEXT, created_at TEXT)` (`RESERVE`, `COMMIT`, `RELEASE`, `LIMIT_CHANGE`)
- `jobs(id TEXT PK, project_id TEXT FK, provider_id TEXT, model_id TEXT, account_id TEXT, origin_type TEXT, status TEXT, idempotency_key TEXT UNIQUE, request_fingerprint TEXT, prompt TEXT, input_image_path TEXT, params_json TEXT, provider_job_id TEXT, estimated_cost REAL, actual_cost REAL, cost_unit TEXT, error_category TEXT, error_message TEXT, asset_id TEXT, created_at TEXT, updated_at TEXT)`
- `assets(id TEXT PK, project_id TEXT FK, job_id TEXT, origin_type TEXT, file_path TEXT, sha256 TEXT, size_bytes INTEGER, mime_type TEXT, metadata_json TEXT, created_at TEXT)`
- `checkpoints(id TEXT PK, project_id TEXT FK, job_id TEXT, step TEXT, payload_json TEXT, created_at TEXT)`

---

## 5. Bảo mật, Recovery, Test Plan & Rollback

### 5.1 Bảo mật
- **Secret Store**: API key / token JSON chỉ mã hóa bằng `ProtectedData.Protect(..., CurrentUser)` lưu tại `%LOCALAPPDATA%\UltimateStudio\secrets\<accountId>.bin`. Không bao giờ gửi secret sang WebView2 JS, không lưu vào SQLite, không ghi vào log.
- **IPC Allowlist**: WebView2 chỉ chấp nhận các `action` khai báo trong `IpcAction` enum; mọi đường dẫn file truyền lên phải qua `Path.GetFullPath` và xác thực không vượt khỏi thư mục được phép hoặc phải đi qua `OpenFileDialog`/`SaveFileDialog` của native WPF. Chặn `window.open` tùy ý (chỉ mở URL HTTPS trong allowlist như `https://labs.google/fx/tools/flow` qua `Process.Start(UseShellExecute = true)`).
- **Log Redaction**: Regex tự động che `AIza[0-9A-Za-z\-_]+`, `Bearer\s+[^\s]+`, chuỗi sau `api_key=`, `token=`, `secret=`.

### 5.2 State Machine & Recovery
- `DRAFT → READY → QUEUED → RUNNING → COMPLETED`
- Nhánh lỗi/chờ: `WAITING`, `RETRYING`, `FAILED`, `BLOCKED`, `CANCELLED`, `RECOVERING`, `UNKNOWN_SUBMISSION`.
- Mọi chuyển trạng thái ghi SQLite + `checkpoints` trước khi tiến hành bước kế tiếp. Restart khi đang `RUNNING` tự chuyển `RECOVERING` → gọi `GetStatusAsync` đối soát nếu adapter hỗ trợ, hoặc chuyển `UNKNOWN_SUBMISSION` chờ người dùng xác nhận.

### 5.3 Kế hoạch kiểm thử (chuẩn bị cho `ULT-004` / `ULT-005`)
1. **Unit & Integration (`UltimateStudio.Tests`)**:
   - Nạp `ProviderRegistry` từ JSON (thêm/tắt provider không sửa code core).
   - Mã hóa/giải mã DPAPI + kiểm tra redaction log.
   - Credit Guard: chặn khi budget = `0`, chặn song song vượt ngân sách, hoàn trả reservation khi job fail/cancel.
   - State machine + crash recovery: mô phỏng crash ở `RUNNING` → reconcile; timeout submit → `UNKNOWN_SUBMISSION`.
   - Fault injection trên adapter giả lập trong test (`AUTH`, `QUOTA`, `RATE_LIMIT`, `POLICY`, `STORAGE`) → kiểm tra Fallback Router đề xuất đúng hướng, không xoay vòng tài khoản.
   - Import MP4 thật: kiểm tra file hợp lệ, SHA-256, `origin = IMPORTED_*`, từ chối file giả/rỗng.
   - Migration SQLite v1 & backup/rollback.
2. **UI Desktop thực tế**:
   - Build và mở `UltimateStudio.App.exe` trên Windows 11, kiểm tra không mở cửa sổ CMD phụ, RAM sử dụng hợp lý, chuyển tab Sidebar, tạo dự án, thêm/xóa tài khoản (lưu DPAPI), kiểm tra nút API bị chặn đúng khi budget = `0`, chạy luồng Handoff + Import MP4 thật, phát preview `<video>`, xuất MP4, đóng và mở lại app vẫn giữ nguyên dự án và clip.

### 5.4 Rollback
- Trước mỗi migration DB, tự sao lưu `studio.db` sang `studio.db.bak.v<N>`.
- Checkpoint Git local sau mỗi gate (`ULT-003`, `ULT-004`, `ULT-005`); có thể quay về tag/commit trước đó mà không mất dữ liệu người dùng tại `%LOCALAPPDATA%\UltimateStudio`.

---

## 6. Gate Check ULT-003
- [x] Chốt stack nhẹ RAM (`.NET 9 WPF + WebView2 + SQLite + DPAPI`) phù hợp cấu hình Windows thực tế.
- [x] Thiết kế tách biệt 5 module (`Provider Adapter`, `Account Manager`, `Credit Manager`, `Production Engine`, `Fallback Router`), không hardcode nguồn AI.
- [x] Đảm bảo ít nhất một lộ trình API thật khả thi (`gemini_omni`, `vertex_veo`, `minimax_hailuo`, `kling_ai`) cùng luồng dự phòng Google Flow Handoff + Import MP4 được phân biệt trung thực.
- [x] Thiết kế đầy đủ schema, security, state machine, recovery, test plan và rollback.
