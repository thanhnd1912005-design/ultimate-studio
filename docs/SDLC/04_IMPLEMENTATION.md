# 4. Implementation — ULT-004

- **Trạng thái**: **DONE** (`2026-12-10`)
- **Phạm vi thực hiện**: Xây dựng ứng dụng Windows Desktop `.NET 9 WPF + WebView2` theo đúng kiến trúc modular 5 thành phần đã chốt ở [03_DESIGN.md](03_DESIGN.md).

---

## 1. Cấu trúc mã nguồn đã tạo
- [UltimateStudio.sln](../../UltimateStudio.sln) & [NuGet.Config](../../NuGet.Config)
- **Core (`src/UltimateStudio.Core/`)**:
  - `Models/Enums.cs`, `Models/DomainModels.cs`
  - `Contracts/Interfaces.cs`
  - `Services/CreditManager.cs` (giữ chỗ nguyên tử, chặn mặc định ở `$0 FREE`, ledger tách đơn vị)
  - `Services/AccountManager.cs` (đa tài khoản/provider, tham chiếu DPAPI, không xoay vòng né quota)
  - `Services/FallbackRouter.cs` & `Services/HttpFailureClassifier.cs` (phân loại lỗi, retry có giới hạn trên cùng tài khoản, đề xuất chuyển nguồn độc lập hoặc Handoff + Import)
  - `Services/ProductionEngine.cs` (state machine, persist-before-submit, reconcile khi khởi động lại, Handoff package, Import MP4 thật kèm SHA-256)
  - `Services/LogRedactor.cs` (che Google API keys, Bearer tokens, secret params)
- **Providers (`src/UltimateStudio.Providers/`)**:
  - `providers.catalog.json` (cấu hình ngoài, không hardcode nguồn AI)
  - `ProviderRegistry.cs`, `HttpProviderHelper.cs`
  - `Adapters/GeminiOmniAdapter.cs`, `Adapters/MiniMaxVideoAdapter.cs`, `Adapters/VertexVeoAdapter.cs`, `Adapters/KlingVideoAdapter.cs` (`DirectApi`)
  - `Adapters/GoogleFlowHandoffAdapter.cs` (`HandoffOnly` dự phòng)
- **Storage (`src/UltimateStudio.Storage/`)**:
  - `SqliteStudioRepository.cs` (migration v1, `BEGIN IMMEDIATE` cho budget reservation, lưu project/job/asset/ledger/checkpoint)
  - `DpapiSecretStore.cs` (mã hóa `ProtectedData` CurrentUser)
  - `RedactedStudioLogger.cs`
- **Desktop App (`src/UltimateStudio.App/`)**:
  - `StudioRuntime.cs`, `IpcDispatcher.cs` (IPC allowlist nghiêm ngặt, native Open/Save dialogs)
  - `App.xaml`, `MainWindow.xaml`, `MainWindow.xaml.cs` (WPF + Edge WebView2 virtual host `app.ultimate.local` & `assets.ultimate.local`, chế độ `--verify-ui`)
  - `wwwroot/index.html`, `wwwroot/styles.css`, `wwwroot/app.js` (giao diện dark mode tiếng Việt)
- **Tests (`tests/UltimateStudio.Tests/`)**:
  - `ProviderRegistryTests.cs`, `SecurityAndStorageTests.cs`, `CreditGuardAndConcurrencyTests.cs`, `ProductionEngineAndFallbackTests.cs`

---

## 2. Phân loại trạng thái chức năng (Trung thực)

| Chức năng | Trạng thái | Ghi chú chi tiết |
|---|---|---|
| Desktop shell WPF + WebView2, đóng mở, SQLite persistence | **REAL** | Mở app trực tiếp (`UltimateStudio.exe`), không cần CMD/trình duyệt thủ công |
| Registry đa provider/model đọc từ JSON ngoài | **REAL** | Không hardcode trong core; hỗ trợ Gemini Omni, MiniMax H3, Vertex Veo 3.1, Kling AI, Google Flow Handoff |
| Account Manager + DPAPI Secret Store | **REAL** | Mã hóa per-user trên Windows; SQLite chỉ lưu `secret_ref`, IPC không lộ secret |
| Credit Guard & Budget Ledger nguyên tử | **REAL** | Mặc định `$0 FREE`; kiểm tra concurrency `BEGIN IMMEDIATE` ngăn vượt hạn mức |
| Adapter HTTP cho `gemini_omni`, `minimax_hailuo`, `vertex_veo`, `kling_ai` | **REAL (Code) / NOT TESTED LIVE** | Đã triển khai client HTTP thật và test bằng fault injection; chưa gọi endpoint trả phí thật vì ngân sách = `0` và chưa có key thật |
| Dự phòng Google Flow Handoff + Import MP4 thật + Preview + Export MP4 | **REAL (FALLBACK)** | Mở Flow trình duyệt + nhập MP4 thật, tính SHA-256, gắn nhãn `IMPORTED_HANDOFF`, phát `<video>` và xuất MP4; **không** tuyên bố là tạo tự động |
| AI Director, Nhân vật, Tạo ảnh, Giọng AI, Auto Editor FFmpeg | **NOT IMPLEMENTED (R2+)** | Bị khóa rõ ràng trên Sidebar với nhãn `R2` |

---

## 3. Lệnh build & test đã chạy sau chỉnh sửa cuối
- Build & Test toàn solution:
  `dotnet test "D:\Ultimate Studio\UltimateStudio.sln" --no-restore --disable-build-servers -m:1 /p:UseSharedCompilation=false --verbosity normal` → **13/13 PASS, 0 Warning, 0 Error**.
- Kiểm thử Desktop UI thật:
  `UltimateStudio.exe --verify-ui="D:\Ultimate Studio\tmp\ui-verify.json"` (với `ULTIMATE_STUDIO_DATA_DIR` cách ly) → WebView2 nạp thành công, verify 5 providers, nút API bị khóa ở `$0 Free`, tạo project + lưu tài khoản DPAPI + cập nhật budget `$1.00` → mở khóa nút gửi API và tính ước lượng `$0.24 USD` cho `MiniMax-H3-Highspeed`.
