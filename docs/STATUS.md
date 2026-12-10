# Trạng thái dự án

- **Ngày cập nhật**: 2026-12-10
- **Workspace**: `D:\Ultimate Studio` (Git độc lập, không liên hệ project cũ)
- **Phase hiện tại**: `ULT-017` — P0 Live Integration & Acceptance (`IN_PROGRESS`; **chưa đủ điều kiện đóng sang DONE**, chưa mở `ULT-018`)
- **Bản phát hành mới nhất**: `D:\Ultimate Studio\release\p0-ai-integration\UltimateStudio.exe` (`0.2.1-p0`)
- **Ngân sách phát sinh được duyệt**: `0 USD` (mặc định; chỉ nguồn `FREE_QUOTA`, `LOCAL`, `HANDOFF` được phép chạy ở `$0`)
- **Kết quả thực tế đã đạt trong ULT-017**:
  - **Audit P0 Catalog & Adapters**: sửa `gemini-3.1-flash-lite-preview` → `Deprecated`, sửa `CloudflareFluxAdapter` bỏ `seed` không được hỗ trợ, hoàn thiện `VertexVeoAdapter` & `GeminiOmniAdapter` (`image`/`lastFrame`/`referenceImages`), cập nhật `veo-3.1-fast-generate-001` (GA) và Kling endpoint `api-singapore.klingai.com` (`kling-v2-5-turbo`).
  - **FFmpeg & FFprobe Local**: Đã cài & kiểm tra SHA-256 tại `%LOCALAPPDATA%\UltimateStudio\tools\ffmpeg\` (`ffmpeg.exe` + `ffprobe.exe`, encoders `libx264`, `aac`, `filter:subtitles`). Đã chạy kiểm thử render MP4 thật (concat, trim, mix voice+BGM, burn-in SRT, probe lại bằng `ffprobe`).
  - **UI/UX & Demo**: Đã bổ sung hướng dẫn lấy API key chính thức, Character Profile, Project Demo **Ultimate Studio — Vietnamese AI Comedy Demo** (9:16, 36s, 6 cảnh, 2 nhân vật), sửa lỗi UTF-8 BOM cho concat FFmpeg, sửa banner `.alert-ok` trong Auto Editor.
  - **Automated Tests & UI Verify**: `dotnet test` **23/23 PASS** (`0 Warning, 0 Error`); Debug & Release `--verify-ui` **PASS** kèm 7 screenshots tại `tmp/screenshots/`.
- **Blocker còn tồn tại để chốt ULT-017 = DONE**:
  1. Chưa có API key từ người dùng (`Google AI Studio`, `Cloudflare Workers AI`, `MiniMax`/`Vertex`/`Kling`) nên toàn bộ stage gọi cloud API thật đang ở `NOT_RUN_LIVE / UNCONFIGURED` (Video trả phí ở `BLOCKED` do ngân sách = `$0`).
  2. Chưa có UAT xác nhận trực tiếp từ người dùng.
