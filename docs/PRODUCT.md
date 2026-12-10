# Đặc tả sản phẩm

Ultimate Studio là ứng dụng Windows Desktop (.exe), dark mode, tiếng Việt; người dùng không cần mở CMD, trình duyệt localhost hoặc engine thủ công. Tham khảo bố cục VEO3 Flow Studio từ https://youtu.be/Kf_ZCXkOlXY và https://ai.fibusvideo.com/; đây là tham chiếu trải nghiệm, không phải đặc tả giao thức đã xác minh. Không sao chép mã nguồn/tài nguyên trái phép.

## Luồng nghiệp vụ
Ý tưởng/kịch bản/prompt/video tham khảo → AI Director → kịch bản/lời thoại → Character Bible → phân cảnh và thời lượng → kiểm tra provider/ngân sách → storyboard → tạo video chuyển động → âm thanh → dựng phim → QC → MP4. Ước lượng lời thoại trước khi khóa thời lượng. Sửa một cảnh chỉ làm mất hiệu lực các đầu ra phụ thuộc cảnh đó. Không giới hạn cứng tổng thời lượng 30 giây; clip tuân theo giới hạn model.

## Chế độ
Quick: nhập ý tưởng, chọn phong cách/thời lượng/ngân sách. Pro: chỉnh từng cảnh, prompt, model, nhân vật, giọng, timeline. Batch: nhập nhiều prompt, hàng đợi, tiến độ, retry từng job, preview, lưu. Dùng chung dữ liệu và production engine.

## Phạm vi theo ưu tiên
| ID | Mức | Chức năng | Tiêu chí chính |
|---|---|---|---|
| F01 | P0 | Desktop shell | Mở app, dịch vụ tự quản lý, lưu project |
| F02 | P0 | Provider/Model/Account | Một provider video thật, tài khoản hợp lệ, capability rõ, nhiều tài khoản khi được hỗ trợ |
| F03 | P0 | Credit guard | Ước tính và giới hạn; không gửi job ngoài quyền |
| F04 | P0 | Video PRO | T2V hoặc I2V thật theo capability, queue, preview, save, import |
| F05 | P0 | Script/Prompt | Tạo và sửa kịch bản, phân cảnh, prompt |
| F06 | P0 | Character/Image | Character Bible, reference, storyboard; kiểm tra bằng đầu ra |
| F07 | P0 | Voice/Audio | Kho giọng, nghe thử, tiếng Việt tự nhiên, nhiều vai, đồng bộ |
| F08 | P0 | Auto Editor | Nối clip, audio, phụ đề, xuất MP4 |
| F09 | P0 | Recovery/Library | Checkpoint, resume, cache, fallback, metadata |
| F10 | P1 | Video reference | Nhập video hoặc link được phép; phân tích nội dung/phong cách và sáng tạo mới |
| F11 | P1 | Pro tools | First/last frame, extension, lip sync, timeline nâng cao theo capability |
| F12 | P1 | Batch/Series nâng cao | Nhiều project, template, tối ưu chất lượng/chi phí |
| F13 | P2 | Mở rộng | Marketplace, train model, workflow kéo thả, 4K nâng cao |

MVP R1 chỉ gồm lát cắt F01–F04 và F09 tối thiểu, không phải toàn bộ P0. P0 đầy đủ là mục tiêu v1.0. Không triển khai P2 trước khi P0 đạt. Demo đề xuất: hai chú chó quê Việt Nam hành xử hài hước như người, 3–6 cảnh, thời lượng linh hoạt theo ngân sách, không coi đây là giới hạn sản phẩm.

## UX
Sidebar: Tổng quan, Dự án, AI Director, Nhân vật, Tạo ảnh, Video PRO, Giọng AI, Thư viện, Editor, Tài khoản/Credit, Cài đặt. Video PRO: tham số và prompt bên trái, queue/history và lưới preview bên phải. Chỉ bật chức năng có thật, hiển thị lý do khi chưa khả dụng. Mọi thao tác tốn credit hiển thị ước tính hoặc UNKNOWN và yêu cầu quyền phù hợp.
