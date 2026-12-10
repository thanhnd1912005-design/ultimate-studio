# Backlog và release gates

WIP = 1 nhiệm vụ chính. Trạng thái BACKLOG / READY / IN_PROGRESS / TESTING / BLOCKED / DONE. Mỗi task bổ sung scope/out-of-scope, dependency, risk, acceptance, evidence trước code.

| Task | Phase/release | Ưu tiên | Mục tiêu và điều kiện nghiệm thu | Trạng thái |
|---|---|---|---|---|
| ULT-001..006 | R0–R1 Limited Preview | P0 | Planning, Analysis, Design, R1 Video Shell, Testing (13/13), Release `r1-limited-preview` | DONE |
| ULT-012..016 | Integration/P0 | P0 | AI Model Center, Smart Credit, Multi-Account, Fallback Router, Flash-Lite, TTS, FLUX, Video Adapters, FFmpeg Auto Editor | DONE |
| ULT-017 | P0 Live Integration & Acceptance | P0 | Audit P0, cài & test FFmpeg/FFprobe thật, Smart Credit tests, Demo Hài Chó Quê, UI review + screenshots, Release `0.2.1-p0`; chờ live cloud API keys & UAT | IN_PROGRESS |
| ULT-018 | Integration/P1 | P1 | Nano Banana, Kling nâng cao, Seedance, Wan, FramePack, Gemma, Whisper, VieNeu-TTS (**chỉ mở khi ULT-017 đạt DONE**) | BACKLOG |

## Chi tiết task hiện tại: ULT-017
- **Đã hoàn thành**:
  - Audit 15 models / 9 providers theo tài liệu 2026-12-10; sửa sai lệch catalog & adapters.
  - Cài đặt & kiểm chứng `ffmpeg.exe` + `ffprobe.exe` tại `%LOCALAPPDATA%\UltimateStudio\tools\ffmpeg\`; render & probe MP4 thật đạt chuẩn H.264/AAC 720×1280.
  - Sửa lỗi UTF-8 BOM ở file `concat` FFmpeg, lỗi `seed` trên FLUX.1, thiếu `lastFrame`/`referenceImages` trên Vertex Veo, và polish UI Auto Editor.
  - `dotnet test` **23/23 PASS**, Debug & Release `--verify-ui` **PASS**, chụp 7 screenshots thật.
- **Còn thiếu để chuyển DONE**:
  - Chạy live các stage `FREE_QUOTA` (`Gemini 3.1 Flash-Lite`, `Gemini 3.8 Flash TTS`, `Cloudflare FLUX.1 Schnell`) khi người dùng nhập key vào app.
  - Chạy live AI Video Generation (hoặc xác nhận phạm vi R1/P0 khi chưa có key/ngân sách trả phí) và xác nhận UAT của người dùng.
- **Evidence**: `dotnet test` (23/23 PASS), `tmp/ult017-dbg-verify.json`, `tmp/ult017-rel-verify.json`, `tmp/screenshots/*.png`, [05_TESTING.md](SDLC/05_TESTING.md), [PROVIDERS.md](PROVIDERS.md).
