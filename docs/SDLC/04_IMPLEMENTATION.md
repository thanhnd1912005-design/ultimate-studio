# 4. Implementation — R1 & P0 AI Model Integration

- **Trạng thái**: **DONE** (`2026-12-10`)
- **Tasks**: `ULT-004` (R1 Shell), `ULT-012`..`ULT-016` (P0 AI Model Integration)

## 1. Thành phần đã triển khai
- **Core (`src/UltimateStudio.Core/`)**: mở rộng `ModelTaskType`, `ModelRuntimeStatus`, `CostSourceType`, `SceneDraft`, `StageRoutingConfig`, `CreditManager` (cho phép `FREE_QUOTA`/`LOCAL`/`HANDOFF` ở `$0`), `FallbackRouter` theo `ModelTaskType`, `ProductionEngine` (`RunScriptStageAsync`, `RunImageStageAsync`, `RunVoiceStageAsync`, `RunAutoEditStageAsync`, First/Last Frame & Ref2V guards).
- **Providers (`src/UltimateStudio.Providers/`)**:
  - `providers.catalog.json` (15 models thuộc 9 provider: Google AI Studio Text, Google AI Studio TTS, Cloudflare Workers AI, Gemini Omni, MiniMax Hailuo, Vertex AI Veo 3.1, Kling AI, Google Flow Handoff, FFmpeg Local).
  - Adapters mới: `GeminiTextAdapter.cs`, `GeminiTtsAdapter.cs` (kèm đóng gói PCM → RIFF WAV), `CloudflareFluxAdapter.cs`, `FfmpegMediaEditorAdapter.cs`.
  - Video Adapters cập nhật hỗ trợ `LastFrameImagePath` & `ReferenceImagePaths` theo capability.
- **Storage (`src/UltimateStudio.Storage/`)**: `SqliteStudioRepository.cs` migration `v2` (tự sao lưu `studio.db.bak.v1`, thêm cột cho `model_capabilities`, bảng `stage_routing`, bảng `script_scenes`), `DpapiSecretStore.cs`, `RedactedStudioLogger.cs`.
- **App & Desktop UI (`src/UltimateStudio.App/`)**: mở khóa và kết nối đầy đủ trên giao diện WebView2 (`Model Center`, `AI Director`, `Tạo ảnh & Nhân vật`, `Video PRO`, `Giọng AI`, `Auto Editor`, `Multi-Account & Smart Credit Guard`, `Dự án`, `Tổng quan`, `Cài đặt`).

## 2. Trạng thái trung thực từng chức năng
| Chức năng | Trạng thái | Ghi chú |
|---|---|---|
| Desktop shell, SQLite migration v2, DPAPI, LogRedactor | **REAL** | Kiểm thử thật qua Restart + Release EXE |
| AI Model Center (CRUD, bật/tắt, mặc định, routing, test) | **REAL** | Lưu SQLite, đổi model không sửa `ProductionEngine` |
| Smart Credit Manager (`FREE_QUOTA` ở `$0`, khóa `PAID_API`) | **REAL** | Kiểm thử đồng thời nguyên tử & `$0` guard |
| `Gemini Flash-Lite` + AI Director | **REAL (Code) / NOT_RUN_LIVE** | Đã nối UI & test fault-injection; chờ API key AI Studio |
| `Gemini 3.8 Flash TTS` + Voice Studio | **REAL (Code) / NOT_RUN_LIVE** | Đã nối UI, chặn `3.1-flash-tts-preview` (`Deprecated`), test WAV; chờ API key |
| `Cloudflare FLUX.1 Schnell` + Image Studio | **REAL (Code) / NOT_RUN_LIVE** | Đã nối UI & test Account ID + Token; chờ Cloudflare credentials |
| Video PRO (`Gemini Omni`, `MiniMax`, `Vertex`, `Kling`) | **REAL (Code) / NOT_RUN_LIVE** | Chờ API key & ngân sách trả phí |
| Google Flow Handoff + Import MP4 thật | **REAL (FALLBACK)** | Không tuyên bố tạo tự động |
| `FFmpeg` Auto Editor | **REAL (Code) / UNAVAILABLE** | Máy chưa có `ffmpeg.exe`; đã test pipeline với stub editor |
