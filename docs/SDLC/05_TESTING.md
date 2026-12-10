# 5. Testing — Tổng hợp R1 & P0 AI Model Integration

- **Ngày cập nhật**: `2026-12-10`
- **Chi phí phát sinh**: `0 USD`

| Test ID | Nội dung kiểm thử | Loại | Kết quả | Ghi chú |
|---|---|---|---|---|
| UT-01..13 | R1 Core, Registry, DPAPI, Redaction, SQLite v1, Budget Concurrency, Fault Injection Video, Crash Reconcile, Import/Export MP4 | Unit / Integration / Fault Injection | **PASS (13/13)** | Chạy lại sau chỉnh sửa cuối |
| UT-14 | `SmartCreditManagerAllowsFreeQuotaAtZeroBudgetButBlocksPaidApi` | Integration | **PASS** | `FREE_QUOTA` chạy ở `$0`, `PAID_API` bị chặn |
| UT-15 | `ModelCenterPersistsCustomModelsAndStageRoutingAcrossRestart` | Integration | **PASS** | Lưu model + default + fallback routing qua restart |
| UT-16 | `GeminiFlashLiteGeneratesStructuredScenesAtZeroUsdBudget` | Fault Injection | **PASS** | Parse JSON phân cảnh & lưu `script_scenes` |
| UT-17 | `GeminiTtsWrapsPcmIntoValidWavAndRejectsDeprecatedLegacyModel` | Fault Injection | **PASS** | Chặn `3.1-flash-tts-preview`, tạo WAV RIFF chuẩn từ `3.8-flash-tts` |
| UT-18 | `CloudflareFluxGeneratesImageAssetAtZeroUsdBudget` | Fault Injection | **PASS** | Verify endpoint Account ID & lưu ảnh `.jpg` |
| UT-19 | `AutoEditorStageValidatesFfmpegAndCreatesLocalEditedMp4Asset` | Integration (Stub FFmpeg) | **PASS** | Verify asset `LocalEdited` |
| UI-P0-DBG | `UltimateStudio.exe --verify-ui` (Debug) | Desktop UI thực tế | **PASS** | Nạp 15 models, tạo model & project, DPAPI, budget, 10 view P0 |
| UI-P0-REL | `release/p0-ai-integration/UltimateStudio.exe --verify-ui` (Release) | Release Binary UI | **PASS** | Xác minh bản đóng gói chạy độc lập |
| LIVE-CLOUD | Test tạo kịch bản, giọng, ảnh, video thật trên Google AI Studio / Cloudflare / MiniMax / Vertex | Live Cloud API | **NOT_RUN_LIVE (UNCONFIGURED)** | Chưa có API key từ người dùng |
| LIVE-FFMPEG | Ghép & xuất MP4 thật bằng `ffmpeg.exe` trên Windows | Live Local CLI | **UNAVAILABLE** | Máy chưa cài `ffmpeg.exe` |
| UAT-P0 | Người dùng mở app trải nghiệm & xác nhận nghiệm thu | UAT | **NOT RUN** | Chuẩn bị mở app cho người dùng |
