# Backlog và release gates

WIP = 1 nhiệm vụ chính. Trạng thái BACKLOG / READY / IN_PROGRESS / TESTING / BLOCKED / DONE. Mỗi task bổ sung scope/out-of-scope, dependency, risk, acceptance, evidence trước code.

| Task | Phase/release | Ưu tiên | Mục tiêu và điều kiện nghiệm thu | Trạng thái |
|---|---|---|---|---|
| ULT-001..006 | R0–R1 Limited Preview | P0 | Planning, Analysis, Design, R1 Video Shell, Testing (13/13), Release `r1-limited-preview` | DONE |
| ULT-012 | Integration/P0-1 | P0 | AI Model Center + Smart Credit (`FREE_QUOTA` ở $0) + Multi-Account + Fallback Router + `Gemini Flash-Lite` + AI Director | DONE |
| ULT-013 | Integration/P0-2 | P0 | `Gemini TTS` (`gemini-3.8-flash-tts`) + Voice Studio (WAV header wrapper + preview) | DONE |
| ULT-014 | Integration/P0-3 | P0 | `Cloudflare FLUX.1 Schnell` + Character & Image Studio | DONE |
| ULT-015 | Integration/P0-4 | P0 | Hoàn thiện Video Adapter (T2V, I2V, First/Last Frame, Ref2V, Native Audio, Polling, Retry, Recovery) | DONE |
| ULT-016 | Integration/P0-5 | P0 | `FFmpeg` Local Adapter + Auto Editor (ghép clip + audio + SRT + xuất MP4) | DONE |
| ULT-017 | Testing & Release/P0 | P0 | Kiểm thử hồi quy toàn bộ P0 (19/19 unit + UI smoke PASS), phát hành `p0-ai-integration`; chờ key thật/FFmpeg/UAT để đóng hoàn toàn P0 | IN_PROGRESS |
| ULT-018 | Integration/P1 | P1 | Nano Banana, Kling nâng cao, Seedance, Wan, FramePack, Gemma, Whisper, VieNeu-TTS (chỉ bắt đầu khi P0 nghiệm thu xong) | BACKLOG |

## Chi tiết task hiện tại: ULT-017
- **Scope**: Tổng kiểm thử hồi quy P0, đóng gói Release `p0-ai-integration`, kiểm thử Desktop UI thật, cập nhật tài liệu SDLC & mở app cho người dùng trải nghiệm; tổng hợp danh sách ngắn các key/công cụ còn thiếu để người dùng cấp nếu muốn test live.
- **Out-of-scope**: Mở sang P1 (`ULT-018`) khi P0 chưa được nghiệm thu live; tự bật billing hoặc tự tải hàng loạt model nặng.
- **Dependency**: `ULT-012`..`ULT-016` đã hoàn tất phần code, UI wiring và unit/fault-injection test.
- **Evidence**: `dotnet test` (19/19 PASS), `tmp/p0-ui-verify.json`, `tmp/p0-rel-ui-verify.json`, [04_IMPLEMENTATION.md](SDLC/04_IMPLEMENTATION.md), [05_TESTING.md](SDLC/05_TESTING.md), [06_DEPLOYMENT.md](SDLC/06_DEPLOYMENT.md).
