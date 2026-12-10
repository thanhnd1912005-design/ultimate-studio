# Ultimate Studio — Khảo sát Phần cứng & Khả năng Sẵn sàng P1 (`P1_READINESS`)

- **Ngày khảo sát:** `2026-12-10`
- **Phạm vi:** Chỉ khảo sát cấu hình máy hiện tại phục vụ lập kế hoạch P1 (`ULT-018`); **không** tải model weights và **không** cài đặt môi trường P1 trong `ULT-017`.

---

## 1. Cấu hình phần cứng đo thực tế

| Thành phần | Giá trị đo thực tế | Ghi chú kỹ thuật |
|---|---|---|
| **CPU** | `12th Gen Intel(R) Core(TM) i5-12450HX` | 8 Cores / 12 Logical Processors, Max Clock `2400 MHz` |
| **GPU rời** | `NVIDIA GeForce RTX 3050 6GB Laptop GPU` | VRAM `6,144 MiB` (~`6 GB`), trống `6,002 MiB` khi idle, Driver `581.86` |
| **GPU tích hợp** | `Intel(R) UHD Graphics` | Driver `32.0.101.7026` |
| **CUDA (`nvidia-smi`)** | Có phần cứng & driver NVIDIA (`581.86`) | Chưa cài CUDA Toolkit / PyTorch riêng cho AI local |
| **RAM hệ thống** | Tổng `11.71 GiB` (`12,283,768 KB` ≈ `12 GB`) | RAM vật lý trống lúc khảo sát: `2,412,792 KB` (**~`2.30 GiB`**) |
| **Ổ đĩa D (`D:\`)** | Trống **`135.85 GiB`** (`145,864,146,944 bytes`) | Đã dùng `10.64 GiB` — đủ chứa source + assets + venv P1 gọn nhẹ |
| **Ổ đĩa C (`C:\`)** | Trống **`63.53 GiB`** (`68,210,634,752 bytes`) | Đủ cho cache hệ thống và `%LOCALAPPDATA%\UltimateStudio` |
| **Python** | `Python 3.14.10` | `C:\Users\admin\AppData\Local\Programs\Python\Python314\python.exe` (Lưu ý: các thư viện AI/PyTorch ở P1 cần tạo `venv` Python `3.10–3.12` hoặc dùng binary C++ như `whisper.cpp` / `llama.cpp`) |
| **FFmpeg & FFprobe** | Đã cài sẵn (`N-129746-g840e827cc0-20261209`) | `%LOCALAPPDATA%\UltimateStudio\tools\ffmpeg\` (`libx264`, `aac`, `subtitles`) |

---

## 2. Đánh giá khả năng chạy Local cho từng công nghệ P1

| Công nghệ P1 | Đánh giá khả thi | Phân tích theo RTX 3050 6GB + 12 GB RAM (~2.3 GiB trống) | Đề xuất cho P1 (`ULT-018`) |
|---|---|---|---|
| **Faster Whisper** | **KHẢ THI TỐT** | Bản `small` / `medium` (`int8` hoặc `whisper.cpp` CUDA/CPU) chỉ tốn ~`0.5–1.8 GB` VRAM và ít RAM; chạy rất nhanh để tạo SRT chính xác tiếng Việt. | **Ưu tiên triển khai P1** (ưu tiên `whisper.cpp` CLI hoặc venv Python 3.11–3.12 tách biệt). |
| **VieNeu-TTS** | **KHẢ THI CÓ ĐIỀU KIỆN** | Yêu cầu ~`1–2 GB` VRAM; chạy ổn trên RTX 3050 6GB nếu đóng bớt app ăn RAM. Tuy nhiên Gemini 3.8 Flash TTS (Free Tier) đang phục vụ miễn phí không tốn GPU. | Làm phương án dự phòng offline TTS ở P1 sau khi kiểm tra wheel Python. |
| **Gemma Local** (`E2B / E4B`) | **HẠN CHẾ DO RAM** | VRAM `6 GB` chỉ chứa vừa quant Q4 (`2B–4B`); RAM trống `~2.30 GiB` dễ nghẽn khi chạy cùng IDE/WebView2. Trong khi đó `gemma-4-31b-it` & `26b-a4b` đang chạy Free Tier trực tiếp trên Google AI Studio. | Chỉ dùng bản GGUF nhỏ qua Ollama/LiteRT-LM khi cần chế độ offline hoàn toàn. |
| **ComfyUI** | **HẠN CHẾ** | Chạy được `SD 1.5` hoặc workflow nhẹ với `--lowvram`; các pipeline FLUX lớn dễ bị tràn `12 GB` RAM hệ thống. Cần Python `3.10–3.12` riêng (không dùng thẳng Python `3.14.10`). | Tùy chọn nâng cao không bắt buộc; giữ Cloudflare FLUX / Nano Banana làm luồng chính. |
| **FramePack** | **ÍT KHẢ THI** | Dù tối ưu ~`6 GB` VRAM tối thiểu, hệ thống chỉ có `12 GB` tổng RAM (~`2.3 GiB` trống) dẫn tới nguy cơ swap ổ cứng cao và thời gian sinh 1 clip rất chậm. | Không dùng làm luồng sản xuất mặc định; chỉ thử nghiệm tùy chọn nếu người dùng nâng RAM. |
| **Wan** (`Wan 2.1 / 2.2`) | **KHÔNG KHẢ THI** | Bản 14B vượt quá VRAM/RAM; ngay cả bản 1.3B cũng gây quá tải bộ nhớ trên laptop 12 GB RAM / 6 GB VRAM. | **Không tích hợp local** làm nguồn mặc định; giữ **Cloud-first + Google Flow Handoff**. |

---

## 3. Kết luận kiến trúc cho P1

- Tiếp tục tuân thủ quyết định `D002` & `D007`: giữ **Cloud-first** cho tạo ảnh, giọng nói và video; chỉ đưa **Faster Whisper** (tạo SRT/STT tốc độ cao) và **VieNeu-TTS** (dự phòng giọng Việt) làm ưu tiên local gọn nhẹ trong `ULT-018` sau khi `ULT-017` hoàn tất nghiệm thu.
