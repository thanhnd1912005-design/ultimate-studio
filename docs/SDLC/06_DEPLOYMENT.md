# 6. Deployment — ULT-006 (R1 Limited Preview)

- **Trạng thái**: **DONE (R1 Limited Preview)** (`2026-12-10`)
- **Phiên bản**: `0.1.0-r1-limited-preview`
- **Thư mục phát hành**: `D:\Ultimate Studio\release\r1-limited-preview\` (ignored khỏi Git theo `.gitignore`)
- **File thực thi chính**: `D:\Ultimate Studio\release\r1-limited-preview\UltimateStudio.exe`

---

## 1. Lệnh build phát hành Windows
```powershell
$env:DOTNET_CLI_HOME = 'D:\Ultimate Studio\tmp\dotnet-home'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:NUGET_PACKAGES = 'D:\Ultimate Studio\tmp\nuget'
dotnet publish 'D:\Ultimate Studio\src\UltimateStudio.App\UltimateStudio.App.csproj' -c Release -o 'D:\Ultimate Studio\release\r1-limited-preview' --no-restore --disable-build-servers -m:1 /p:UseSharedCompilation=false
```

## 2. Yêu cầu môi trường & Đường dẫn dữ liệu
- **Hệ điều hành**: Windows 11 / Windows 10 (64-bit).
- **Runtime yêu cầu**: `.NET 9 Desktop Runtime` (đã có `.NET 9.0.313`) và `Microsoft Edge WebView2 Runtime` (đã có `158.0.4370.61`).
- **Thư mục dữ liệu người dùng mặc định**: `%LOCALAPPDATA%\UltimateStudio\` (chứa `data\studio.db`, `secrets\`, `assets\`, `logs\`, `webview2\`). Có thể override bằng biến môi trường `ULTIMATE_STUDIO_DATA_DIR`.

## 3. Cách mở, sao lưu và gỡ bỏ
- **Mở app**: Nhấp đúp `UltimateStudio.exe` trong `D:\Ultimate Studio\release\r1-limited-preview\` (không mở CMD hay trình duyệt localhost thủ công).
- **Sao lưu / Rollback**: DB tự sao lưu `studio.db.bak.v<N>` trước migration; để rollback bản binary, checkout commit Git trước đó và `dotnet publish` lại.
- **Gỡ bỏ**: Xóa thư mục `release\r1-limited-preview` (và `%LOCALAPPDATA%\UltimateStudio` nếu muốn xóa dữ liệu dự án).

## 4. Smoke Test bản Release
- Đã chạy `release\r1-limited-preview\UltimateStudio.exe --verify-ui=tmp\release-ui-verify.json` với `ULTIMATE_STUDIO_DATA_DIR=tmp\release-smoke-data`:
  - Kết quả: **PASS** (nạp `proj-default`, 5 providers, khóa 6 mục R2, Credit Guard khóa ở `$0 Free`, tạo project mới, lưu DPAPI secret, cập nhật budget `$1.00`, mở khóa nút gửi API với ước lượng `$0.24 USD`).
- **UAT**: `NOT RUN` (chưa tự đánh dấu nghiệm thu; chờ người dùng trực tiếp trải nghiệm).
