# 6. Deployment — Bản phát hành P0 (`0.2.1-p0`)

- **Ngày cập nhật**: `2026-12-10`
- **Thư mục Release mới nhất**: `D:\Ultimate Studio\release\p0-ai-integration\`
- **File thực thi**: `D:\Ultimate Studio\release\p0-ai-integration\UltimateStudio.exe`
- **FFmpeg & FFprobe đã cài**: `%LOCALAPPDATA%\UltimateStudio\tools\ffmpeg\ffmpeg.exe`, `ffprobe.exe`, `LICENSE.txt` (`BtbN/FFmpeg-Builds` GPLv3, xác minh SHA-256 `8306ac0c5f32d2b8888b85fb1e73dc3040745b95bae18b8975a3cb9fafaa601e`).
- **Migration DB**: Tự động nâng cấp `v1 → v2 → v3` kèm sao lưu `studio.db.bak.v<N>`.
- **Smoke test**: `release\p0-ai-integration\UltimateStudio.exe --verify-ui` đạt **PASS** (`ffmpegAvailable: true`, `ffprobeAvailable: true`, 7 PNG screenshots).
