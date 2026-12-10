# 2. Analysis — ULT-002

- **Trạng thái**: **BLOCKED (POC tạo thật)** — Xác minh tài liệu chính thức & cấu hình thực tế: **DONE** (`2026-12-10`); chạy POC tạo video thật: **BLOCKED** do ngân sách mặc định = `0` và chưa có API key / tài khoản cloud được cấp quyền trong workspace.
- **Ngày kiểm tra**: `2026-12-10`

---

## 1. Cấu hình thực tế và quyền truy cập trên máy Windows (đã đo chỉ đọc)
Kế thừa đo đạc phần cứng từ [01_PLANNING.md](01_PLANNING.md) và bổ sung kiểm tra runtime/auth ngày `2026-12-10`:
- **Hệ điều hành**: Windows 11 Home Single Language 64-bit (`10.0.26300`)
- **CPU / GPU / RAM / Ổ đĩa**: Intel i5-12450HX, RTX 3050 6GB Laptop GPU, RAM 11.71 GB (trống **1.79 GB** lúc kiểm tra), `D:\` trống **136.27 GB**
- **Runtime đã cài sẵn**:
  - Microsoft Edge WebView2 Runtime: `158.0.4370.61`
  - `node`: `v26.13.1`, `npm.cmd`: `11.20.0` (`npm.ps1` bị chặn bởi ExecutionPolicy)
  - `Python`: `3.14.10`
  - `.NET SDK`: `9.0.313`
  - `git`: `2.55.0.windows.4`
- **Công cụ chưa có**: `gcloud`, `ffmpeg`, `cargo`/`rustc`, `pnpm`
- **Biến môi trường & plugin auth hiện tại**:
  - `GEMINI_API_KEY`: `False` (chưa thiết lập)
  - `GOOGLE_API_KEY`: `False` (chưa thiết lập)
  - `GOOGLE_CLOUD_PROJECT`: `False` (chưa thiết lập)
  - `GOOGLE_APPLICATION_CREDENTIALS`: `False` (chưa thiết lập)
  - `MINIMAX_API_KEY`: `False` (chưa thiết lập)
  - `KLING_ACCESS_KEY`: `False` (chưa thiết lập)
  - Plugin accounts (`list_plugin_accounts`): không có tài khoản đăng nhập được khai báo.
- **Ngân sách được duyệt**: `0` (không tự bật billing, không gửi job trả phí).

---

## 2. Đặc tả yêu cầu phần mềm (SRS) và Yêu cầu phi chức năng (NFR)

### 2.1 Yêu cầu chức năng — Lát cắt MVP R1 (`F01`–`F04`, `F09` tối thiểu)
1. **Shell & Project (`F01`)**: Ứng dụng Windows Desktop tự khởi chạy UI + dịch vụ nội bộ, không yêu cầu người dùng mở CMD hoặc trình duyệt thủ công; tạo/mở/lưu project bền vững trên đĩa.
2. **Provider/Model/Account Registry (`F02`)**: Khai báo rõ capability, auth type, đơn vị chi phí, giới hạn và trạng thái thật (`AVAILABLE` / `UNCONFIGURED` / `HANDOFF_ONLY` / `BLOCKED`) của từng nguồn video; tách biệt tài khoản/project.
3. **Credit Guard (`F03`)**: Ước tính chi phí trước khi submit (hoặc hiển thị `UNKNOWN`), giữ chỗ ngân sách atomic, chặn tuyệt đối job vượt ngân sách duyệt (mặc định = `0`) hoặc thiếu quyền.
4. **Video PRO lát cắt một clip (`F04`)**:
   - **Luồng 1 (Tạo trực tiếp qua API thật — khi có key & ngân sách)**: nhập prompt (hoặc ảnh đầu vào nếu model hỗ trợ) → estimate → submit với idempotency/local job ID → poll trạng thái thật → tải MP4 → preview → lưu project/xuất file.
   - **Luồng 2 (Dự phòng bắt buộc — Handoff & Import clip thật)**: tạo prompt/tham số chuẩn để người dùng mở Google Flow (hoặc công cụ ngoài) tự tạo bằng subscription của họ → import file MP4 thật vào project → preview → lưu metadata rõ nguồn `IMPORTED` (tuyệt đối không gán nhãn là API generate).
5. **Recovery & Persistence tối thiểu (`F09`)**: Lưu job vào DB local trước khi gọi API; sau crash/restart tiến hành reconcile trạng thái job đang chạy thay vì gửi trùng; lưu trữ asset và metadata có cấu trúc.

### 2.2 Yêu cầu chức năng — Định hướng v1.0 (`F05`–`F09` đầy đủ — ngoài phạm vi R1)
- AI Director / Script / Phân cảnh / Character Bible / Storyboard (`F05`, `F06`).
- Kho giọng TTS tiếng Việt nhiều vai, nghe thử và đồng bộ (`F07`).
- Auto Editor (FFmpeg) nối clip, âm thanh, phụ đề, xuất MP4 hoàn chỉnh (`F08`).
- Cache thông minh theo fingerprint, multi-account đầy đủ, Budget Ledger hoàn chỉnh (`F09`).

### 2.3 Yêu cầu phi chức năng (NFR)
- **Tài nguyên & RAM (NFR-01)**: Máy đích có RAM trống thấp (~1.79 GB). App phải giữ footprint bộ nhớ nhẹ, không chạy model AI video local nặng trên RTX 3050 6GB, kiểm soát tiến trình con và giải phóng handle/buffer video sau preview.
- **Bảo mật (NFR-02)**: Secret/API key chỉ lưu qua kho bí mật Windows (DPAPI / Windows Credential Manager) hoặc cấu hình ngoài Git; frontend/renderer không bao giờ đọc trực tiếp secret; backend nếu chạy localhost chỉ bind `127.0.0.1` với xác thực nội bộ; log bắt buộc redaction.
- **Độ tin cậy & Idempotency (NFR-03)**: Persist-before-submit; không tự động retry các lỗi `POLICY` / `INVALID_INPUT` / `AUTH`; timeout sau submit chuyển sang `UNKNOWN_SUBMISSION` để reconcile, không tự gửi trùng gây tốn tiền hai lần.
- **Trung thực trạng thái (NFR-04)**: Phân biệt rõ `REAL`, `PARTIAL`, `MOCK`, `NOT IMPLEMENTED`, `BLOCKED`. Nút chưa có nguồn khả dụng phải khóa kèm lý do rõ ràng.

---

## 3. Bảng xác minh nguồn video (cập nhật 2026-12-10)

| Tên / Model | URL chính thức | Ngày kiểm tra | Auth | Quota scope | Billing / Credit unit | Giá tham khảo | Capabilities | Điều khoản | Quyền thực tế trên máy | Kết quả POC | Blocker | Fallback |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| **Google Flow** (Web Studio: Veo / Gemini Omni) | `https://labs.google/fx` / `https://flow.google` | 2026-12-10 | Google Account (consumer web login) | 50 credit miễn phí/ngày (không cộng dồn, có thể giới hạn giờ cao điểm); AI Plus +200/tháng; AI Pro +1.000/tháng; AI Ultra +10.000–25.000/tháng | Flow AI Credits (subscription + top-up Google One) | Free $0; Plus $4.99/tháng; Pro $19.99/tháng; Ultra $99.99–$199.99/tháng | T2V, I2V, extension, upscale (4K ở gói cao) qua giao diện web | **Không có API công khai**; chỉ dùng qua web/app; 18+, theo vùng hỗ trợ; cấm scrape/cookie extraction | Không kiểm tra phiên trình duyệt; không có API endpoint | **NOT SUPPORTED (API)** | Không tồn tại public API chính thức; không thể dùng Flow credit qua API | Handoff prompt + mở Flow thủ công → Import MP4 vào Ultimate Studio |
| **Gemini Developer API — Veo 2 / 3 / 3.1 Preview** (`veo-3.1-generate-preview`, `-fast-`, `-lite-`) | `https://ai.google.dev/pricing` | 2026-12-10 | Gemini API Key (`GEMINI_API_KEY`) | Trước đây có RPM/concurrency riêng | Per-second | Đã ngừng | T2V/I2V (lịch sử) | **Đã đóng cửa (Shut down) ngày 22/10/2026** | N/A | **RETIRED** | Endpoint Veo preview trên Gemini Developer API đã ngừng hoạt động từ 22/10/2026 | Chuyển sang `gemini-omni-1.2-flash` (Gemini API) hoặc Veo 3.1 GA trên Vertex AI |
| **Gemini Developer API — Gemini Omni 1.2 Flash** (`gemini-omni-1.2-flash`) | `https://ai.google.dev/pricing` (Interactions API `/v1beta/interactions`) | 2026-12-10 | Gemini API Key (`GEMINI_API_KEY`), bắt buộc Paid Tier | Paid Tier RPM/TPM theo project | Token output video (USD / 1M tokens) | Input `$1.50`/1M; Text out `$9.00`/1M; **Video out `$17.50`/1M** (~5.792 tok/s ở 720p ≈ **~$0.10/giây**) | Multimodal input (text/image/video) → clip video tối đa **15 giây** + native audio; sửa/mở rộng đa lượt qua `previous_interaction_id` | Không có Free Tier cho video; gói AI Pro/Ultra có thể claim monthly Gemini API credit sau prepay tối thiểu (vd. $5) | `GEMINI_API_KEY` = chưa có; ngân sách = `0` | **NOT RUN (BLOCKED)** | Thiếu `GEMINI_API_KEY` Paid Tier và chưa duyệt ngân sách POC | Import MP4 hoặc dùng Vertex AI / MiniMax khi được cấp quyền |
| **Vertex AI / Gemini Platform — Veo 3.1** (`veo-3.1-generate-001` GA; Fast/Lite variants) | `https://cloud.google.com/gemini-enterprise-agent-platform/docs/reference/veo` & `.../pricing` | 2026-12-10 | GCP Project + Billing + OAuth / Service Account (`GOOGLE_APPLICATION_CREDENTIALS`) | Regional quota (vd. `us-central1`, ~10–50 RPM / 50 TPM mặc định; hỗ trợ Provisioned Throughput GSUs) | Theo giây video thành công (`200 OK`) | Lite: `$0.05–$0.08`/s; Fast: `$0.10–$0.30`/s; Standard GA: `$0.20`/s (no audio), **`$0.40`/s** (720p/1080p w/ audio), `$0.60`/s (4K) | T2V, I2V, first/last frame, reference images, clip extension, 4/6/8s @ 24fps, 720p/1080p/4K, 16:9 & 9:16, audio, C2PA | Google Cloud Terms; chỉ tính tiền khi `200 OK`; tài khoản GCP mới có thể có $300 trial credit | Chưa cài `gcloud`, chưa có `GOOGLE_CLOUD_PROJECT`, `GOOGLE_APPLICATION_CREDENTIALS`, ngân sách = `0` | **NOT RUN (BLOCKED)** | Thiếu GCP Project có Billing + credentials và chưa duyệt ngân sách POC | Dùng `gemini-omni-1.2-flash`, MiniMax-H3 hoặc Import MP4 |
| **MiniMax Hailuo** (`MiniMax-H3`, `MiniMax-H3-Highspeed`) | `https://platform.minimax.io` (`POST /v1/video_generation`) | 2026-12-10 | `Authorization: Bearer <MINIMAX_API_KEY>` | Theo tier tài khoản Pay-As-You-Go | Prepaid wallet theo giây video | `MiniMax-H3`: **`$0.08`/s** (768p), `$0.13`/s (2K); `Highspeed`: **`$0.06`/s** (768p); 5 ảnh ref đầu miễn phí (`+$0.04`/ảnh thêm) | T2V, I2V (first/last frame), reference-to-video, 4–15s @ 24fps, 768p/2K, native stereo audio miễn phí | Pay-As-You-Go (gói M Plan không bao gồm H3 video); link tải có hạn (vd. 9 giờ) | `MINIMAX_API_KEY` = chưa có; ngân sách = `0` | **NOT RUN (BLOCKED)** | Thiếu `MINIMAX_API_KEY` đã nạp wallet và chưa duyệt ngân sách | Kling AI hoặc Import MP4 |
| **Kling AI** (Kling 4.0 / 3.0 / 2.5 series) | `https://kling.ai/dev` (`https://kling.ai/dev/api-key`) | 2026-12-10 | API Key từ Developer Console | Theo gói Resource Pack | Prepaid API Resource Packages (Basic/Pro/General/Flagship) | Tính theo giây / độ phân giải / model tier theo gói nạp | T2V, I2V, multi-keyframe, motion control, 720p–4K/HDR tùy gói | Cần mua trước Resource Pack hoặc hợp đồng doanh nghiệp | `KLING_ACCESS_KEY` = chưa có; ngân sách = `0` | **NOT RUN (BLOCKED)** | Thiếu API key và gói Resource Pack trả trước | MiniMax-H3 hoặc Import MP4 |
| **Local Video Model** (trên RTX 3050 6GB) | N/A | 2026-12-10 | Local | Phần cứng máy người dùng | Không phí API | 0 | Hạn chế nghiêm trọng | N/A | RTX 3050 6GB VRAM, RAM trống ~1.79 GB | **NOT FEASIBLE** | 6 GB VRAM + ~1.79 GB RAM trống không đủ chạy model video AI hiện đại ổn định/nhanh | Cloud-first + Import MP4 |

