# Backlog và release gates

WIP = 1 nhiệm vụ chính. Trạng thái BACKLOG / READY / IN_PROGRESS / TESTING / BLOCKED / DONE. Mỗi task bổ sung scope/out-of-scope, dependency, risk, acceptance, evidence trước code.

| Task | Phase/release | Ưu tiên | Mục tiêu và điều kiện nghiệm thu | Trạng thái |
|---|---|---|---|---|
| ULT-001..006 | R0–R1 Limited Preview | P0 | Planning, Analysis, Design, R1 Video Shell, Testing (13/13), Release `r1-limited-preview` | DONE |
| ULT-012..016 | Integration/P0 | P0 | AI Model Center, Smart Credit, Multi-Account, Fallback Router, Flash-Lite, TTS, FLUX, Video Adapters, FFmpeg Auto Editor | DONE |
| ULT-017 | P0 Live Integration & Acceptance | P0 | Audit P0 & Google AI Ecosystem, cài & test FFmpeg/FFprobe thật, Account Discovery + Smart Model Router + Credit Estimator + Flow Assisted Bundle, Performance & Memory Audit (`0.2.3-p0`); live acceptance chờ API keys & UAT | IN_PROGRESS |
| ULT-019 | Creator Core MVP (Template-first & Creator-first) | P0 | Production Template (2 mẫu: Hài chó quê, Giải thích kiến thức), Unified Video Creator (tái sử dụng `ProductionEngine`), Production Workflow Orchestrator (`Auto`/`Review`/`Resume`, checkpoint SQLite v5, retry, import script/image/WAV/MP4 bên ngoài khi thiếu provider); `33/33 PASS`, Release `0.2.4-p0` | DONE (Technical) |
| ULT-020 | MCP Gateway MVP & Codex Integration (`0.2.5-p0`) | P0/Creator | `UltimateStudio.Mcp.exe` STDIO (`ModelContextProtocol` 2.4.1, 9 tools bảo mật, không lộ secrets), Unified `ScriptSourceMode` (`Auto`/`GeminiApi`/`Codex`/`Manual`), cross-process FFmpeg Mutex, UI kết nối Gemini & Codex (`37/37 PASS`); đã cài `codex-cli 0.177.1`, `Logged in using ChatGPT`, `codex exec` gọi thật MCP trên `proj-3311b47e2` (36s/6 cảnh) | DONE |
| ULT-021 | Gemini-First Direct API Architecture (`0.2.6-p0`) | P0 | Nghiên cứu `CalmNguyen/video-ai-tools` + chuyển kiến trúc sang Gemini-first (D016): 1 Gemini API Key (DPAPI) cho Script + TTS, loại bỏ mọi yêu cầu bắt buộc Codex/Cloudflare/MCP, SQLite v6 (`ai_response_cache`, `provider_usage_stats`), retry backoff + phục hồi JSON, Free Tier model fallback nội bộ, multi-voice WAV + sidecar `.srt`, `40/40 PASS` | DONE (Technical) |
| ULT-018 | Integration/P1 | P1 | Nano Banana (`gemini-nano-banana-3`, `2.1`, `3.1-flash-image`, `3-pro-image`), Imagen 4, Gemini 3.5 Transcribe, Kling nâng cao, Seedance, Wan, FramePack, Gemma local, Whisper, VieNeu-TTS (**chỉ mở khi ULT-017 đạt DONE**) | BACKLOG |

## Chi tiết task hiện tại: ULT-017
- **Đã hoàn thành**:
  - Audit hệ sinh thái Google AI (`2026-12-10`) → phát hành [GOOGLE_AI_ECOSYSTEM.md](GOOGLE_AI_ECOSYSTEM.md) và [GOOGLE_MODEL_MATRIX.md](GOOGLE_MODEL_MATRIX.md).
  - Triển khai `GoogleAccountDiscoveryService` (`GET /v1beta/models`), tách 3 kênh Google độc lập, `SmartModelRouter` (`FREE_MODE` / `BALANCED_MODE` / `QUALITY_MODE`), `EstimateProjectCostAsync` (4 phương án + cảnh báo video), nâng cấp AI Model Center (13 nhóm chức năng) và Flow Assisted Production Handoff (Character Bible + per-scene MP4 import + FFprobe ratio validation).
  - Sửa bug deadlock pipe `RunFfmpegAsync` trong `GoogleEcosystemTests`; `dotnet test` **29/29 PASS**, Debug & Release `--verify-ui` **PASS**, chụp 7 screenshots thật.
  - Khảo sát phần cứng thực tế phục vụ P1 → phát hành [P1_READINESS.md](P1_READINESS.md) (không tải weights hay cài môi trường P1).
  - Performance & Memory Audit (`0.2.3-p0`) → phát hành [PERFORMANCE_AUDIT.md](PERFORMANCE_AUDIT.md); giảm Idle WS từ `567.5 MB` xuống `194.5 MB` (65s idle), `576.2 MB` Peak thông thường, `0` residual process.
- **Còn thiếu để chuyển DONE**:
  - Chạy live các stage `FREE_QUOTA` (`Gemini 3.8 Flash` / `3.1 Flash-Lite`, `Gemini 3.8 Flash TTS`, `Cloudflare FLUX.1 Schnell`) + Google Account Discovery thật khi người dùng nhập key vào app.
  - Sản xuất Demo `Hài Chó Quê` thành phẩm MP4 (sử dụng Google Flow Handoff / clip thật + FFprobe check), chạy live AI Video (nếu có quyền/ngân sách) và xác nhận UAT của người dùng.
- **Evidence**: `dotnet test` (29/29 PASS), `tmp/ult017-dbg-verify.json`, `tmp/ult017-rel-verify.json`, `tmp/bench-after-ui.json`, `tmp/screenshots/*.png`, [PERFORMANCE_AUDIT.md](PERFORMANCE_AUDIT.md), [P1_READINESS.md](P1_READINESS.md), [05_TESTING.md](SDLC/05_TESTING.md), [PROVIDERS.md](PROVIDERS.md), [GOOGLE_MODEL_MATRIX.md](GOOGLE_MODEL_MATRIX.md).
