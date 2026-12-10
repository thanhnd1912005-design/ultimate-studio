# Nguồn AI, credit và dự phòng

Trạng thái cập nhật ngày **2026-12-10** (sau Audit ULT-017 & Google AI Ecosystem Integration — xem thêm [GOOGLE_AI_ECOSYSTEM.md](GOOGLE_AI_ECOSYSTEM.md) và [GOOGLE_MODEL_MATRIX.md](GOOGLE_MODEL_MATRIX.md)).

| Công đoạn | Ứng viên chính (P0) | Dự phòng |
|---|---|---|
| AI Director / Kịch bản / Prompt | **Gemini 3.8 Flash** (`gemini-3.8-flash`, Free Tier `$0`) / **Gemini 3.5 Flash-Lite** / **Gemini 3.1 Flash-Lite** (15 RPM, 500 RPD) | **Gemma 4 31B IT** / **26B A4B** qua Gemini API (`gemini-3.1-flash-lite-preview` đã ngừng `25/05/2026`) |
| Giọng AI (TTS) | **Gemini 3.8 Flash TTS** (`gemini-3.8-flash-tts`, Free Tier `$0`, hỗ trợ tiếng Việt `vi`) | `gemini-3.8-flash-lite-tts` (`gemini-3.1-flash-tts-preview` đã `Deprecated`) |
| Tạo ảnh / Storyboard | **FLUX.1 Schnell** (`@cf/black-forest-labs/flux-1-schnell`, Cloudflare 10,000 Neurons/ngày Free) | Nguồn ảnh P1 (`Nano Banana 2/3/Pro`, `Imagen 4` — **không có Free Tier API**, chỉ mở khi P0 xong & duyệt ngân sách) |
| Video | **Gemini Omni 1.2 Flash** (`3–15s`, `360p–4K`), **MiniMax H3 / Highspeed**, **Vertex AI Veo 3.1** (`veo-3.1-fast-generate-001` / `veo-3.1-generate-001` GA) | **Kling AI** (`api-singapore.klingai.com`, `kling-v2-5-turbo`) hoặc **Google Flow Assisted Handoff + Import MP4** (không có API tự động) |
| Dựng phim & Xuất MP4 | **FFmpeg & FFprobe Local CLI** (`LOCAL`, `$0`, **đã cài & kiểm thử thật**) | Xuất/Preview từng clip riêng lẻ |

## Chi tiết xác minh chính thức & Trạng thái trên máy (2026-12-10)
1. **Google AI Studio API (`google_ai_studio_text`, `google_ai_studio_tts`)** — `https://ai.google.dev/gemini-api/docs/models`, `https://ai.google.dev/gemini-api/docs/pricing`
   - Text/Director Free Tier đã xác minh: `gemini-3.8-flash` (mặc định mới), `gemini-3.5-flash-lite`, `gemini-3.1-flash-lite` (15 RPM, 500 RPD, 250k TPM), `gemma-4-31b-it`, `gemma-4-26b-a4b-it` (~1,500 RPD). `gemini-3.1-flash-lite-preview` đã tắt (`Deprecated` 25/05/2026).
   - TTS Free Tier đã xác minh: `gemini-3.8-flash-tts`, `gemini-3.8-flash-lite-tts` (hỗ trợ tiếng Việt `vi`; giới hạn ~10 RPD). `gemini-3.1-flash-tts-preview` là `Deprecated`.
   - Hỗ trợ **Google Account Capability Discovery** (`GET /v1beta/models`, 0 token) phát hiện model mới/deprecated theo từng API key.
   - Trạng thái trên máy: Có tài liệu API ✅ | Có adapter ✅ | Có Discovery ✅ | Quyền/Key trên máy ❌ (`UNCONFIGURED`) | Đã gọi API thật ❌ (`NOT_RUN_LIVE`).
2. **Google AI Ecosystem P1/P2 (Catalog minh bạch, `AdapterSupported = false`)**:
   - `gemini-nano-banana-3`, `gemini-nano-banana-2.1`, `gemini-3.1-flash-image`, `gemini-3-pro-image`, `imagen-4.0-generate-001` (đều **Paid Tier bắt buộc**, không có Free Tier API), `gemini-3.5-transcribe` (P1), `gemini-3.8-live` (P2), `lyria-3.5` (Paid $0.08/req, P2; `lyria-realtime-exp` = `Deprecated`), `gemma-4-e4b-local` (P2 local). Chặn tuyệt đối cho tới khi đến giai đoạn triển khai P1/P2.
3. **Cloudflare Workers AI — FLUX.1 Schnell (`cloudflare_workers_ai`)** — `https://developers.cloudflare.com/workers-ai/models/flux-1-schnell/`
   - Free Tier: 10,000 Neurons/ngày không cần thẻ (~4.8 Neurons/tile + 9.6 Neurons/step/tile); chỉ nhận `prompt` + `steps` (1–8).
   - Trạng thái: Có tài liệu API ✅ | Có adapter ✅ | Có quota miễn phí ✅ | Key trên máy ❌ (`UNCONFIGURED`) | Live ❌ (`NOT_RUN_LIVE`).
4. **Video Providers (`gemini_omni`, `minimax_hailuo`, `vertex_veo`, `kling_ai`, `google_flow_handoff`)**:
   - `gemini-omni-1.2-flash` (~$0.10/s ở 720p, Paid Tier), `MiniMax-H3`/`Highspeed` ($0.06–$0.13/s), `Vertex AI Veo 3.1` ($0.05–$0.40/s), `Kling AI` (`api-singapore.klingai.com`, Prepaid): đều ở `UNCONFIGURED / BLOCKED ($0 budget)`.
   - `Google Flow`: `HANDOFF_ONLY` — **Assisted Production** (Character Bible + per-scene prompts + per-scene MP4 Import + FFprobe ratio check).
5. **FFmpeg & FFprobe Local (`ffmpeg_local`)**:
   - Đã cài bản BtbN `ffmpeg-master-latest-win64-gpl` tại `%LOCALAPPDATA%\UltimateStudio\tools\ffmpeg\`.
   - Trạng thái: **REAL** — đã kiểm thử ghép nhiều clip, cắt clip, trộn voice + BGM, burn-in SRT, xuất H.264/AAC MP4 và kiểm tra bằng `ffprobe.exe`.