---

## 4. So sánh sơ bộ ứng viên Stack cho R1 (chuẩn bị cho ULT-003 Design — chưa chốt)
Vì RAM trống đo được chỉ ở mức **1.79 GB / 11.71 GB** và máy chưa có `cargo`/`rustc`:

| Tiêu chí | Phương án A: `.NET 9 + WebView2` (hoặc WPF/WebView2) | Phương án B: `Node.js (v26) + Local WebView2 / Edge App Mode` hoặc `Electron` | Phương án C: `Tauri (Rust + WebView2)` |
|---|---|---|---|
| Công cụ có sẵn trên máy | `.NET 9.0.313` + `WebView2 158` (đã có đủ) | `Node v26.13.1` + `WebView2 158` (có sẵn); Electron cần tải binary (~100+ MB) | `cargo`/`rustc` **chưa có** (phải cài Rust + MSVC Build Tools vài GB) |
| Mức tiêu thụ RAM | Thấp–Trung bình (dùng chung WebView2 hệ thống, không kèm Chromium riêng) | Electron tốn ~150–300 MB RAM nền (kèm Chromium); Node+WebView2 nhẹ hơn | Rất thấp, nhưng chi phí toolchain build lớn |
| Đóng gói `.exe` Windows | Tốt (single-file / installer gọn, Credential Manager/DPAPI chuẩn Windows) | Electron Builder dễ nhưng file lớn; Node+WebView2 cần wrapper hoặc `pkg`/SEA | Tốt nếu đã cài xong toolchain |
| Hệ sinh thái SDK AI | Google GenAI / HTTP REST rất dễ, SQLite tốt (`Microsoft.Data.Sqlite`) | SDK chính thức Google (`@google/genai`) ưu tiên JS/TS & Python; SQLite (`node:sqlite` có sẵn trên Node mới hoặc `better-sqlite3`) | Cần tự viết HTTP client hoặc gọi sidecar |

