# 1. Planning — ULT-001

Trạng thái: **DONE** (2026-12-10)

## 1. Mục tiêu
Khởi tạo dự án Greenfield **Ultimate Studio** độc lập hoàn toàn tại `D:\Ultimate Studio` (tách biệt mã nguồn, Git, dữ liệu và môi trường với mọi dự án cũ). Xác nhận phạm vi MVP R1 (lát cắt dọc tạo/nhập một clip → preview → save), đánh giá tài nguyên máy Windows thực tế, xác định rủi ro, ngân sách và roadmap trước khi chuyển sang gate Analysis (ULT-002).

## 2. Phạm vi MVP (R1) và Ngoài phạm vi
Tham chiếu [PRODUCT.md](../PRODUCT.md) và [BACKLOG.md](../BACKLOG.md):
- **Trong phạm vi R1 (MVP lát cắt dọc)**:
  - `F01`: Desktop shell Windows (khởi chạy không cần mở CMD/trình duyệt thủ công, lưu/mở project bền vững).
  - `F02`: Provider/Model/Account registry tối thiểu (ít nhất một nguồn video khả thi sau Analysis, phân biệt rõ tài khoản/quyền và khả năng tạo trực tiếp so với handoff + import).
  - `F03`: Credit guard tối thiểu (ước tính hoặc hiển thị `UNKNOWN`, chặn gửi job vượt ngân sách hoặc ngoài quyền; mặc định ngân sách = 0).
  - `F04`: Video PRO tối thiểu (gửi T2V/I2V thật theo capability nếu có quyền & ngân sách, queue/status, preview video, save MP4, và luồng **import clip thật** độc lập).
  - `F09` tối thiểu: Persist trạng thái job trước khi submit, reconcile sau restart, lưu metadata và artifact local.
- **Ngoài phạm vi R1 (để R2–R5)**:
  - Toàn bộ pipeline nhiều cảnh, AI Director / Script / Storyboard (`F05`, `F06` → R2).
  - Voice/Audio TTS tiếng Việt nhiều vai, Auto Editor nối clip/phụ đề (`F07`, `F08` → R2).
  - Multi-account nâng cao, cache đa tầng, ledger đầy đủ (`F09` đầy đủ → R3).
  - Video reference, Pro tools (first/last frame, lip sync), Batch nâng cao (`F10–F12` → R4).
  - Marketplace, train model, workflow kéo thả, 4K nâng cao (`F13` → P2).
  - Không chốt stack (Electron/Tauri/WebView2...) trước khi hoàn tất gate Analysis (ULT-002).

## 3. Đánh giá nguồn lực máy Windows thực tế (lệnh chỉ đọc, 2026-12-10)
| Thành phần | Kết quả đo thực tế | Tác động kỹ thuật |
|---|---|---|
| Hệ điều hành | Microsoft Windows 11 Home Single Language, 10.0.26300 (64-bit) | Hỗ trợ WebView2/Electron/Python/.NET hiện đại |
| CPU | 12th Gen Intel(R) Core(TM) i5-12450HX (8 cores, 12 logical processors) | Đủ cho UI, orchestrator, FFmpeg encode nhẹ |
| RAM | 11.71 GB tổng (~12 GB), trống lúc kiểm tra: **1.79 GB** | **Ràng buộc quan trọng**: tránh kiến trúc ngốn RAM hoặc chạy model video local nặng; giữ footprint app nhẹ |
| GPU | NVIDIA GeForce RTX 3050 6GB Laptop GPU (6144 MiB VRAM, driver 581.86) + Intel UHD Graphics | 6 GB VRAM không phù hợp làm nguồn chính cho tạo video AI local chất lượng cao; xác nhận kiến trúc **Cloud-first** |
| Ổ đĩa | `D:\` trống **136.27 GB** (đã dùng 10.21 GB); `C:\` trống **54.3 GB** | `D:\Ultimate Studio` đủ không gian cho mã nguồn, SQLite, asset và clip MP4 |
| Công cụ có sẵn | `git 2.55.0.windows.4`, `node v26.13.1`, `npm` (`npm.cmd`; `npm.ps1` bị chặn bởi ExecutionPolicy), `Python 3.14.10`, `.NET SDK 9.0.313`, `winget` | Có sẵn Node, Python và .NET; không cần cài nặng ngay |
| Công cụ chưa có | `cargo`/`rustc` (NOT FOUND), `ffmpeg` (NOT FOUND), `pnpm` (NOT FOUND) | Nếu chọn Tauri sẽ phải cài Rust + MSVC Build Tools (~nhiều GB); R2 sẽ cần đóng gói/cung cấp FFmpeg |

## 4. Ngân sách và quyền hiện tại
- Ngân sách phát sinh mặc định: **0** (FREE / chưa duyệt chi phí).
- Không tự bật billing, không chạy job trả phí khi chưa có phê duyệt của người dùng.
- Chưa có API key, token hay quyền tài khoản nào được xác minh cho tạo video cloud.

## 5. Rủi ro chính
1. **R1 — Khả năng tích hợp Google Flow**: Flow subscription credit có thể không có API công khai hợp lệ tách biệt với Gemini API / Vertex AI (cần xác minh ở ULT-002; dự phòng là luồng handoff + import clip thật).
2. **R2 — Quyền và chi phí API video**: Veo qua Gemini API / Vertex AI và các nguồn thay thế (Kling, Seedance, Hailuo...) thường yêu cầu billing trả phí hoặc API key riêng; cần làm rõ ngay ở Analysis.
3. **R3 — Giới hạn RAM trống (1.79 GB / 11.71 GB)**: Máy người dùng có RAM trống thấp khi chạy nhiều tiến trình; thiết kế stack sau Analysis phải ưu tiên bộ nhớ gọn nhẹ và kiểm soát tiến trình con.
4. **R4 — PowerShell ExecutionPolicy**: Chặn chạy script `.ps1` như `npm.ps1`; lệnh automation/build trên Windows phải gọi `npm.cmd` hoặc binary trực tiếp.

## 6. Roadmap ngắn hạn
- **R0 (Feasibility)**: `ULT-001` (Planning — xong) → `ULT-002` (Analysis — xác minh provider, auth, giá, quota, chuẩn bị POC hoặc fallback import).
- **R1 (MVP một clip)**: `ULT-003` (Design — chốt stack, UX, schema, budget guard) → `ULT-004` (Implementation) → `ULT-005` (Testing) → `ULT-006` (Deployment EXE + smoke test) → `ULT-007` (Maintenance).
- **R2–R5**: Phim nhiều cảnh (`ULT-008`), Reliability/Multi-account (`ULT-009`), Pro tools (`ULT-010`), v1.0 (`ULT-011`).

## 7. Tiêu chí hoàn thành gate Planning (Gate Check)
- [x] Thư mục `D:\Ultimate Studio` an toàn (chưa tồn tại trước đó, không ghi đè dữ liệu khác).
- [x] Bộ tài liệu quản trị và Git độc lập được khởi tạo.
- [x] Đọc và xác nhận phạm vi MVP R1 vs ngoài phạm vi.
- [x] Đánh giá phần cứng/phần mềm Windows bằng lệnh chỉ đọc.
- [x] Ghi nhận ngân sách mặc định = 0, rủi ro và roadmap.
