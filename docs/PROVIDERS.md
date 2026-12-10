# Nguồn AI, credit và dự phòng

Trạng thái cập nhật ngày **2026-12-10** (sau Audit ULT-017 đối chiếu tài liệu chính thức).

| Công đoạn | Ứng viên chính (P0) | Dự phòng |
|---|---|---|
| Kịch bản / Prompt | **Gemini 3.1 Flash-Lite** (`gemini-3.1-flash-lite`, Free Tier `$0`: 15 RPM / 500 RPD / 250k TPM) | (`gemini-3.1-flash-lite-preview` đã ngừng `25/05/2026`) |
| Giọng AI (TTS) | **Gemini 3.8 Flash TTS** (`gemini-3.8-flash-tts`, Free Tier `$0`, hỗ trợ tiếng Việt `vi`) | `gemini-3.8-flash-lite-tts` (`gemini-3.1-flash-tts-preview` đã `Deprecated`) |
| Tạo ảnh / Storyboard | **FLUX.1 Schnell** (`@cf/black-forest-labs/flux-1-schnell`, Cloudflare 10,000 Neurons/ngày Free) | Nguồn ảnh P1 (chỉ mở sau khi P0 đạt nghiệm thu) |
| Video | **Gemini Omni 1.2 Flash** (`3–15s`, `360p–4K`), **MiniMax H3 / Highspeed**, **Vertex AI Veo 3.1** (`veo-3.1-fast-generate-001` / `veo-3.1-generate-001` GA) | **Kling AI** (`api-singapore.klingai.com`, `kling-v2-5-turbo`) hoặc **Google Flow Handoff + Import MP4** (chỉ là dự phòng thủ công) |
| Dựng phim & Xuất MP4 | **FFmpeg & FFprobe Local CLI** (`LOCAL`, `$0`, **đã cài & kiểm thử thật**) | Xuất/Preview từng clip riêng lẻ |

## Chi tiết xác minh chính thức & Trạng thái trên máy (2026-12-10)
1. **Gemini 3.1 Flash-Lite (`google_ai_studio_text`)** — `https://ai.google.dev/gemini-api/docs/models`, `https://ai.google.dev/gemini-api/docs/pricing`
   - Model ID: `gemini-3.1-flash-lite` (active). `gemini-3.1-flash-lite-preview` đã ngừng ngày `25/05/2026` → đã tắt & đánh dấu `Deprecated`.
   - Quyền & Quota: Có Free Tier không cần thẻ (15 RPM, 500 RPD, 250,000 input TPM; khả dụng tại Việt Nam).
   - Trạng thái: Có tài liệu API ✅ | Có adapter ✅ | Có quota miễn phí xác minh ✅ | Quyền/Key trên máy ❌ (`UNCONFIGURED`) | Đã gọi API thật ❌ (`NOT_RUN_LIVE`).
2. **Gemini TTS (`google_ai_studio_tts`)** — `https://ai.google.dev/gemini-api/docs/models`, `https://ai.google.dev/gemini-api/docs/pricing`
   - Model ID: `gemini-3.8-flash-tts`, `gemini-3.8-flash-lite-tts` (hỗ trợ tiếng Việt `vi` + 130 ngôn ngữ; Free Tier bị giới hạn RPD chặt ~10 RPD nên gộp đoạn thoại). `gemini-3.1-flash-tts-preview` đánh dấu `Deprecated`.
   - Trạng thái: Có tài liệu API ✅ | Có adapter ✅ | Có quota miễn phí xác minh ✅ | Quyền/Key trên máy ❌ (`UNCONFIGURED`) | Đã gọi API thật ❌ (`NOT_RUN_LIVE`).
3. **Cloudflare Workers AI — FLUX.1 Schnell (`cloudflare_workers_ai`)** — `https://developers.cloudflare.com/workers-ai/models/flux-1-schnell/`
   - Model ID: `@cf/black-forest-labs/flux-1-schnell`, endpoint `/accounts/{account_id}/ai/run/@cf/black-forest-labs/flux-1-schnell`.
   - Giới hạn schema: chỉ nhận `prompt` (≤2048 ký tự) và `steps` (1–8); **không hỗ trợ `width`, `height`, `seed`** (đã sửa adapter không gửi `seed`).
   - Free Tier: 10,000 Neurons/ngày không cần thẻ (~4.8 Neurons/tile + 9.6 Neurons/step/tile).
   - Trạng thái: Có tài liệu API ✅ | Có adapter ✅ | Có quota miễn phí xác minh ✅ | Quyền/Key trên máy ❌ (`UNCONFIGURED`) | Đã gọi API thật ❌ (`NOT_RUN_LIVE`).
4. **Video Providers (`gemini_omni`, `minimax_hailuo`, `vertex_veo`, `kling_ai`, `google_flow_handoff`)**:
   - `gemini-omni-1.2-flash`: Paid Tier (`~$0.10/s` ở 720p), 3–15s, `360p/720p/1080p/4K`, `16:9`/`9:16`, hỗ trợ I2V & First/Last Frame. Không có Free Tier. Trạng thái: `UNCONFIGURED / BLOCKED ($0 budget)`.
   - `MiniMax-H3` / `Highspeed`: Pay-As-You-Go (`$0.06–$0.13/s`). Trạng thái: `UNCONFIGURED / BLOCKED ($0 budget)`.
   - `Vertex AI Veo 3.1`: `veo-3.1-generate-001` (GA), `veo-3.1-fast-generate-001` (GA), `veo-3.1-lite-generate-preview`; đã sửa adapter gửi đủ `image`, `lastFrame`, `referenceImages`. Trạng thái: `UNCONFIGURED / BLOCKED ($0 budget)`.
   - `Kling AI`: endpoint quốc tế `https://api-singapore.klingai.com`, `kling-v2-5-turbo`, Prepaid Resource Pack. Trạng thái: `UNCONFIGURED / BLOCKED`.
   - `Google Flow`: `HANDOFF_ONLY` (không có public API, dùng dự phòng mở web + Import MP4).
5. **FFmpeg & FFprobe Local (`ffmpeg_local`)**:
   - Đã cài bản BtbN `ffmpeg-master-latest-win64-gpl` (kiểm tra SHA-256) tại `%LOCALAPPDATA%\UltimateStudio\tools\ffmpeg\`.
   - Trạng thái: **REAL** — đã kiểm thử ghép nhiều clip, cắt clip, trộn voice + BGM điều chỉnh âm lượng, burn-in SRT, xuất H.264/AAC MP4 và kiểm tra lại bằng `ffprobe.exe`.
