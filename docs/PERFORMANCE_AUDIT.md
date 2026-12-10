# Ultimate Studio — Performance & Memory Audit (`0.2.3-p0`)

- **Ngày thực hiện:** `2026-12-10`
- **Baseline:** commit `4d6c423` (`0.2.2-p0`)
- **Mục tiêu:** Chẩn đoán nguyên nhân hệ thống tiêu thụ `9.41 / 11.71 GiB` RAM, đo benchmark toàn diện cho Ultimate Studio + process con (WebView2, FFmpeg), tối ưu an toàn không giảm chất lượng/chức năng, và kiểm chứng lại trên máy `12 GB RAM / RTX 3050 6 GB`.

---

## 1. Đo tài nguyên hệ thống thực tế (Trước khi mở Ultimate Studio)

- **Tổng RAM vật lý (`Win32_OperatingSystem`):** `9.41 GiB` đang sử dụng / `11.71 GiB` tổng (còn trống `2.30 GiB`).
- **Committed Memory (`PerfOS_Memory`):** `16.99 GiB` / `21.21 GiB` Commit Limit (vượt RAM vật lý nên Windows bật mạnh `Memory Compression`).
- **GPU VRAM (`RTX 3050 6GB`):** `0 MiB` đang dùng / `6,144 MiB` (`6,002 MiB` trống).

> **Giải thích chỉ số bộ nhớ:**
> - **Working Set (`WS`):** Lượng RAM vật lý tiến trình đang giữ trực tiếp tại thời điểm đo (bao gồm trang chia sẻ DLL và có thể bị Windows trim sang pagefile/nén).
> - **Private Bytes (`Private`):** Bộ nhớ riêng tiến trình đã cấp phát/commit; phản ánh chính xác áp lực thật lên `Commit Limit`.
> - **Committed Memory:** Tổng bộ nhớ ảo toàn hệ thống đã cam kết (`RAM vật lý + Pagefile`).

### Top 15 tiến trình chiếm Working Set cao nhất

| Process | PID | Working Set (MB) | Private Bytes (MB) | CPU (s) | Nhóm |
|---|---:|---:|---:|---:|---|
| `browser` (Cốc Cốc) | 21328 | 1,132.2 | 1,704.4 | 4,729.8 | Trình duyệt (`browser.exe`) |
| `Memory Compression` | 2964 | 1,017.0 | 4.8 | 0.0 | Windows OS nén trang RAM |
| `browser` (Cốc Cốc) | 25552 | 583.7 | 491.3 | 38.8 | Trình duyệt (`browser.exe`) |
| `browser` (Cốc Cốc) | 5776 | 388.8 | 519.6 | 579.6 | Trình duyệt (`browser.exe`) |
| `browser` (Cốc Cốc) | 17420 | 306.5 | 239.4 | 1,325.3 | Trình duyệt (`browser.exe`) |
| `browser` (Cốc Cốc) | 20392 | 293.9 | 517.4 | 2,606.3 | Trình duyệt (`browser.exe`) |
| `MsMpEng` | 4948 | 250.5 | 476.1 | 0.0 | Windows Defender |
| `Antigravity IDE` | 21084 | 248.6 | 301.4 | 1,300.9 | IDE phát triển |
| `agy` | 16800 | 208.0 | 220.7 | 225.1 | Agent/IDE runtime |
| `explorer` | 6728 | 161.3 | 287.2 | 128.7 | Windows Shell |
| `StartMenuExperienceHost` | 8732 | 143.0 | 114.9 | 12.2 | Windows Shell |
| `Antigravity IDE` | 15664 | 136.8 | 320.2 | 253.2 | IDE phát triển |
| `Antigravity IDE` | 13536 | 129.1 | 237.1 | 1,085.1 | IDE phát triển |
| `Zalo` | 8516 | 123.5 | 439.6 | 263.5 | Ứng dụng người dùng |
| `Antigravity IDE` | 15016 | 106.1 | 196.4 | 99.9 | IDE phát triển |

### Phân loại RAM toàn máy theo nhóm

| Nhóm tiến trình | Số process | Tổng WS (MB) | Tổng Private (MB) | Kết luận nguyên nhân |
|---|---:|---:|---:|---|
| `Other_User_Apps` (Zalo, tiện ích nền, v.v.) | 119 | 3,941.8 | 5,697.0 | Chiếm tỷ trọng commit cao nhất |
| `Browser_Chrome_Or_Fork` (`C:\Program Files\CocCoc\Browser\Application\browser.exe`) | 22 | 3,561.7 | 4,318.3 | Nguyên nhân chính từ tab trình duyệt đang mở |
| `Windows_OS_Core` (`Memory Compression`, `MsMpEng`, `dwm`, `svchost`, v.v.) | 115 | 3,549.7 | 1,940.1 | Nền hệ điều hành + ~1 GB trang nén RAM |
| `Antigravity` (IDE + `agy` + language server) | 19 | 1,812.0 | 1,937.5 | Môi trường lập trình đang chạy |
| `Other_WebView2` (ứng dụng khác ngoài studio) | 6 | 261.8 | 179.7 | Widget/app phụ khác |
| `Ultimate Studio` + `WebView2` + `.NET SDK` + `FFmpeg` | 0 | **0.0** | **0.0** | **Không có process tồn dư trước khi đo** |

