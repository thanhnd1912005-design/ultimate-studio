# Backlog và release gates

WIP = 1 nhiệm vụ chính. Trạng thái BACKLOG / READY / IN_PROGRESS / TESTING / BLOCKED / DONE. Mỗi task bổ sung scope/out-of-scope, dependency, risk, acceptance, evidence trước code.

| Task | Phase/release | Ưu tiên | Mục tiêu và điều kiện nghiệm thu | Trạng thái |
|---|---|---|---|---|
| ULT-001 | Planning/R0 | P0 | Workspace/Git mới, mục tiêu, phạm vi, nguồn lực, rủi ro, roadmap | DONE |
| ULT-002 | Analysis/R0 | P0 | Xác minh nguồn video chính/dự phòng, auth, credit; ghi nhận blocker POC trả phí | DONE |
| ULT-003 | Design/R1 | P0 | Chốt stack `.NET 9 WPF + WebView2 + SQLite + DPAPI` và kiến trúc 5 module | DONE |
| ULT-004 | Implementation/R1 | P0 | Desktop shell và lát cắt video R1: registry, credit guard, adapters, handoff/import, preview | DONE |
| ULT-005 | Testing/R1 | P0 | Unit/integration (13/13) + UI smoke PASS; ghi rõ E2E cloud `NOT_RUN_LIVE` | DONE |
| ULT-006 | Deployment/R1 | P0 | Publish Windows Release `R1 Limited Preview`, smoke test EXE, tài liệu vận hành | DONE |
| ULT-012 | Integration/P0-1 | P0 | **AI Model Center + Smart Credit (`FREE_QUOTA` ở $0) + Multi-Account + Fallback Router + `Gemini Flash-Lite` + AI Director** | IN_PROGRESS |
| ULT-013 | Integration/P0-2 | P0 | **`Gemini TTS` + Voice Studio** (tạo WAV/preview giọng nói tiếng Việt, đa vai) | BACKLOG |
| ULT-014 | Integration/P0-3 | P0 | **`Cloudflare FLUX.1 Schnell` + Character & Image Studio** (tạo ảnh/storyboard, 10k Neurons/ngày free) | BACKLOG |
| ULT-015 | Integration/P0-4 | P0 | **Hoàn thiện Video Adapter** (T2V, I2V, Ref2V, First/Last Frame, Native Audio, polling, recovery) | BACKLOG |
| ULT-016 | Integration/P0-5 | P0 | **`FFmpeg` Local + Auto Editor + Production Pipeline** (nối clip, ghép TTS, xuất MP4) | BACKLOG |
| ULT-017 | Testing & Release/P0 | P0 | Kiểm thử hồi quy toàn bộ P0, UI Desktop thực tế, cập nhật Release & mở app trải nghiệm | BACKLOG |
| ULT-018 | Integration/P1 | P1 | Nano Banana, Kling full, Seedance, Wan, FramePack, Gemma, Whisper, VieNeu-TTS (chỉ mở sau khi P0 đạt) | BACKLOG |

## Chi tiết task hiện tại: ULT-012
- **Scope**:
  - Xác minh tài liệu chính thức cho `Gemini 3.1 Flash-Lite`, `Gemini TTS` (`gemini-3.8-flash-tts`), `Cloudflare FLUX.1 Schnell` (`@cf/black-forest-labs/flux-1-schnell`).
  - Nâng cấp `CreditManager` hỗ trợ phân loại nguồn chi phí (`FREE_QUOTA`, `SUBSCRIPTION_CREDIT`, `TRIAL_CREDIT`, `PAID_API`, `LOCAL`, `HANDOFF`, `UNKNOWN`) và cho phép `FREE_QUOTA` / `LOCAL` / `HANDOFF` khi ngân sách = `0 USD`.
  - Xây dựng **AI Model Center** (CRUD model config, phân loại công dụng, mặc định/dự phòng theo công đoạn, bật/tắt, trạng thái thực tế `AVAILABLE`/`UNCONFIGURED`/`QUOTA_EXHAUSTED`/`UNAVAILABLE`/`DEPRECATED`/`BLOCKED`/`NOT_RUN_LIVE`, test kết nối & quyền).
  - Mở rộng **Multi-Account Manager** (thêm Cloudflare `Account ID + Token`, Google AI Studio, Google Cloud/Vertex, Google Flow, MiniMax, Kling).
  - Triển khai **`GeminiTextAdapter`** (`gemini-3.1-flash-lite` / `gemini-3.1-flash-lite-preview`) + nối giao diện **AI Director** (sinh kịch bản, lời thoại, phân cảnh JSON có ước lượng thời lượng).
- **Out-of-scope**: Tích hợp P1 trước khi P0 ổn định; gọi API trả phí thật khi chưa có key & ngân sách duyệt.
- **Dependency**: `ULT-006` DONE.
- **Risk**: `gemini-3.1-flash-tts-preview` đang ở trạng thái legacy preview; cần chọn model TTS active (`gemini-3.8-flash-tts`) và đánh dấu trung thực trạng thái model.
- **Evidence**: Unit/integration tests mới, UI verification, cập nhật `PROVIDERS.md`, `STATUS.md`, `DECISIONS.md` và commit Git local.
