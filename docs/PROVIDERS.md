# Nguồn AI, credit và dự phòng

Trạng thái cập nhật ngày **2026-12-10** (sau bước xác minh tài liệu ở `ULT-002`). Chưa có nguồn cloud nào được chạy POC thật trên máy do ngân sách mặc định = `0` và chưa có API key/GCP credentials trong môi trường.

| Công đoạn | Ứng viên chính | Dự phòng |
|---|---|---|
| Script/vision | Gemini (cần xác minh model text/vision khi vào R2) | LLM/vision API khác hoặc local phù hợp |
| Image/reference | Nano Banana / Imagen (cần xác minh khi vào R2) | FLUX hoặc nguồn ảnh hợp lệ khác |
| Video (tích hợp API thật) | **Gemini Omni 1.2 Flash** (`gemini-omni-1.2-flash`, Interactions API) hoặc **Vertex AI Veo 3.1** (`veo-3.1-generate-001` / Fast / Lite) | **MiniMax Hailuo** (`MiniMax-H3` / `MiniMax-H3-Highspeed`), **Kling AI**; **Import MP4** từ Google Flow handoff |
| Voice | TTS tiếng Việt phù hợp (xác minh ở R2) | VieNeu-TTS hoặc nguồn TTS hợp lệ khác |
| Editing | FFmpeg (chưa cài trên máy; đóng gói/cài ở R2) | Phục hồi checkpoint, xuất từng đoạn |

## Kết quả xác minh video chính & dự phòng (2026-12-10)
1. **Google Flow (`labs.google/fx` / `flow.google`) — `HANDOFF_ONLY` (Không có API công khai)**
   - Dùng Flow AI Credits theo tài khoản người dùng (50/ngày miễn phí; Plus +200/tháng; Pro +1.000/tháng; Ultra +10.000–25.000/tháng).
   - Không có public developer API. Không dùng Flow credit trực tiếp qua API, không trích xuất cookie/scrape.
   - Cơ chế hợp lệ duy nhất: **Handoff** prompt/reference → mở Flow để người dùng tự tạo → **Import MP4** → tiếp tục dựng. Không tuyên bố đây là tích hợp tạo video trực tiếp.
2. **Gemini Developer API — Veo 2 / 3 / 3.1 Preview — `RETIRED` (ngừng từ 2026-10-22)**
   - Các endpoint `veo-3.1-generate-preview`, `veo-3.1-fast-generate-preview`, `veo-3.1-lite-generate-preview` trên Gemini Developer API đã ngừng hoạt động ngày `22/10/2026`.
3. **Gemini Developer API — `gemini-omni-1.2-flash` — `VERIFIED_DOCS / NO_LOCAL_AUTH`**
   - URL: `https://ai.google.dev/pricing` (Interactions API `/v1beta/interactions`).
   - Auth: `GEMINI_API_KEY` (Paid Tier; không hỗ trợ Free Tier cho video; thuê bao AI Pro/Ultra có thể claim credit API hàng tháng trong AI Studio sau khi thiết lập prepay tối thiểu).
   - Giá: Video output `$17.50 / 1M tokens` (~5.792 tok/s ở 720p ≈ `~$0.10/giây`), Input `$1.50 / 1M tokens`, Text output `$9.00 / 1M tokens`. Clip tối đa 15s + native audio.
4. **Vertex AI — Veo 3.1 (`veo-3.1-generate-001` GA, Fast/Lite) — `VERIFIED_DOCS / NO_LOCAL_AUTH`**
   - URL: `https://cloud.google.com/gemini-enterprise-agent-platform/docs/reference/veo` và `https://cloud.google.com/gemini-enterprise-agent-platform/pricing`.
   - Auth: GCP Project + Billing + OAuth/Service Account (`GOOGLE_APPLICATION_CREDENTIALS`).
   - Giá: Lite `$0.05–$0.08/s`; Fast `$0.10–$0.30/s`; Standard GA `$0.20/s` (không audio) hoặc `$0.40/s` (720p/1080p có audio) / `$0.60/s` (4K). Chỉ tính phí khi request thành công (`200 OK`). Clip 4/6/8s @ 24fps, 720p/1080p/4K, C2PA.
5. **MiniMax Hailuo (`MiniMax-H3`, `MiniMax-H3-Highspeed`) — `VERIFIED_DOCS / NO_LOCAL_AUTH`**
   - URL: `https://platform.minimax.io` (`POST /v1/video_generation`).
   - Auth: `Bearer <MINIMAX_API_KEY>`, ví Pay-As-You-Go (gói M Plan không bao gồm H3 video).
   - Giá: `MiniMax-H3` `$0.08/s` (768p), `$0.13/s` (2K); `Highspeed` `$0.06/s` (768p); 5 ảnh reference đầu miễn phí. Clip 4–15s + stereo audio.
6. **Kling AI (Kling 4.0 / 3.0 / 2.5) — `VERIFIED_DOCS / NO_LOCAL_AUTH`**
   - URL: `https://kling.ai/dev`.
   - Auth: API Key + gói Resource Pack nạp trước.
7. **Local video trên RTX 3050 6GB — `NOT_FEASIBLE` làm nguồn chính**
   - 6 GB VRAM + ~1.79 GB RAM trống không đáp ứng yêu cầu tạo video AI nhanh, ổn định; giữ kiến trúc Cloud-first.

Chi tiết bảng xác minh đầy đủ nằm trong [docs/SDLC/02_ANALYSIS.md](SDLC/02_ANALYSIS.md).

## Chính sách tài khoản và ngân sách
Nhiều tài khoản Google/provider hợp lệ, người dùng chọn tài khoản theo project và quyền của từng tài khoản. Không tự chuyển tài khoản nhằm né quota; có thể chuyển nguồn độc lập đã được duyệt nếu phù hợp điều khoản và mục đích. Không lấy mật khẩu/cookie trái phép. FREE: không phí API mới; ECONOMY: tối ưu credit; BALANCED: cân bằng; QUALITY: chất lượng trong ngân sách. Mặc định không phát sinh phí/credit tiêu hao khi chưa duyệt. Số dư không xác minh được hiển thị UNKNOWN. Guard kiểm tra và giữ chỗ ngân sách trước submit, ghi nhận actual khi có; chặn gửi song song vượt ngân sách.

## Fallback matrix
| Sự cố | Hành động |
|---|---|
| Hết credit/quota | Pause, giữ tiến độ; đề xuất nguồn khác hợp lệ, hoặc đợi reset |
| Rate limit | Retry-After, backoff có giới hạn, không chuyển tài khoản để né |
| Timeout sau submit | Reconcile job trước, không gửi trùng |
| Auth hết hạn | Yêu cầu đăng nhập lại |
| Model lỗi/ngừng | Chọn nguồn tương thích đã duyệt; kiểm tra character/style/audio |
| Mất mạng | Checkpoint, tiếp tục phần local độc lập |
| GPU/ổ đĩa quá tải | Dừng an toàn, không tự xóa, báo lựa chọn |
| Crash/restart | Resume và reconcile |
| Cảnh lỗi chất lượng | Chỉ tạo lại cảnh lỗi trong ngân sách |
| Không nguồn khả dụng | BLOCKED, cho import thủ công; không tạo kết quả giả |

Đổi provider không bảo đảm đồng nhất nhân vật: giữ ảnh, mô tả, trang phục, giọng; yêu cầu duyệt nếu chất lượng hoặc chi phí thay đổi đáng kể. Local video chỉ khả dụng nếu kiểm chứng phần cứng/model và chất lượng, không giả định RTX 3050 đáp ứng.
