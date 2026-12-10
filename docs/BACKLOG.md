# Backlog và release gates

WIP = 1 nhiệm vụ chính. Trạng thái BACKLOG / READY / IN_PROGRESS / TESTING / BLOCKED / DONE. Mỗi task bổ sung scope/out-of-scope, dependency, risk, acceptance, evidence trước code.

| Task | Phase/release | Ưu tiên | Mục tiêu và điều kiện nghiệm thu | Trạng thái |
|---|---|---|---|---|
| ULT-001 | Planning/R0 | P0 | Workspace/Git mới, mục tiêu, phạm vi, nguồn lực, rủi ro, roadmap | DONE |
| ULT-002 | Analysis/R0 | P0 | Xác minh nguồn video chính/dự phòng, auth, credit; ghi nhận blocker POC trả phí và phương án dự phòng | DONE |
| ULT-003 | Design/R1 | P0 | Chốt stack, UX luồng một clip, schema, tách Provider Adapter / Account Manager / Credit Manager / Production Engine / Fallback Router | DONE |
| ULT-004 | Implementation/R1 | P0 | Desktop shell và lát cắt video thật: adapter API thật + registry + credit guard + fallback/handoff import + preview + save | IN_PROGRESS |
| ULT-005 | Testing/R1 | P0 | Test E2E, budget, retry/recovery, UI Desktop thực tế; evidence phân biệt rõ REAL API vs Handoff/Import | BACKLOG |
| ULT-006 | Deployment/R1 | P0 | Build Windows, mở app, hướng dẫn UAT | BACKLOG |
| ULT-007 | Maintenance/R1 | P0 | Thu phản hồi, phân loại lỗi và lập vòng kế | BACKLOG |
| ULT-008 | R2 | P0 | Script, character, storyboard, nhiều cảnh, voice, edit/export thành phim | BACKLOG |
| ULT-009 | R3 | P0 | Multi-account, fallback, cache, ledger, recovery hoàn chỉnh | BACKLOG |
| ULT-010 | R4 | P1 | Reference video, timeline và batch nâng cao theo nhu cầu | BACKLOG |
| ULT-011 | R5 | P0 | Tổng kiểm thử, UAT, EXE, release v1.0 | BACKLOG |

## Chi tiết task hiện tại: ULT-004
- **Scope**: Khởi tạo solution `.NET 9` (`Core`, `Providers`, `Storage`, `App` WPF+WebView2, `Tests`), hiện thực 5 module tách biệt, catalog provider cấu hình ngoài (`gemini_omni`, `vertex_veo`, `minimax_hailuo`, `kling_ai`, `google_flow_handoff`), DPAPI secret store, SQLite migrations, Credit Guard, Production Engine + Reconcile, UI dark mode tiếng Việt, bộ test tự động và kiểm thử app Desktop thực tế.
- **Out-of-scope**: AI Director/Script/Storyboard, Character Bible, TTS tiếng Việt, Auto Editor FFmpeg (để R2); tự động hóa/scrape Google Flow; tạo video thật trả phí khi chưa có key/ngân sách duyệt.
- **Dependency**: [03_DESIGN.md](SDLC/03_DESIGN.md) (`ULT-003` DONE).
- **Risk**: Cần restore NuGet (`Microsoft.Web.WebView2`, `Microsoft.Data.Sqlite`, `System.Security.Cryptography.ProtectedData`, `xunit`) từ internet vào cache workspace; kiểm soát RAM WebView2 và kiểm thử giao diện Desktop thực tế trên Windows 11.
- **Evidence**: Solution build sạch, `dotnet test` đạt, kết quả chạy thật `UltimateStudio.App.exe` và [04_IMPLEMENTATION.md](SDLC/04_IMPLEMENTATION.md).

R0: feasibility; R1: MVP một clip; R2: phim nhiều cảnh; R3: độ tin cậy/credit; R4: công cụ chuyên nghiệp; R5: v1.0. Mỗi release đi qua SDLC phù hợp. Import-only có thể phát hành bản hạn chế nếu người dùng đồng ý, nhưng không đạt gate tích hợp trực tiếp. Không bắt đầu R4 khi P0 còn blocker nghiêm trọng.
