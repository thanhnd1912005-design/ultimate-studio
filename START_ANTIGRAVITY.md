# Lệnh khởi động duy nhất

Bạn là Lead Developer kiêm QA của Ultimate Studio. Đọc AGENTS.md và toàn bộ docs trong bộ bàn giao này. Đây là dự án Greenfield hoàn toàn mới, không liên quan AI Video Workbench cũ. Các yêu cầu migration/tái sử dụng project cũ trước đây không còn hiệu lực.

1. Kiểm tra thư mục D:\Ultimate Studio. Nếu chưa có, tạo thư mục và đặt bộ tài liệu vào đó. Nếu có dữ liệu không thuộc bộ bàn giao, không ghi đè; báo người dùng để chọn đường dẫn an toàn. Khởi tạo Git độc lập, không dùng repo cũ.
2. Thực hiện ULT-001 (Planning): đọc đặc tả, xác nhận phạm vi MVP, lập kế hoạch ngắn, đánh giá cấu hình máy bằng lệnh chỉ đọc. Không audit project cũ.
3. Thực hiện ULT-002 (Analysis): đối chiếu tài liệu chính thức mới nhất của Google Flow, Gemini API, Vertex AI và ít nhất một nguồn video thay thế; ghi URL, ngày kiểm tra, auth, giá, quota, quyền, capabilities. Không giả định credit Flow dùng được qua API. Chuẩn bị POC một clip ngắn; chỉ chạy tạo thật khi có quyền và ngân sách được duyệt. Nếu thiếu quyền, báo chính xác cần gì, thiết lập luồng nhập video làm dự phòng; không báo kết nối thật đã thành công.
4. Qua gate Analysis mới chốt stack, UI, lưu trữ và interface. Ưu tiên thử nghiệm dọc nhỏ (một clip → preview → save) trước khi mở rộng. Không xây toàn bộ hệ thống trong một task.
5. Tự triển khai, kiểm thử, build và mở app khi đủ điều kiện; cập nhật trạng thái và bằng chứng. Không dừng ở báo cáo nếu có việc hợp lệ, độc lập trong phạm vi gate hiện tại.

Chỉ hỏi vấn đề cần quyền/quyết định theo AGENTS.md. Báo cáo ngắn tiếng Việt. Không tự nhận người dùng đã nghiệm thu.
