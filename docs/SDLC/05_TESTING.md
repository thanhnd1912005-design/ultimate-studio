# 5. Testing — ULT-005 (R1 Limited Preview)

- **Trạng thái**: **DONE (R1 Limited Preview)** (`2026-12-10`)
- **Chi phí phát sinh**: `0 USD` (không gọi API tạo video trả phí thật).

| Test ID | Mô tả kiểm thử | Loại | Kết quả | Bằng chứng / Ghi chú |
|---|---|---|---|---|
| UT-01..03 | `ProviderRegistryTests`: nạp catalog ngoài, thêm provider JSON động không sửa code core, Google Flow chặn direct submit | Unit | **PASS** | `dotnet test` (3/3) |
| UT-04..06 | `SecurityAndStorageTests`: mã hóa DPAPI không lộ plaintext, `LogRedactor`, SQLite persistence qua restart & IPC allowlist | Integration | **PASS** | `dotnet test` (3/3) |
| UT-07..08 | `CreditGuardAndConcurrencyTests`: chặn gửi mạng khi budget `$0`, giữ chỗ song song nguyên tử chống overspend, hoàn trả khi release | Integration | **PASS** | `dotnet test` (2/2) |
| UT-09..13 | `ProductionEngineAndFallbackTests`: mô phỏng API success + commit cost, timeout → `UnknownSubmission`, policy error không retry + fallback, import/export MP4 thật, startup reconcile | Fault-injection / Integration | **PASS** | `dotnet test` (5/5, HTTP handler mô phỏng trong test) |
| UI-01 | Smoke test bản Debug `UltimateStudio.exe --verify-ui` trên Windows 11 + WebView2 `158.0.4370.61` | Desktop UI thực tế | **PASS** | `tmp/ui-verify.json` |
| REL-01 | Smoke test bản Release publish `release/r1-limited-preview/UltimateStudio.exe --verify-ui` | Release Binary UI | **PASS** | `tmp/release-ui-verify.json` |
| E2E-LIVE | Gửi request tạo video thật tới cloud API trả phí và tải MP4 | Live Cloud API | **NOT_RUN_LIVE (BLOCKED)** | Chưa có API key thật và ngân sách POC được duyệt |
| UAT-01 | Người dùng mở app, thao tác thực tế và xác nhận nghiệm thu | UAT | **NOT RUN** | Chờ người dùng trực tiếp xác nhận |