*Ghi chú*: Quyết định chốt stack chính thức sẽ được thực hiện tại **ULT-003 (Design)** ngay sau khi qua gate Analysis.

---

## 5. Kết quả POC, Blocker và Điều kiện qua Gate Analysis

### 5.1 Blocker hiện tại cho POC tạo video thật
1. **Chưa có ngân sách được duyệt**: mặc định = `0` theo `AGENTS.md`.
2. **Chưa có credentials của bất kỳ nguồn khả thi nào**:
   - Để chạy POC chi phí thấp nhất (~`$0.40` cho 1 clip 4s) qua **Gemini API (`gemini-omni-1.2-flash`)**: cần 1 `GEMINI_API_KEY` thuộc Paid Tier (hoặc credit AI Pro/Ultra đã kích hoạt trên AI Studio) + duyệt ngân sách thử nghiệm (vd. `$0.50–$1.00`).
   - Hoặc qua **MiniMax Hailuo (`MiniMax-H3-Highspeed`)** (~`$0.24` cho 1 clip 4s 768p): cần 1 `MINIMAX_API_KEY` có số dư Pay-As-You-Go + duyệt ngân sách thử nghiệm.
   - Hoặc qua **Vertex AI (`veo-3.1-generate-001` / Fast / Lite)** (~`$0.20–$1.60` cho 1 clip 4s): cần GCP Project đã bật Billing (hoặc $300 trial credit) + Service Account / `gcloud` auth + duyệt ngân sách thử nghiệm.
