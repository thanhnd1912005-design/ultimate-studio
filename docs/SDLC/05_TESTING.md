# 5. Testing — ULT-017 & ULT-020: AI Connectivity & Creator Production

- **Ngày cập nhật**: `2026-12-11`
- **Chi phí thực tế**: `0 USD`

| Test ID | Nội dung kiểm thử | Loại | Kết quả | Bằng chứng / Ghi chú |
|---|---|---|---|---|
| UT-01..19 | Bộ test R1 + P0 (Registry, DPAPI, LogRedactor, SQLite v1–v3, Budget Concurrency, Fault Injection, Credit `FREE_QUOTA`, Model Center persistence, Flash-Lite/TTS/FLUX fault injection) | Unit / Integration / Fault Injection | **PASS (19/19)** | `dotnet test` (HTTP cloud dùng fault-injection handler) |
| UT-20 | `AuditFixes_DeprecatedFlashLiteDisabled_FluxDropsSeed_VertexEncodesFrames` | Unit / Contract | **PASS** | Xác minh fix `3.1-flash-lite-preview` Deprecated, bỏ `seed` FLUX, encode frames Vertex |
| UT-21 | `SmartCreditPolicyNeverFallbacksFromFreeToPaidAtZeroBudgetAndHandlesCancelAndErrors` | Integration | **PASS** | Chặn fallback Free→Paid ở `$0`, test 401/403/404/429/503, cancel giải phóng reserved |
| UT-22 | `ComedyDemoProjectCreatesConsistentCharactersScenesAndPersistsAcrossRestart` | Integration | **PASS** | Demo 9:16, 36s, 2 Character Profiles, 6 cảnh lưu bền vững qua restart |
| UT-23 | `RealFfmpegAndFfprobeConcatTrimMixAudioBurnSubtitlesAndVerifyOutput` | **REAL Local E2E** | **PASS** | Chạy `ffmpeg.exe` & `ffprobe.exe` thật trên fixture hợp lệ: nối 2 clip, trim, trộn voice+BGM, burn SRT, probe H.264/AAC 720×1280 (~3s) |
| UT-24 | `GoogleDiscovery_SyncsModels_DetectsNewAndDeprecated_PersistsAcrossRestart` | Fault Injection / Storage | **PASS** | Mock HTTP `/v1beta/models`: phân loại `AdapterSupported`, `Discovered` mới, `Deprecated`, lưu SQLite v4 qua restart |
| UT-25 | `GoogleDiscovery_InvalidApiKey401_FailsSafelyAndRedactsSecret` | Fault Injection / Security | **PASS** | HTTP 401 trả lỗi rõ ràng và che bí mật API key |
| UT-26 | `ProductionEngine_RejectsUnsupportedAdapterAndDeprecatedModels` | Policy / Guard | **PASS** | Chặn `gemini-nano-banana-3` (`AdapterSupported=false`) & `gemini-3.1-flash-lite-preview` (`Deprecated`) |
| UT-27 | `SmartRouter_EnforcesFreeModeAtZeroBudget_HandlesQuotaAndEntitlement_NoPaidFallback` | Policy / Fault Injection | **PASS** | `FREE_MODE` ở `$0` chọn `gemini-3.8-flash`, kiểm tra quota & entitlement, không fallback sang `gemini-3.8-pro` / trả phí |
| UT-28 | `SmartCreditEstimator_AndThreeGoogleChannels_WorkIndependentlyWithoutArbitraryConversion` | Policy / Storage | **PASS** | Lưu 3 kênh Google độc lập, bền vững `RoutingMode`, ước tính 4 phương án chi phí tách đơn vị |
| UT-29 | `FlowHandoffBundle_AndPerSceneMp4Import_DetectsRatioMismatchAndSupportsRegen` | **REAL Local FFprobe** | **PASS** | Gom Character Bible + 6 cảnh, phát hiện sai tỉ lệ 16:9→9:16 qua `ffprobe`, ghi đè riêng từng cảnh |
| UI-P0-DBG | `UltimateStudio.exe --verify-ui` (Debug) | Desktop UI thực tế | **PASS** | `tmp/ult017-dbg-verify.json` (`ffmpegAvailable: true`, `ffprobeAvailable: true`) |
| UI-P0-REL | `release/p0-ai-integration/UltimateStudio.exe --verify-ui` (Release `0.2.4-p0`) | Release UI + RAM | **PASS** | `tmp/ult017-rel-verify.json`, Peak `623.5 MB WS / 349.4 MB Priv`, `0` residuals, 8 ảnh `tmp/screenshots/*.png` (gồm `creator.png`) |
| PERF-017 | `--benchmark` + đo idle `65s` / hệ thống (`0.2.3-p0`) | Performance & Memory | **PASS** | [PERFORMANCE_AUDIT.md](../PERFORMANCE_AUDIT.md): Idle `194.5 MB WS`, 30 switches `GC Heap = 3.4 MB`, `0` residuals |
| UT-30 | `ProductionTemplates_DefaultSeedDuplicateEditDeleteAndCustomDurationOver30sWork` | Template / Storage v5 | **PASS** | Tạo/nhân bản/sửa/xóa template, thời lượng `150s` (>30s), bảo vệ built-in |
| UT-31 | `WorkflowOrchestrator_ReviewModeCheckpoints_ResumeAcrossRestart_HandlesMissingProvidersWithoutFakeAi` | Orchestrator / Persistence | **PASS** | Tạm dừng Review → restart SQLite → Resume; báo thiếu key và `Blocked` hợp lệ ở `$0` |
| UT-32 | `CreatorCore_HaiChoQueDemo_ImportsExternalAssets_RunsAutoMode_ExportsRealMp4ViaFfprobe` | **REAL Local E2E** | **PASS** | Template Hài chó quê + nhập kịch bản/PNG/WAV/MP4 thật → FFmpeg H.264/AAC `720x1280` + `FFprobe` |
| UT-33 | `WorkflowOrchestrator_CancelAndRetry_RespectZeroUsdBudget` | Orchestrator / Policy | **PASS** | Hủy & Retry giữ `$0` |
| UT-34 | `McpStdioProcess_HandshakeDiscover9Tools_Create45sComedyAndPersistAcrossRestart` | **REAL STDIO MCP** | **PASS** | Chạy `UltimateStudio.Mcp.exe`, `initialize` + `tools/list` (9 tools), chặn tool lạ, lưu plan 45s `Cậu Vàng vay tiền Mực Lì`, Desktop đọc lại từ SQLite WAL, không lộ secret DPAPI |
| UT-35 | `McpTools_ValidateInputs_GuardPathTraversal_DuplicateJobs_AndFreeMode` | Security / Guard | **PASS** | Chặn path traversal `..` & ngoài thư mục cho phép trên `export_video`, chặn gửi trùng job active, bảo vệ `FREE_MODE` `$0` |
| UT-36 | `UnifiedScriptSourceSwitching_PreservesCompletedAssets_AndConcurrentSqliteWorks` | Orchestrator / Concurrency | **PASS** | Chuyển đổi `Auto ↔ Codex ↔ Manual ↔ GeminiApi` bảo toàn asset đã import và đọc/ghi SQLite đồng thời giữa Desktop & MCP |
| UT-37 | `CodexPlan_WithRealFfmpegClip_RunsAutoEditorAndExportViaMcp` | **REAL Local FFmpeg via MCP** | **PASS** | Plan Codex 9:16 → nạp clip/WAV thật → `export_video` xuất MP4 H.264 720×1280 kiểm tra bằng `FFprobe` |
| UI-P0-025 | `release/p0-ai-integration/UltimateStudio.exe --verify-ui` & `--benchmark` (`0.2.5-p0`) | Release UI + RAM | **PASS** | `scriptSourceOptionsCount=4`, `codexPanelRendered=true`, 8 screenshots; Desktop `165.1→173.8 MB WS`; MCP STDIO `53.5–54.7 MB WS / 14.9–15.1 MB Priv`; `0` residuals |
| LIVE-CODEX | Chạy live `codex-cli 0.177.1` đăng nhập ChatGPT gọi MCP `ultimate_studio` tạo kịch bản & lưu DB (`list_templates`, `create_project`, `save_production_plan`, `estimate_cost`, `get_project_status`) | **REAL Live Codex Client** | **PASS** | `Logged in using ChatGPT`, `codex mcp list` = `enabled`, `codex exec --trust --approve-for-me --json` (thread `01a26616-4757-7600-a49a-454ae2e10925`) tự viết kịch bản & tạo `proj-d483139ea` (6 cảnh / 36s / 9:16 / 2 nhân vật / `$0` Free Assisted) |
| LIVE-FREE-AI | Chạy live Google Account Discovery, `Gemini 3.8 Flash`, `Gemini 3.8 Flash TTS`, `Cloudflare FLUX.1 Schnell` | Live Cloud API (`$0`) | **NOT_RUN_LIVE (UNCONFIGURED)** | Thiếu API key người dùng nhập trong DPAPI store (`studio.db` chưa có tài khoản) |
| LIVE-VIDEO-AI | Chạy live AI Video (`Gemini Omni` / `MiniMax` / `Vertex Veo` / `Kling`) | Live Cloud API (Paid) | **BLOCKED / NOT_RUN_LIVE** | Ngân sách = `0 USD` và chưa có API key trả phí |
| HW-P1-SURVEY | Khảo sát phần cứng CPU/GPU/VRAM/RAM/Disk D/CUDA/Python phục vụ `ULT-018` | System Probe (`REAL`) | **PASS** | Đã ghi đầy đủ vào [P1_READINESS.md](../P1_READINESS.md); không tải weights P1 |
| UAT-017 | Người dùng mở app, thao tác thực tế, sản xuất demo & xác nhận nghiệm thu | UAT | **NOT RUN** | Chuẩn bị mở `release/p0-ai-integration/UltimateStudio.exe` (`0.2.5-p0`) |
