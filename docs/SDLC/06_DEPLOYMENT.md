# 6. Deployment — Bản phát hành P0 AI Model Integration (`0.2.0-p0`)

- **Ngày phát hành**: `2026-12-10`
- **Thư mục Release mới nhất**: `D:\Ultimate Studio\release\p0-ai-integration\`
- **File thực thi**: `D:\Ultimate Studio\release\p0-ai-integration\UltimateStudio.exe`
- **Bản trước đó (Rollback)**: `D:\Ultimate Studio\release\r1-limited-preview\` (commit `bdd0a81`)

## Lệnh build phát hành
```powershell
$env:DOTNET_CLI_HOME = 'D:\Ultimate Studio\tmp\dotnet-home'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:NUGET_PACKAGES = 'D:\Ultimate Studio\tmp\nuget'
dotnet publish 'D:\Ultimate Studio\src\UltimateStudio.App\UltimateStudio.App.csproj' -c Release -o 'D:\Ultimate Studio\release\p0-ai-integration' --no-restore --disable-build-servers -m:1 /p:UseSharedCompilation=false
```

## Smoke test sau đóng gói
- Chạy `D:\Ultimate Studio\release\p0-ai-integration\UltimateStudio.exe --verify-ui=D:\Ultimate Studio\tmp\p0-rel-ui-verify.json` với `ULTIMATE_STUDIO_DATA_DIR=D:\Ultimate Studio\tmp\p0-rel-smoke-data`: **PASS**.
- **Lưu ý dữ liệu cũ**: Khi nâng cấp từ DB v1 lên v2, ứng dụng tự sao lưu `studio.db` thành `studio.db.bak.v1` trước khi chạy migration.
- **Tùy chọn cài FFmpeg cho Auto Editor**: Đặt `ffmpeg.exe` vào `PATH` hoặc `%LOCALAPPDATA%\UltimateStudio\tools\ffmpeg\ffmpeg.exe` rồi bấm **Kiểm tra lại FFmpeg** trong app.