3. **Google Flow**: xác nhận **không có public API**; chỉ hỗ trợ dưới dạng **Handoff + Import MP4**, không thay thế được tích hợp API trực tiếp.

### 5.2 Phương án tiếp tục (cần người dùng quyết định)
- **Lựa chọn 1 (Đạt gate tích hợp trực tiếp — khuyến nghị)**: Người dùng duyệt mức ngân sách POC nhỏ (vd. `$1` hoặc dùng trial/promo credit hợp lệ) và cung cấp/cấu hình API key ngoài workspace (vd. `GEMINI_API_KEY` Paid Tier cho `gemini-omni-1.2-flash`, hoặc `MINIMAX_API_KEY`, hoặc GCP Vertex AI) để chạy POC tạo 1 clip thật 4 giây → có bằng chứng MP4 thật rồi chuyển ngay sang `ULT-003`.
- **Lựa chọn 2 (R1 Import-only có hạn chế)**: Nếu người dùng muốn giữ ngân sách = `0` tuyệt đối lúc này, xác nhận đồng ý xây dựng R1 theo chế độ **Handoff (mở Google Flow) + Import MP4 thật** (vẫn thiết kế sẵn adapter interface cho `gemini-omni-1.2-flash` / `Vertex Veo` / `MiniMax-H3` ở trạng thái chưa cấu hình, không dùng mock để giả kết nối thật).

---

## 6. Gate Check ULT-002
- [x] Đối chiếu tài liệu chính thức Google Flow, Gemini API, Vertex AI, MiniMax Hailuo, Kling AI (có URL & ngày `2026-12-10`).
- [x] Kiểm tra quyền thực tế và runtime/auth trên Windows (không đọc/in bí mật).
- [x] Xác nhận Google Flow không có API công khai; Veo 3.1 Preview trên Gemini Developer API đã ngừng ngày 22/10/2026; xác định các ứng viên khả thi hiện hành.
- [ ] **Chờ quyết định người dùng**: Duyệt ngân sách + key để chạy POC clip thật, HOẶC xác nhận đi tiếp `ULT-003` với bản R1 Handoff/Import-only (hạn chế).
