# Ultimate Studio — Google AI Ecosystem Integration Architecture

**Cập nhật:** 2026-12-10  
**Trạng thái triển khai:** P0 Google Ecosystem Core + Discovery + Smart Router + Assisted Flow Handoff đã cài đặt mã nguồn; kiểm thử live cloud API đang `NOT_RUN_LIVE` (chưa có API key người dùng trên máy).

---

## 1. Phân biệt 3 Kênh Quyền Truy Cập Google Độc Lập

Ngay cả khi người dùng sở hữu cùng một tài khoản Google, Ultimate Studio quản lý độc lập 3 kênh quyền truy cập và thanh toán khác nhau trong `AccountManager` (`GoogleAccessChannel`):

| Kênh (`GoogleAccessChannel`) | Phương thức xác thực | Phạm vi model & quota | Chi phí & Kiểm soát tại ngân sách $0 |
|---|---|---|---|
| **1. Google AI Studio API** (`GoogleAiStudioApi`) | API Key (`x-goog-api-key`) qua DPAPI | Gemini Flash/Flash-Lite/Pro (`:generateContent`), Gemini TTS, Gemma 4 hosted (Free Tier), Gemini Omni 1.2 Flash (Paid Tier) | Cho phép model `FreeQuota` đã xác minh ở $0. Chặn model `PaidApi` (Nano Banana, Omni, Lyria). |
| **2. Google Flow / Subscription** (`GoogleFlowSubscription`) | Đăng nhập trình duyệt người dùng trên `labs.google/fx/tools/flow` (**KHÔNG** thu thập mật khẩu hay cookie) | Google Flow Web Studio (Free 50 credits/ngày, AI Plus +200/tháng, Pro +1,000/tháng, Ultra +10k–25k/tháng) | **NO Public API.** Chỉ vận hành qua chế độ **Assisted Production** (xuất Character Bible + Scene Prompts → mở web → Import MP4 vào đúng Scene). Không quy đổi Flow Credits sang USD. |
| **3. Google Cloud Vertex AI** (`GoogleCloudVertexAi`) | GCP Project ID + Location + OAuth Access Token (`DPAPI`) | Veo 3.1 (`veo-3.1-lite-generate-preview`, `veo-3.1-fast-generate-001`, `veo-3.1-generate-001`), Imagen 4 | Yêu cầu GCP Billing (hoặc Trial $300 GCP hợp lệ). **Bị chặn ở ngân sách $0.** |

---

## 2. Google Account Capability Discovery (`GET /v1beta/models`)

- Endpoint chính thức: `GET https://generativelanguage.googleapis.com/v1beta/models?pageSize=200` (header `x-goog-api-key`, phân trang qua `nextPageToken`).
- **0 token tiêu tốn:** Chỉ truy vấn danh sách metadata model từ API key được kết nối; **không** gửi batch requests sinh nội dung để dò quyền.
- Đối chiếu kết quả trả về với `providers.catalog.json` và phân loại trung thực:
  - `AdapterSupported`: Model đã có trong danh mục, API key nhìn thấy endpoint và có adapter C# đang hoạt động.
  - `Discovered`: Model mới được Google bổ sung hoặc chưa có adapter triển khai (chưa coi là sẵn sàng sản xuất).
  - `Deprecated`: Phát hiện model ngừng hoạt động (`gemini-3.1-flash-lite-preview`, `gemini-3.1-flash-tts-preview`, `lyria-realtime-exp`, hoặc mô tả chứa deprecated/discontinued).
- Dữ liệu đồng bộ được lưu bền vững trong bảng SQLite `account_discovered_models` cùng dấu thời gian `last_synced_at` trên `account_references`.

---

## 3. Smart Model Router & 3 Chế độ Định tuyến

`SmartModelRouter` (`ISmartModelRouter`) chọn model theo chức năng sản xuất dựa trên: ngân sách dự án, quyền hạn tài khoản, trạng thái Discovery/Entitlement, hỗ trợ tiếng Việt, trạng thái lỗi gần nhất và `AdapterSupported`.

