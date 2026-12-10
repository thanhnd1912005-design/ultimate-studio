# 5. Testing — ULT-005 (Kết quả kiểm thử ban đầu sau ULT-004)

- **Ngày kiểm thử**: `2026-12-10`
- **Chi phí phát sinh**: `0 USD` (chưa gọi API tạo video trả phí thật).

| Test ID | Mô tả kiểm thử | Loại | Kết quả | Bằng chứng / Ghi chú |
|---|---|---|---|---|
| UT-01..03 | `ProviderRegistryTests`: nạp catalog ngoài, thêm provider JSON động không sửa code core, Google Flow chặn direct submit | Unit | **PASS** | `dotnet test` (3/3) |
| UT-04..06 | `SecurityAndStorageTests`: mã hóa DPAPI không lộ plaintext, `LogRedactor`, SQLite persistence qua restart & IPC allowlist | Integration | **PASS** | `dotnet test` (3/3) |
| UT-07..08 | `CreditGuardAndConcurrencyTests`: chặn gửi mạng khi budget `$0`, giữ chỗ song song nguyên tử chống overspend, hoàn trả khi release | Integration | **PASS** | `dotnet test` (2/2) |
| UT-09..13 | `ProductionEngineAndFallbackTests`: mô phỏng API success + commit cost, timeout → `UnknownSubmission` không gửi trùng, policy error không retry + fallback recommendations, import/export MP4 thật phân biệt `ImportedHandoff`, startup reconcile sau crash | Fault-injection / Integration | **PASS** | `dotnet test` (5/5, dùng HTTP handler mô phỏng trong test) |
| UI-01 | Khởi chạy `UltimateStudio.exe` thật trên Windows 11 + WebView2 `158.0.4370.61`: kiểm tra sidebar R1/R2, credit guard khóa ở `$0 Free`, tạo dự án, lưu tài khoản DPAPI, cập nhật hạn mức `$1.00`, mở khóa nút submit | Desktop UI thực tế | **PASS** | `tmp/ui-verify.json` (tạo tự động từ `MainWindow.RunUiSelfVerificationAsync`) |
| E2E-LIVE | Gửi request tạo video thật tới `gemini-omni-1.2-flash` / `MiniMax-H3` / `Vertex Veo` và tải MP4 từ cloud | Live Cloud API | **NOT RUN (BLOCKED)** | Chưa có API key thật và chưa duyệt ngân sách POC |
| UAT-01 | Người dùng mở app, thao tác thực tế (import MP4 hoặc tạo clip thật) và xác nhận nghiệm thu | UAT | **NOT RUN** | Chờ người dùng trực tiếp kiểm tra & xác nhận |
