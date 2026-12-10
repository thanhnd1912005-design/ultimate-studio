# Quyết định và giả định

- D001 (người dùng): Greenfield hoàn toàn mới, tách biệt project cũ.
- D002 (đã thống nhất): Desktop Windows, cloud-first, local tùy chọn, modular, multi-account/provider/model, quản lý credit và fallback, SDLC 7 bước.
- D003 (đề xuất bàn giao): `D:\Ultimate Studio`; nếu xung đột dữ liệu phải hỏi trước ghi đè. Stack chưa chốt; chọn sau Analysis.
- D004 (đề xuất bàn giao): ưu tiên lát cắt một clip thật trước toàn bộ studio. Ngân sách mặc định 0; POC chỉ chạy khi được phép.
- D005 (đã xác minh ngày 2026-12-10): Google Flow là ứng dụng web tiêu dùng chạy theo AI/Flow credits (50/ngày miễn phí, gói Plus/Pro/Ultra) và **không cung cấp public API**; tích hợp hợp lệ với Flow là luồng **Handoff → Import MP4**, không tự động hóa/scrape/lấy cookie.
- D006 (đã xác minh ngày 2026-12-10): Các endpoint Veo preview trên Gemini Developer API (`veo-3.1-*-preview`) đã ngừng hoạt động từ `2026-10-22`. Nguồn video API hợp lệ hiện nay gồm: `gemini-omni-1.2-flash` (Gemini Interactions API, ~$0.10/s ở 720p), `veo-3.1-generate-001` / Fast / Lite (Google Cloud Vertex AI, $0.05–$0.60/s), `MiniMax-H3` / `MiniMax-H3-Highspeed` (MiniMax Hailuo, $0.06–$0.13/s) và Kling AI (`kling.ai/dev`).
- D007 (đã xác minh ngày 2026-12-10): Phần cứng hiện tại (RTX 3050 6GB VRAM, RAM 11.71 GB với ~1.79 GB trống) không khả thi cho tạo video AI local làm nguồn chính; giữ kiến trúc Cloud-first và giữ footprint ứng dụng desktop nhẹ.
- D008 (người dùng phê duyệt ngày 2026-12-10): Chuyển sang `ULT-003` (Design) và cho phép tự chủ lập trình, build, test, sửa lỗi và Git commit local trong `D:\Ultimate Studio` (không push remote). Không phụ thuộc duy nhất vào Google Flow; ưu tiên tích hợp API thật khả thi (Gemini API `gemini-omni-1.2-flash`, Vertex AI Veo 3.1, MiniMax Hailuo, mở rộng qua registry/config, không hardcode nguồn AI) kết hợp hỗ trợ nhiều tài khoản/model/nhà cung cấp và tận dụng credit/hạn mức hiện có.
- D009 (người dùng phê duyệt ngày 2026-12-10): Triển khai mở Google Flow + Import MP4 chỉ với vai trò **dự phòng**, không coi là giải pháp sản xuất chính thức và không tuyên bố tạo video tự động đã hoàn thành khi người dùng vẫn phải tạo thủ công.
- D010 (người dùng phê duyệt ngày 2026-12-10): Kiến trúc modular bắt buộc tách biệt `Provider Adapter`, `Account Manager`, `Credit Manager`, `Production Engine` và `Fallback Router`; giữ gọn nhẹ, không phát triển quá phức tạp.
