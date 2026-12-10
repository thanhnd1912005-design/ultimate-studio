# 5. Testing — ULT-017: P0 Live Integration & Acceptance

- **Ngày cập nhật**: `2026-12-10`
- **Chi phí thực tế**: `0 USD`

| Test ID | Nội dung kiểm thử | Loại | Kết quả | Bằng chứng / Ghi chú |
|---|---|---|---|---|
| UT-01..19 | Bộ test R1 + P0 (Registry, DPAPI, LogRedactor, SQLite v1–v3, Budget Concurrency, Fault Injection, Credit `FREE_QUOTA`, Model Center persistence, Flash-Lite/TTS/FLUX fault injection) | Unit / Integration / Fault Injection | **PASS (19/19)** | `dotnet test` (HTTP cloud dùng fault-injection handler) |
| UT-20 | `AuditFixes_DeprecatedFlashLiteDisabled_FluxDropsSeed_VertexEncodesFrames` | Unit / Contract | **PASS** | Xác minh fix `3.1-flash-lite-preview` Deprecated, bỏ `seed` FLUX, encode frames Vertex |
| UT-21 | `SmartCreditPolicyNeverFallbacksFromFreeToPaidAtZeroBudgetAndHandlesCancelAndErrors` | Integration | **PASS** | Chặn fallback Free→Paid ở `$0`, test 401/403/404/429/503, cancel giải phóng reserved |
| UT-22 | `ComedyDemoProjectCreatesConsistentCharactersScenesAndPersistsAcrossRestart` | Integration | **PASS** | Demo 9:16, 36s, 2 Character Profiles, 6 cảnh lưu bền vững qua restart |
| UT-23 | `RealFfmpegAndFfprobeConcatTrimMixAudioBurnSubtitlesAndVerifyOutput` | **REAL Local E2E** | **PASS** | Chạy `ffmpeg.exe` & `ffprobe.exe` thật trên fixture hợp lệ: nối 2 clip, trim, trộn voice+BGM, burn SRT, probe H.264/AAC 720×1280 (~3s) |
| UI-P0-DBG | `UltimateStudio.exe --verify-ui` (Debug) | Desktop UI thực tế | **PASS** | `tmp/ult017-dbg-verify.json` (`ffmpegAvailable: true`, `ffprobeAvailable: true`) |
| UI-P0-REL | `release/p0-ai-integration/UltimateStudio.exe --verify-ui` (Release `0.2.1-p0`) | Release UI + Screenshots | **PASS** | `tmp/ult017-rel-verify.json`, 7 ảnh `tmp/screenshots/*.png` |
| LIVE-FREE-AI | Chạy live `Gemini 3.1 Flash-Lite`, `Gemini 3.8 Flash TTS`, `Cloudflare FLUX.1 Schnell` | Live Cloud API (`$0`) | **NOT_RUN_LIVE (UNCONFIGURED)** | Thiếu API key người dùng nhập trong DPAPI store |
| LIVE-VIDEO-AI | Chạy live AI Video (`Gemini Omni` / `MiniMax` / `Vertex Veo` / `Kling`) | Live Cloud API (Paid) | **BLOCKED / NOT_RUN_LIVE** | Ngân sách = `0 USD` và chưa có API key trả phí |
| UAT-017 | Người dùng mở app, thao tác thực tế & xác nhận nghiệm thu | UAT | **NOT RUN** | Đang mở app để người dùng trải nghiệm |
