# Quyết định và giả định

- D001 (người dùng): Greenfield hoàn toàn mới, tách biệt project cũ.
- D002 (đã thống nhất): Desktop Windows, cloud-first, local tùy chọn, modular, multi-account/provider/model, quản lý credit và fallback, SDLC 7 bước.
- D003 (đề xuất bàn giao): `D:\Ultimate Studio`; nếu xung đột dữ liệu phải hỏi trước ghi đè.
- D004 (đề xuất bàn giao): ưu tiên lát cắt một clip thật trước toàn bộ studio. Ngân sách mặc định 0.
- D005 (đã xác minh 2026-12-10): Google Flow không có public API; tích hợp hợp lệ là Handoff → Import MP4, chỉ đóng vai trò dự phòng.
- D006 (đã xác minh 2026-12-10): Veo preview trên Gemini Developer API ngừng từ `2026-10-22`; các nguồn video API hợp lệ là `gemini-omni-1.2-flash`, Vertex AI `veo-3.1-*`, `MiniMax-H3`, `Kling AI`.
- D007 (đã xác minh 2026-12-10): RTX 3050 6GB + ~1.79 GB RAM trống không khả thi làm nguồn video local chính; giữ Cloud-first + stack `.NET 9 WPF + WebView2 + SQLite + DPAPI`.
- D008–D010 (người dùng phê duyệt 2026-12-10): Kiến trúc modular tách 5 phần (`Provider Adapter`, `Account Manager`, `Credit Manager`, `Production Engine`, `Fallback Router`), không hardcode nguồn AI, tự chủ code/build/test/commit local.
- D011 (đã xác minh 2026-12-10): Tích hợp P0 ưu tiên nguồn miễn phí/credit sẵn có: `gemini-3.1-flash-lite` (Free Tier kịch bản), `gemini-3.8-flash-tts` (Free Tier TTS thay cho `3.1-flash-tts-preview` đã thành legacy preview), `@cf/black-forest-labs/flux-1-schnell` (Cloudflare Workers AI 10,000 Neurons/ngày miễn phí), và `FFmpeg` local.
- D012 (chính sách Smart Credit Manager, 2026-12-10): Ngân sách trả phí mặc định vẫn là `0 USD`, nhưng cho phép chạy các nguồn `FREE_QUOTA`, `LOCAL`, `HANDOFF` đã xác minh khi ngân sách = `0 USD` mà không tự bật billing.
- D013 (cập nhật audit ULT-017, 2026-12-10): `gemini-3.1-flash-lite-preview` đã ngừng ngày `25/05/2026` (đánh dấu `Deprecated`, dùng `gemini-3.1-flash-lite`); Cloudflare `@cf/black-forest-labs/flux-1-schnell` chỉ nhận `prompt` và `steps` (không hỗ trợ `width`/`height`/`seed`); Vertex Veo 3.1 Fast GA sử dụng `veo-3.1-fast-generate-001`; Kling API quốc tế dùng `https://api-singapore.klingai.com`.
- D014 (FFmpeg local, 2026-12-10): Sử dụng bản phân phối `BtbN/FFmpeg-Builds` (`ffmpeg-master-latest-win64-gpl`, xác minh SHA-256) cài tại `%LOCALAPPDATA%\UltimateStudio\tools\ffmpeg\` (không cần quyền Admin).
- D015 (Product Owner unblock development, 2026-12-11): Tách biệt **nghiệm thu kỹ thuật** và **nghiệm thu live**; việc thiếu API key không còn là điều kiện chặn phát triển các module độc lập (`Creator Core`, `Unified Video Creator`, `Production Template`, `Production Workflow Orchestrator`). Giữ `ULT-017 = IN_PROGRESS` (live acceptance vẫn `BLOCKED` cho tới khi có credentials & UAT), không tự mở toàn bộ `ULT-018` P1, giữ ngân sách `0 USD` và không đánh dấu tính năng AI generation là `REAL` khi chưa chạy live.
