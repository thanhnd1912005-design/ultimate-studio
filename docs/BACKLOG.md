# Backlog và release gates

WIP = 1 nhiệm vụ chính. Trạng thái BACKLOG / READY / IN_PROGRESS / TESTING / BLOCKED / DONE. Mỗi task bổ sung scope/out-of-scope, dependency, risk, acceptance, evidence trước code.

| Task | Phase/release | Ưu tiên | Mục tiêu và điều kiện nghiệm thu | Trạng thái |
|---|---|---|---|---|
| ULT-001 | Planning/R0 | P0 | Workspace/Git mới, mục tiêu, phạm vi, nguồn lực, rủi ro, roadmap | DONE |
| ULT-002 | Analysis/R0 | P0 | Xác minh nguồn video chính/dự phòng, auth, credit; ghi nhận blocker POC trả phí và phương án dự phòng | DONE |
| ULT-003 | Design/R1 | P0 | Chốt stack, UX luồng một clip, schema, tách Provider Adapter / Account Manager / Credit Manager / Production Engine / Fallback Router | DONE |
| ULT-004 | Implementation/R1 | P0 | Desktop shell và lát cắt video thật: adapter API thật + registry + credit guard + fallback/handoff import + preview + save | DONE |
| ULT-005 | Testing/R1 | P0 | Test E2E, budget, retry/recovery, UI Desktop thực tế; evidence phân biệt rõ REAL API vs Handoff/Import | IN_PROGRESS |
| ULT-006 | Deployment/R1 | P0 | Build Windows, mở app, hướng dẫn UAT | BACKLOG |
| ULT-007 | Maintenance/R1 | P0 | Thu phản hồi, phân loại lỗi và lập vòng kế | BACKLOG |
| ULT-008 | R2 | P0 | Script, character, storyboard, nhiều cảnh, voice, edit/export thành phim | BACKLOG |
| ULT-009 | R3 | P0 | Multi-account, fallback, cache, ledger, recovery hoàn chỉnh | BACKLOG |
| ULT-010 | R4 | P1 | Reference video, timeline và batch nâng cao theo nhu cầu | BACKLOG |
| ULT-011 | R5 | P0 | Tổng kiểm thử, UAT, EXE, release v1.0 | BACKLOG |

## Chi tiết task hiện tại: ULT-005
- **Scope**: Hoàn tất kiểm thử E2E lát cắt R1 (đã đạt 13/13 unit/integration test và UI Desktop smoke verification); chạy thử tạo 1 clip cloud thật nếu người dùng cung cấp API key + duyệt ngân sách, hoặc hoàn tất nghiệm thu luồng Import MP4 + đóng gói ở `ULT-006`.
- **Out-of-scope**: Mở rộng tính năng R2+, tự ý phát sinh phí API khi ngân sách = `0`.
- **Dependency**: [04_IMPLEMENTATION.md](SDLC/04_IMPLEMENTATION.md) (`ULT-004` DONE).
- **Risk**: E2E live cloud API chưa chạy do chưa cấp key/ngân sách; không được tuyên bố tích hợp cloud thật đã kiểm chứng end-to-end khi chưa có clip tải từ API thật.
- **Evidence**: [05_TESTING.md](SDLC/05_TESTING.md), kết quả `dotnet test` (13/13) và `tmp/ui-verify.json`.

R0: feasibility; R1: MVP một clip; R2: phim nhiều cảnh; R3: độ tin cậy/credit; R4: công cụ chuyên nghiệp; R5: v1.0. Mỗi release đi qua SDLC phù hợp. Import-only có thể phát hành bản hạn chế nếu người dùng đồng ý, nhưng không đạt gate tích hợp trực tiếp. Không bắt đầu R4 khi P0 còn blocker nghiêm trọng.
