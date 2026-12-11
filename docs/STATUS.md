# Trạng thái dự án

- **Ngày cập nhật**: 2026-12-11
- **Workspace**: `D:\Ultimate Studio` (Git độc lập, không liên hệ project cũ)
- **Phase hiện tại**:
  - `ULT-017` — P0 Live Integration & Acceptance (`IN_PROGRESS`; live cloud acceptance đang `BLOCKED` do thiếu API keys & UAT; chưa mở `ULT-018`; giữ nguyên tiêu chí demo 36 giây cho `ULT-017`).
  - `ULT-019` — Creator Core MVP (`DONE (Technical)`: Production Template + Unified Video Creator + Production Workflow Orchestrator).
  - `ULT-020` — MCP Gateway & AI Source Routing (`DONE (Technical)` / Live Codex `BLOCKED`: `UltimateStudio.Mcp.exe` STDIO MCP server với 9 tools + Unified `ScriptSourceMode` `Auto`/`GeminiApi`/`Codex`/`Manual` + UI kết nối Gemini/Codex; live Codex CLI chưa cài đặt trên máy).
- **Bản phát hành mới nhất**: `D:\Ultimate Studio\release\p0-ai-integration\UltimateStudio.exe` + `UltimateStudio.Mcp.exe` (`0.2.5-p0`)
- **Ngân sách phát sinh được duyệt**: `0 USD` (mặc định; `FREE_MODE` chặn fallback trả phí, chỉ cho phép `FREE_QUOTA`, `LOCAL`, `HANDOFF`)
- **Kết quả thực tế đã đạt trong ULT-017**:
  - **Audit P0 Catalog & Google AI Ecosystem**: đối chiếu 25 model Google (xem [GOOGLE_AI_ECOSYSTEM.md](GOOGLE_AI_ECOSYSTEM.md) và [GOOGLE_MODEL_MATRIX.md](GOOGLE_MODEL_MATRIX.md)); bổ sung `gemini-3.8-flash`, `gemini-3.5-flash-lite`, `gemma-4-31b-it`, `gemma-4-26b-a4b-it`, `gemini-3.8-pro`, phân tách 13 nhóm chức năng trong Model Center, ghi rõ các model P1/P2 (`Nano Banana`, `Imagen 4`, `Transcribe`, `Live`, `Lyria`, `Gemma local`) ở trạng thái `NOT_IMPLEMENTED`.
  - **Account Discovery & 3 kênh Google độc lập**: hoàn thiện `GoogleAccountDiscoveryService` (`GET /v1beta/models`, 0 token), phân biệt `GoogleAiStudioApi`, `GoogleFlowSubscription`, `GoogleCloudVertexAi`, lưu SQLite v4 (`account_discovered_models`, backup `studio.db.bak.v3`).
  - **Smart Model Router & Credit Estimator**: chế độ `FREE_MODE` (mặc định) / `BALANCED_MODE` / `QUALITY_MODE`, tách biệt đơn vị (`USD`, `API_TOKENS`, `FLOW_CREDITS`, `LOCAL_COMPUTE`), ước tính 4 phương án chi phí và cảnh báo rõ chưa có video AI API miễn phí.
  - **Google Flow Assisted Production Handoff**: gom `Character Bible` + từng `Scene Prompt`, Import MP4 gán đúng Scene, kiểm tra tỉ lệ qua `ffprobe` (cảnh báo lệch 16:9 ↔ 9:16), hỗ trợ Import/tạo lại từng cảnh.
  - **FFmpeg & FFprobe Local**: Đã cài tại `%LOCALAPPDATA%\UltimateStudio\tools\ffmpeg\` (`ffmpeg.exe` + `ffprobe.exe`, `libx264`, `aac`, `filter:subtitles`) và kiểm thử render MP4 thật.
  - **Khảo sát phần cứng P1 ([P1_READINESS.md](P1_READINESS.md))**: i5-12450HX, RTX 3050 6GB VRAM (Driver `581.86`, 6002 MiB free), 12 GB RAM (~2.30 GiB trống), ổ `D:` trống `135.85 GiB`, Python `3.14.10`; khả thi chạy local gọn nhẹ (`Faster Whisper`), hạn chế `Gemma/ComfyUI` do RAM, giữ Cloud-first cho video.
  - **Performance & Memory Audit ([PERFORMANCE_AUDIT.md](PERFORMANCE_AUDIT.md))**: Nguyên nhân hệ thống dùng `9.41 / 11.71 GiB` là trình duyệt `browser.exe` (`3.56 GB` WS) + app người dùng + Windows `Memory Compression` (`1.02 GB`). Sau tối ưu WebView2 `MemoryUsageTargetLevel.Low`, lazy view rendering, giải phóng media buffer, bounded DOM list và `SemaphoreSlim(1,1)` cho FFmpeg: Idle WS giảm từ `567.5 MB` (1m) xuống `194.5 MB` (65s); Peak thông thường `576.2 MB` WS (`328.2 MB` Priv); 30 lượt chuyển màn hình giữ nguyên `GC Heap = 3.4 MB`; `0` process tồn dư sau đóng app.
  - **Automated Tests, MCP & RAM Verify (`0.2.5-p0`)**: `dotnet test` **37/37 PASS** (`0 Warning, 0 Error` Debug; bao gồm `McpGatewayTests` STDIO 9 tools, 45s comedy plan persistence, cross-process SQLite WAL, path traversal guard, FreeMode `$0`, và FFmpeg export via MCP). Release `UltimateStudio.Mcp.exe` STDIO tiêu thụ **53.5–54.7 MB WS / 14.9–15.1 MB Priv**; Release `UltimateStudio.exe --benchmark` startup **165.1 MB WS** / 30 view switches **173.8 MB WS** / `0` process tồn dư; `--verify-ui` `Exit=0`.
- **Blocker còn tồn tại để chốt ULT-017 / ULT-020 Live**:
  1. Chưa có API key từ người dùng trong `%LOCALAPPDATA%\UltimateStudio\` (`Google AI Studio` / `Cloudflare Workers AI` / video provider trả phí) → các stage gọi cloud API thật đang ở `NOT_RUN_LIVE / UNCONFIGURED` (Video trả phí ở `BLOCKED` do ngân sách = `$0`).
  2. Chưa cài đặt/đăng nhập `Codex CLI` trên máy (`codex` command không tồn tại, chưa có `%USERPROFILE%\.codex\config.toml`) → `ULT-020` đạt `DONE (Technical)` cho MCP Server/UI, nhưng `Live Codex Acceptance` đang `BLOCKED / NOT_RUN_LIVE`.
  3. Chưa hoàn tất Live Smoke Test + Demo MP4 thực tế + UAT xác nhận trực tiếp từ người dùng cho `ULT-017`.
