# Kiến trúc dự kiến — chưa chốt stack

Chọn Electron/Tauri hoặc giải pháp Windows phù hợp sau Analysis; so sánh độ phức tạp, packaging, bảo mật, khả năng bảo trì. Ưu tiên modular monolith, không microservices sớm. Database cục bộ mới (SQLite là ứng viên), migration có version, thư mục asset cấu hình được. Không sao chép dependency/cấu hình cũ.

Layers: Desktop shell/UI → application services → production orchestrator → provider adapters / local editing → database & asset store. UI không truy cập secret trực tiếp. Nếu có backend localhost, bind loopback, xác thực nội bộ, quản lý lifecycle. Desktop IPC allowlist; không cho renderer thực thi lệnh tùy ý; xác minh input/path; không chạy admin mặc định.

## Hợp đồng adapter (định hướng, không áp đặt ngôn ngữ)
- capabilities(), health(), listModels(), estimate(request), quota(account) (UNKNOWN nếu không có API hỗ trợ), submit(request, idempotencyKey), status(jobId), fetchResult(jobId), cancel(jobId) khi hỗ trợ.
- Model metadata: provider, model ID, auth type, supported inputs, duration, ratio, resolution, reference/audio, pricing unit, quota scope, lastVerified, nguồn tài liệu.
- Phân loại lỗi: AUTH, QUOTA, RATE_LIMIT, TRANSIENT, UNKNOWN_SUBMISSION, POLICY, UNSUPPORTED, INVALID_INPUT, STORAGE, FATAL. Không retry policy/invalid input; không bypass.

## Dữ liệu tối thiểu
Project, Scene, Character, Asset, AccountReference, ProviderConfig, ModelCapability, Job, BudgetLedger, Checkpoint. Secret chỉ lưu qua kho bí mật hệ điều hành; database lưu reference. Job có request fingerprint, local ID, provider job ID, account ref, status, timestamps, error, estimated/actual cost, cost unit, artifact path. Ledger phân biệt credit/token/tiền và UNKNOWN. Không quy đổi tùy tiện giữa provider.

## State machine
DRAFT → READY → QUEUED → RUNNING → COMPLETED; nhánh WAITING, RETRYING, FAILED, BLOCKED, CANCELLED, RECOVERING, UNKNOWN_SUBMISSION. Persist trước khi gửi; khi timeout không biết đã nhận job hay chưa, reconcile bằng ID/idempotency nếu hỗ trợ, nếu không thì chờ xác minh thủ công. Không tự gửi lại. Sau restart reconcile job trước khi submit.

## Quy tắc thay đổi
Feature flags; provider registry độc lập; config tập trung; không hardcode giá, model, đường dẫn hay quota. Cache theo input/version/provider/model/reference/settings, chỉ tái sử dụng khi quyền và ngữ cảnh cho phép. Không tự xóa asset đang tham chiếu. Backup/migration/rollback được kiểm thử. Log có redaction. Không commit model weights, secrets, cache, video thành phẩm.
