# Trạng thái dự án

- **Ngày cập nhật**: 2026-12-14
- **Workspace**: `D:\Ultimate Studio` (Git độc lập, không liên hệ project cũ)
- **Phase hiện tại**:
  - `ULT-017` — P0 Live Integration & Acceptance (`IN_PROGRESS`; live cloud acceptance đang `BLOCKED` do thiếu Google AI Studio API Key & UAT; chưa mở `ULT-018`; giữ nguyên tiêu chí demo 36 giây cho `ULT-017`).
  - `ULT-019` — Creator Core MVP (`DONE (Technical)`).
  - `ULT-020` — MCP Gateway & AI Source Routing (**DONE** — tùy chọn mở rộng).
  - `ULT-021` — Gemini-First Direct API Architecture (`DONE (Technical)` — D016, học hỏi kỹ thuật từ `CalmNguyen/video-ai-tools`: 1 Gemini Key DPAPI cho Script + TTS, không bắt buộc Codex/Cloudflare/MCP, SQLite v6 `ai_response_cache` + `provider_usage_stats`, retry backoff + phục hồi JSON, multi-voice WAV + sidecar SRT).
- **Bản phát hành mới nhất**: `D:\Ultimate Studio\release\p0-ai-integration\UltimateStudio.exe` + `UltimateStudio.Mcp.exe` (`0.2.6-p0`)
- **Ngân sách phát sinh được duyệt**: `0 USD` (mặc định; `FREE_MODE` chặn fallback trả phí, chỉ cho phép `FREE_QUOTA`, `LOCAL`, `HANDOFF`)
- **Kết quả thực tế đã đạt trong ULT-017**:
  - **Audit P0 Catalog & Google AI Ecosystem**: đối chiếu 25 model Google (xem [GOOGLE_AI_ECOSYSTEM.md](GOOGLE_AI_ECOSYSTEM.md) và [GOOGLE_MODEL_MATRIX.md](GOOGLE_MODEL_MATRIX.md)); bổ sung `gemini-3.8-flash`, `gemini-3.5-flash-lite`, `gemma-4-31b-it`, `gemma-4-26b-a4b-it`, `gemini-3.8-pro`, phân tách 13 nhóm chức năng trong Model Center, ghi rõ các model P1/P2 (`Nano Banana`, `Imagen 4`, `Transcribe`, `Live`, `Lyria`, `Gemma local`) ở trạng thái `NOT_IMPLEMENTED`.
  - **Account Discovery & 3 kênh Google độc lập**: hoàn thiện `GoogleAccountDiscoveryService` (`GET /v1beta/models`, 0 token), phân biệt `GoogleAiStudioApi`, `GoogleFlowSubscription`, `GoogleCloudVertexAi`, lưu SQLite v4 (`account_discovered_models`, backup `studio.db.bak.v3`).
  - **Smart Model Router & Credit Estimator**: chế độ `FREE_MODE` (mặc định) / `BALANCED_MODE` / `QUALITY_MODE`, tách biệt đơn vị (`USD`, `API_TOKENS`, `FLOW_CREDITS`, `LOCAL_COMPUTE`), ước tính 4 phương án chi phí và cảnh báo rõ chưa có video AI API miễn phí.
  - **Google Flow Assisted Production Handoff**: gom `Character Bible` + từng `Scene Prompt`, Import MP4 gán đúng Scene, kiểm tra tỉ lệ qua `ffprobe` (cảnh báo lệch 16:9 ↔ 9:16), hỗ trợ Import/tạo lại từng cảnh.
  - **FFmpeg & FFprobe Local**: Đã cài tại `%LOCALAPPDATA%\UltimateStudio\tools\ffmpeg\` (`ffmpeg.exe` + `ffprobe.exe`, `libx264`, `aac`, `filter:subtitles`) và kiểm thử render MP4 thật.
  - **Khảo sát phần cứng P1 ([P1_READINESS.md](P1_READINESS.md))**: i5-12450HX, RTX 3050 6GB VRAM (Driver `581.86`, 6002 MiB free), 12 GB RAM (~2.30 GiB trống), ổ `D:` trống `135.85 GiB`, Python `3.14.10`; khả thi chạy local gọn nhẹ (`Faster Whisper`), hạn chế `Gemma/ComfyUI` do RAM, giữ Cloud-first cho video.
  - **Performance & Memory Audit ([PERFORMANCE_AUDIT.md](PERFORMANCE_AUDIT.md))**: Nguyên nhân hệ thống dùng `9.41 / 11.71 GiB` là trình duyệt `browser.exe` (`3.56 GB` WS) + app người dùng + Windows `Memory Compression` (`1.02 GB`). Sau tối ưu WebView2 `MemoryUsageTargetLevel.Low`, lazy view rendering, giải phóng media buffer, bounded DOM list và `SemaphoreSlim(1,1)` cho FFmpeg: Idle WS giảm từ `567.5 MB` (1m) xuống `194.5 MB` (65s); Peak thông thường `576.2 MB` WS (`328.2 MB` Priv); 30 lượt chuyển màn hình giữ nguyên `GC Heap = 3.4 MB`; `0` process tồn dư sau đóng app.
  - **Automated Tests, Gemini-First & UI Verify (`0.2.6-p0`)**: `dotnet test` **40/40 PASS** (`0 Warning, 0 Error` Debug; bổ sung `GeminiFirstArchitectureTests` kiểm thử 1-key DPAPI `SaveGeminiUnifiedKeyAsync`, SHA-256 cache hit `0 token`, `usageMetadata` stats, retry 503 + Free Tier intra-account fallback trên 429 không nhảy sang Paid ở `$0`, multi-voice WAV + sidecar `.srt` không cần Codex/Cloudflare). Release `--verify-ui` `Exit=0` (gồm khối kết nối nhanh Gemini + Codex/Cloudflare thu gọn thành tùy chọn mở rộng).
- **Blocker còn tồn tại để chốt ULT-017 = DONE**:
  1. Chưa có Google AI Studio API Key trong `%LOCALAPPDATA%\UltimateStudio\` (`studio.db`) → các stage gọi cloud Gemini API thật đang ở `NOT_RUN_LIVE / UNCONFIGURED` (Video API trả phí ở `BLOCKED` do ngân sách = `$0`; Storyboard Cloudflare là tùy chọn).
  2. Chưa hoàn tất Live Smoke Test Gemini + tạo/nhập clip chuyển động cho `proj-d483139ea` (`36s`, `6 cảnh`) + xuất MP4 & UAT từ người dùng.