1. **`FREE_MODE` (Mặc định bắt buộc ở ngân sách $0):** Chỉ dùng nguồn `FREE_QUOTA`, `LOCAL` hoặc `HANDOFF`. **Cấm tuyệt đối** tự chuyển sang `PaidApi` khi nguồn miễn phí hết quota (trả về `BLOCKED` rõ nguyên nhân).
2. **`BALANCED_MODE`:** Ưu tiên `FreeQuota` / `Local`, dùng `PaidApi` tiết kiệm (như Veo 3.1 Lite / Nano Banana 2) chỉ khi đã duyệt ngân sách > $0.
3. **`QUALITY_MODE`:** Ưu tiên chất lượng cao nhất (`Gemini 3.8 Pro`, `Veo 3.1 Standard/Fast`, `Gemini Omni 1.2 Flash`) trong giới hạn ngân sách đã duyệt.

---

## 4. Smart Credit Manager & Tách Biệt Đơn Vị Tài Nguyên

- Phân tách rạch ròi các đơn vị: `USD`, `API_TOKENS`, `API_REQUESTS`, `DAILY_QUOTA`, `RATE_LIMIT`, `FLOW_CREDITS`, `SUBSCRIPTION_ENTITLEMENT`, `LOCAL_COMPUTE`, `UNKNOWN`.
- Bộ ước tính theo dự án (`EstimateProjectCostAsync`) xuất 4 phương án (`Free Assisted`, `Tiết kiệm`, `Cân bằng`, `Chất lượng cao`) kèm cảnh báo minh bạch rằng **hiện chưa có API tạo video chuyển động AI nào miễn phí hoàn toàn** (`HasFreeVideoApiAvailable = false`).

---

## 5. Google Flow Assisted Production Handoff

- `BuildProductionHandoffBundleAsync` gom `Character Bible` (ngoại hình, trang phục, giọng đọc, ảnh tham chiếu) + danh sách từng `Scene` (Visual, Action, Camera, Tỉ lệ, Thời lượng, Lời thoại, Audio Instruction, Negative Prompt) thành một gói Markdown copy 1 lần hoặc copy từng cảnh.
- `ImportSceneVideoHandoffAsync` cho phép Import file MP4 vào đúng `SceneDraft`, tự động chạy `ffprobe` kiểm tra độ phân giải, phát hiện ngay cảnh báo **sai tỉ lệ** (ví dụ clip ngang `1280x720` đưa vào cảnh dọc `9:16`) và cho phép ghi đè / tạo lại riêng từng cảnh mà không mất tiến độ các cảnh khác.

---

## 6. Kết quả Audit Hệ Sinh Thái Google (Xác minh 2026-12-10)

- **Hoạt động miễn phí trực tiếp qua Google AI Studio API:** `gemini-3.8-flash`, `gemini-3.5-flash-lite`, `gemini-3.1-flash-lite`, `gemma-4-31b-it`, `gemma-4-26b-a4b-it`, `gemini-3.8-flash-tts`, `gemini-3.8-flash-lite-tts` (TTS free giới hạn chặt ~10 RPD). Các model này dùng được tại Việt Nam và hỗ trợ tiếng Việt.
- **Yêu cầu Paid Tier (KHÔNG có Free Tier API):** Tất cả model tạo ảnh API của Google (`gemini-nano-banana-3`, `gemini-nano-banana-2.1`, `gemini-3.1-flash-image`, `gemini-3-pro-image`, `imagen-4.0-generate-001`), tạo nhạc (`lyria-3.5`, `lyria-3-clip-preview`) và video API (`gemini-omni-1.2-flash`, Vertex AI `veo-3.1-*`). Key miễn phí gọi các model ảnh/video/nhạc này sẽ nhận HTTP 429 (`limit: 0`).
- **Đã ngừng hoạt động (`Deprecated`):** `gemini-3.1-flash-lite-preview` (25/05/2026), `gemini-3.1-flash-tts-preview`, `lyria-realtime-exp`, và các preview Veo trên Gemini Developer API (đóng 22/10/2026 — nay Veo chỉ chạy trên Vertex AI hoặc consumer Flow).
- **Điều khoản thương mại:** Google không tuyên bố quyền sở hữu đối với đầu ra. Ở **Free Tier**, dữ liệu đầu vào/đầu ra có thể được dùng để cải thiện sản phẩm; ở **Paid Tier**, dữ liệu không dùng để huấn luyện mô hình.
