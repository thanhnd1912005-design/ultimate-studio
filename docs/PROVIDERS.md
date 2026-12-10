# Nguồn AI, credit và dự phòng

Trạng thái cập nhật ngày **2026-12-10** (sau đợt triển khai P0 AI Model Integration). Tất cả adapter P0 đã triển khai code + UI + kiểm thử đơn vị/fault-injection; việc chạy live trên cloud đang chờ người dùng cấp API key miễn phí/trả phí tương ứng (`NOT_RUN_LIVE` / `UNCONFIGURED`).

| Công đoạn | Ứng viên chính (P0) | Dự phòng |
|---|---|---|
| Kịch bản / Prompt | **Gemini 3.1 Flash-Lite** (`gemini-3.1-flash-lite`, Free Tier `$0`) | `gemini-3.1-flash-lite-preview` |
| Giọng AI (TTS) | **Gemini 3.8 Flash TTS** (`gemini-3.8-flash-tts`, Free Tier `$0`) | `gemini-3.8-flash-lite-tts` (`gemini-3.1-flash-tts-preview` đã đánh dấu `Deprecated`) |
| Tạo ảnh / Storyboard | **FLUX.1 Schnell** (`@cf/black-forest-labs/flux-1-schnell`, Cloudflare 10,000 Neurons/ngày Free) | Nguồn ảnh P1 (mở sau khi P0 đạt) |
| Video | **Gemini Omni 1.2 Flash**, **MiniMax H3 / Highspeed**, **Vertex AI Veo 3.1 Fast/Lite/Standard** | **Kling AI** (cơ bản) hoặc **Google Flow Handoff + Import MP4** (chỉ là dự phòng thủ công) |
| Dựng phim & Xuất MP4 | **FFmpeg Local CLI** (`LOCAL`, `$0`) | Xuất/Preview từng clip riêng lẻ |

## Chi tiết xác minh chính thức (2026-12-10)
1. **Gemini 3.1 Flash-Lite (`google_ai_studio_text`)** — `https://ai.google.dev/gemini-api/docs/models`, `https://ai.google.dev/gemini-api/docs/pricing`
   - Model ID: `gemini-3.1-flash-lite`, `gemini-3.1-flash-lite-preview`.
   - Chi phí: `FREE_QUOTA` (rate-limited Free Tier không cần thẻ); Paid Tier `$0.25/1M` input, `$1.50/1M` output.
   - Trạng thái trên máy: `UNCONFIGURED` (cần `GEMINI_API_KEY` thêm qua DPAPI trong `Tài khoản & Credit`).
2. **Gemini TTS (`google_ai_studio_tts`)** — `https://ai.google.dev/gemini-api/docs/models`, `https://ai.google.dev/gemini-api/docs/pricing`
   - Model ID active: `gemini-3.8-flash-tts`, `gemini-3.8-flash-lite-tts`. Lưu ý `gemini-3.1-flash-tts-preview` đã chuyển sang legacy preview (`Deprecated`, tắt mặc định).
   - Chi phí: `FREE_QUOTA` (rate-limited Free Tier); Paid từ `$0.50–$1.00/1M` text, `$9.00–$20.00/1M` audio (25 tok/giây).
   - Trạng thái trên máy: `UNCONFIGURED` (cần Google AI Studio API Key).
3. **Cloudflare Workers AI — FLUX.1 Schnell (`cloudflare_workers_ai`)** — `https://developers.cloudflare.com/workers-ai/models/flux-1-schnell/`, `https://developers.cloudflare.com/workers-ai/platform/pricing/`
   - Model ID: `@cf/black-forest-labs/flux-1-schnell`, endpoint `/accounts/{account_id}/ai/run/@cf/black-forest-labs/flux-1-schnell`.
   - Chi phí: `FREE_QUOTA` **10,000 Neurons/ngày** miễn phí (~4.8 Neurons/tile + 9.6 Neurons/step/tile ≈ ~43 Neurons/ảnh 4 steps 512×512). Paid `$0.011 / 1,000 Neurons`.
   - Trạng thái trên máy: `UNCONFIGURED` (cần Cloudflare `Account ID` + `API Token` quyền Workers AI).
4. **Video Providers (`gemini_omni`, `minimax_hailuo`, `vertex_veo`, `kling_ai`, `google_flow_handoff`)**:
   - `gemini-omni-1.2-flash`: Paid Tier (`~$0.10/s` ở 720p, không có Free Tier; Veo preview trên Gemini Developer API đã ngừng ngày `22/10/2026`).
   - `MiniMax-H3` / `Highspeed`: Pay-As-You-Go (`$0.06–$0.13/s`), hỗ trợ T2V, I2V, First/Last Frame, Ref2V, Stereo Audio.
   - `Vertex AI Veo 3.1`: `veo-3.1-lite-generate-preview` (`$0.05–$0.08/s`), `fast` (`$0.10–$0.30/s`), `veo-3.1-generate-001` (`$0.20–$0.60/s`), yêu cầu GCP Project + Billing + OAuth access token.
   - `Google Flow`: `HANDOFF_ONLY` (50 credit/ngày + Plus/Pro/Ultra trên web `labs.google/fx`, không có public API).
5. **FFmpeg Local (`ffmpeg_local`)**:
   - `LOCAL` (`$0` API). Trạng thái trên máy hiện tại: `UNAVAILABLE` (chưa cài `ffmpeg.exe`).

## Chính sách tài khoản & ngân sách (Smart Credit Manager)
- Ngân sách trả phí mặc định = **`0 USD`**.
- Cho phép chạy các nguồn **`FREE_QUOTA`**, **`LOCAL`**, **`HANDOFF`** ngay cả khi ngân sách USD = `0`.
- Chặn tuyệt đối **`PAID_API`** và **`UNKNOWN`** khi ngân sách trả phí = `0`.
- Tách biệt rõ Google Flow credit, Google AI Studio Free Tier / Paid Tier và Vertex AI billing. Không xoay vòng tài khoản để né quota.