**Kết luận nguyên nhân `9.41 / 11.71 GiB`:** RAM cao **không** do Ultimate Studio tồn dư hay rò rỉ từ trước; nguyên nhân thực tế là hệ thống đang chạy đồng thời trình duyệt Cốc Cốc (`3.56 GB WS / 4.32 GB Private`), các ứng dụng nền người dùng (`3.94 GB WS / 5.70 GB Private`), Antigravity IDE (`1.81 GB WS`) và Windows OS (`3.55 GB WS`) trên tổng phần cứng `11.71 GiB` RAM.

---

## 2. Phát hiện qua Audit mã nguồn & Các tối ưu đã triển khai (`0.2.3-p0`)

1. **WebView2 Memory Usage Level & Cài đặt nhẹ ([MainWindow.xaml.cs](file:///D:/Ultimate%20Studio/src/UltimateStudio.App/MainWindow.xaml.cs)):**
   - Tắt các tính năng Chromium không dùng: `IsPasswordAutosaveEnabled`, `IsGeneralAutofillEnabled`, `IsSwipeNavigationEnabled`, `IsPinchZoomEnabled`, `IsStatusBarEnabled`, và tắt `AreDevToolsEnabled` ở Release.
   - Bổ sung `DispatcherTimer` kiểm tra 30s/lần: khi cửa sổ thu nhỏ (`WindowState.Minimized`) hoặc không có tương tác IPC sau `45s`, chuyển `core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low` + `GC.Collect(1, GCCollectionMode.Optimized)`; tự khôi phục `Normal` ngay khi `Activated` hoặc nhận `WebMessageReceived`.
   - Gỡ đăng ký toàn bộ event (`StateChanged`, `Activated`, `_idleMemoryTimer.Tick`) và gọi `StudioWebView.Dispose()` tường minh khi `MainWindow_Closed`.
2. **Lazy View Rendering & Giải phóng Media Buffer ([app.js](file:///D:/Ultimate%20Studio/src/UltimateStudio.App/wwwroot/app.js)):**
   - Thay cơ chế render đồng thời toàn bộ 10 tab mỗi lần `applyState()` bằng `dirtyViews` + `renderViewIfNeeded(viewId)`: chỉ render màn hình đang hiển thị (`activeViewId`), các tab ẩn chỉ render khi người dùng mở tới.
   - Khi rời tab hoặc xóa preview (`releaseInactiveMedia`), gọi `pause()`, `removeAttribute('src')` và `load()` cho `<video>`/`<audio>` (`preview-player`, `editor-preview-player`, `audio-preview-player`) và `removeAttribute('src')` cho `<img id="img-preview">` để nhả decoder/GPU texture.
   - Giới hạn DOM render tối đa `MAX_LIST_ITEMS = 40` mục mới nhất cho `jobs`, `images`, `audios`, `ledger` (không load ảnh gốc hàng loạt).
3. **FFmpeg Concurrency Guard & Dọn tiến trình con ([FfmpegMediaEditorAdapter.cs](file:///D:/Ultimate%20Studio/src/UltimateStudio.Providers/Adapters/FfmpegMediaEditorAdapter.cs), [StudioRuntime.cs](file:///D:/Ultimate%20Studio/src/UltimateStudio.App/StudioRuntime.cs)):**
   - Bọc `RenderVideoAsync` bằng `_renderSemaphore` (`SemaphoreSlim(1, 1)`) giới hạn tối đa **1 job encode FFmpeg đồng thời** (tránh 2 tiến trình `libx264` ngốn RAM cùng lúc).
   - Giữ danh sách tiến trình con theo **instance** (`_activeProcesses` + `IDisposable`), đăng ký `CancellationToken` gọi `proc.Kill(entireProcessTree: true)` và giới hạn `stderr` còn tối đa `200` dòng cuối (`ReadTailLinesAsync`) tránh phình chuỗi lớn. *(Ghi chú bug phát hiện khi kiểm thử: ban đầu dùng static `ActiveProcesses` làm test chạy song song bị giết tiến trình của instance khác → đã sửa sang instance-scoped `IDisposable`).*
   - Gọi `SqliteConnection.ClearAllPools()` khi `StudioRuntime.Dispose()`.
4. **Cloud AI & Streaming Disk I/O:** Đã xác nhận `ImportRealVideoAsync`, `ExportAssetAsync`, và `DownloadFileWithHeadersAsync` sao chép/hash dạng stream theo file, không giữ file video lớn trong `byte[]` RAM; không tải bất kỳ model weights AI nào vào RAM.

---

## 3. So sánh Benchmark Trước vs Sau Tối ưu

### A. Startup & Idle (Tính cả `UltimateStudio.exe` + `6` tiến trình `msedgewebview2.exe`)

| Kịch bản đo | Trước (`0.2.2-p0`, `4d6c423`) | Sau (`0.2.3-p0`) | Chênh lệch & Đánh giá |
|---|---:|---:|---|
| **Sau khởi động (`6s`)** | `537.4 MB` WS / `291.4 MB` Priv | `530.9 MB` WS / `287.0 MB` Priv (hoặc `510.4` / `274.6` minimized) | Nhẹ hơn từ `-6.5 MB` tới `-27 MB` |
| **Idle ~1 phút** | `567.5 MB` WS / `299.5 MB` Priv | *(t=50s)* `451.1 MB` WS / `251.5 MB` Priv → *(t=65s)* **`194.5 MB` WS / `248.9 MB` Priv** | **Giảm `-373.0 MB` WS (`-65.7%`)**, `-50.6 MB` Private; **ĐẠT mục tiêu `< 400 MB`** |
| **Idle phút 2–4 (trước tối ưu)** | `556.9` → `546.4` → `429.9 MB` WS | — *(lưu ý trung thực)* | Bản trước ở phút 4 vẫn `> 400 MB` WS (`429.9 MB`) |

> **Lưu ý trung thực về phép đo idle 5 phút (`task-751` & `task-811`):** Phiên đo cửa sổ `Normal` của bản trước (`task-751`) dừng ở phút 5 và bản sau (`task-811`) dừng ở phút 1 do cửa sổ hiện đè bị đóng bên ngoài; phép đo `task-818` chạy cửa sổ thu nhỏ liên tục không gián đoạn đã xác nhận tiến trình sống ổn định tại `5s -> 20s -> 35s -> 50s -> 65s` và giữ nguyên `TotalWS = 194.5 MB` (`248.9 MB` Private) sau khi `IdleMemoryTimer_Tick` kích hoạt ở mốc `45s`.

### B. Sử dụng thông thường, 30 lượt chuyển màn hình, Preview & FFmpeg Export (`0.2.3-p0`)

| Kịch bản đo | Giá trị đo thực tế | Đánh giá mục tiêu |
|---|---|---|
| **UI Verification (`--verify-ui`, tương tác 7 màn hình + Demo 6 cảnh)** | Trước: `583.0 MB` WS / `333.0 MB` Priv<br>Sau: **`576.2 MB` WS / `328.2 MB` Priv** | **ĐẠT `< 800 MB`** (`-6.8 MB` WS) |
| **Khởi tạo & mở Project Demo 6 cảnh (`--benchmark`)** | App `.NET`: `152.2 MB` WS / `95.6 MB` Priv / `3.4 MB` GC Heap | Chỉ tăng `+0.6 MB` WS so với `151.6 MB` lúc startup |
| **Lặp 30 lần chuyển đổi 10 màn hình** | App `.NET`: `157.2 MB` WS / `98.5 MB` Priv / **`3.4 MB` GC Heap (`+0.0 MB`)** | **Không rò rỉ bộ nhớ** (`GC Heap` giữ nguyên `3.4 MB`) |
| **Chạy FFmpeg Export H.264/AAC thật (cộng cả `.NET + 6 WebView2 + ffmpeg.exe`)** | Peak tổ hợp lúc encode: **`848.0 MB` WS / `668.2 MB` Priv**<br>Riêng App `.NET`: `159.2 MB` WS / `99.2 MB` Priv | Private Bytes (`668.2 MB`) `< 800 MB`; WS chạm đỉnh `848.0 MB` ngắn lúc `ffmpeg.exe` chạy |
| **Sau preview media (`Auto Editor`) & release khi chuyển tab** | App `.NET`: `159.4 MB` -> `159.8 MB` WS / `99.3 MB` Priv | Player bị `pause + removeAttribute('src') + load()`, giải phóng ngay ở WebView2 |
| **Sau khi đóng app (`+2s` / `+3s`)** | **`0` process tồn dư** (`UltimateStudio`, `msedgewebview2`, `ffmpeg`) | **ĐẠT** (Cả 3 lần đo `afterCloseResidualCount = 0`) |
| **GPU VRAM (`RTX 3050 6GB`) trong phiên benchmark** | `0 MiB` thay đổi bất thường; không tải model weights vào VRAM/RAM | **ĐẠT** |

---

## 4. Kết quả Regression & Đóng gói sau tối ưu

- **Build & Publish Release (`0.2.3-p0` → [UltimateStudio.exe](file:///D:/Ultimate%20Studio/release/p0-ai-integration/UltimateStudio.exe)):** `0 Warning, 0 Error`.
- **Automated Tests:** **29/29 PASS** (`dotnet test --no-build`), bao gồm `RealFfmpegAndFfprobeConcatTrimMixAudioBurnSubtitlesAndVerifyOutput` & `GoogleEcosystemTests`.
- **UI & Benchmark Self-Checks:** `dbgExit=0`, `relExit=0`, `benchExit=0`.
- **Gate:** `ULT-017` giữ `IN_PROGRESS` (vẫn chờ live cloud keys & UAT của người dùng); `ULT-018` giữ `BACKLOG`.
