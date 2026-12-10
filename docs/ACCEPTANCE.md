# Kiểm thử và nghiệm thu

- MVP: app mở trên Windows, chọn nguồn khả dụng, kiểm tra ngân sách, tạo một clip AI có chuyển động thật (nếu đã cấp quyền), preview, lưu MP4, đóng/mở lại không mất project. Import clip thật là luồng riêng; không đánh đồng với generate.
- v1.0: tạo phim nhiều cảnh, nhân vật được đối chiếu reference trực quan, giọng tự nhiên, audio/subtitle đồng bộ, sửa một cảnh không chạy lại cảnh khác, xuất MP4 mở được. Ghi thời gian và credit theo provider; chất lượng chủ quan do người dùng duyệt. Demo chó quê chỉ là đề xuất.
- Unit/integration: validation, adapter contract, budget concurrency, state transitions, cache invalidation, migration, secret redaction.
- Failure tests: hết credit, rate limit, auth, timeout không rõ đã submit, duplicate, model ngừng, mất mạng, crash/restart, disk full, export lỗi, fallback khác model. Dùng mock/fault injection có nhãn, không gây phí thật.
- UI/system: chạy app thật, kiểm tra các nút chính, progress thật, lỗi dễ hiểu. Test packaging, update/rollback nếu áp dụng. Security: không secret trong repo/log/renderer, local binding, input validation, least privilege.
- Evidence: task ID, commit, lệnh/test và kết quả, ảnh UI, đường dẫn clip/MP4, nguồn/model/job ID đã redaction, chi phí ước tính/thực tế hoặc UNKNOWN, giới hạn chưa kiểm thử. Không đưa secret vào evidence.
- Không PASS nếu chưa chạy; dùng NOT RUN/BLOCKED. Không chấm tiến độ bằng số file hay số dòng code. UAT chỉ DONE khi người dùng xác nhận.
