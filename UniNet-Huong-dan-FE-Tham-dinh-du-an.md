# UniNet – Hướng dẫn FE cập nhật thẩm định dự án

## 1. Tạo và sửa lịch rảnh của thẩm định viên

Thay thông báo cũ trên màn hình bằng câu sau:

> Vui lòng đăng ký lịch rảnh trong khung 08:00–22:00 (giờ Việt Nam), từ thứ Hai đến Chủ nhật. Sinh viên có thể chọn các ca còn trống trong khung giờ bạn đã đăng ký.

- Cho phép chọn Chủ nhật và giờ sau 17:00. Cập nhật bộ chọn ngày giờ, quy tắc kiểm tra trên form và văn bản trợ giúp cũ.
- Giờ Việt Nam là `Asia/Ho_Chi_Minh` (UTC+07:00). Mốc 22:00 là giờ kết thúc. Ca mặc định dài 60 phút, bước chọn là 30 phút. Ca cuối có thể là 21:00–22:00.
- Khi lưu lịch rảnh, gửi `startAt` và `endAt` theo ISO 8601, ví dụ `2026-12-20T21:00:00+07:00` đến `2026-12-20T22:00:00+07:00`. API lịch rảnh có thể lưu khoảng rộng hơn, còn khung 08:00–22:00 được áp dụng khi backend sinh ca cho sinh viên.
- Màn hình sinh viên hiển thị các ca backend trả về. Ca Chủ nhật chỉ xuất hiện nếu lịch rảnh và điều kiện đặt lịch phù hợp.

| Thao tác | API |
|---|---|
| Xem lịch rảnh | `GET /api/verificators/me/availability?from=…&to=…` |
| Đăng ký lịch rảnh | `POST /api/verificators/me/availability` |
| Sửa lịch rảnh | `PUT /api/verificators/me/availability/{id}` |
| Xem ca có thể chọn | `GET /api/projects/verifications/{verificationId}/meeting-slots?from=…&to=…` |
| Giữ ca | `PUT /api/projects/verifications/{verificationId}/meeting` |

## 2. Form báo cáo của thẩm định viên

- Bỏ lựa chọn **Chưa đủ minh chứng**. Với mỗi tiêu chí, nhập điểm từ **0 đến 100**, tối đa hai chữ số thập phân, và nhập nhận xét `reason`. Có thể bỏ ô nhập minh chứng và bỏ `evidence` khỏi payload.
- Với mỗi điều kiện bắt buộc, chọn **Đạt** (`passed: true`) hoặc **Không đạt** (`passed: false`) và nhập lý do `reason`. Điểm `0` và lựa chọn `false` đều hợp lệ.
- Khi mở bản nháp cũ, hiển thị điểm hoặc quyết định `null` dưới dạng ô chưa điền. Cho phép lưu nháp khi nhập dở. Yêu cầu điền đủ trước khi gửi chính thức.
- Dựng form từ `assessmentRubric` gắn với hồ sơ. Gửi đúng `rubricVersion` và mỗi mã tiêu chí hoặc điều kiện đúng một lần trong nhóm tương ứng.

| Thao tác | API | Dữ liệu |
|---|---|---|
| Lưu nháp | `PUT /api/reports/assignments/{assignmentId}/draft` | `summary`, `findings`, `recommendations`, `assessment` có thể điền dở |
| Mở nháp | `GET /api/reports/assignments/{assignmentId}/draft` | Đọc dữ liệu trong `draft` |
| Gửi chính thức | `POST /api/reports` | `assignmentId`, `summary`, `findings`, `recommendations`, `assessment` đầy đủ |

Trong `assessment`, gửi `rubricVersion`, danh sách `scores` gồm các mục `{ code, score, reason }` và danh sách `conditions` gồm các mục `{ code, passed, reason }`. Bỏ `outcome` khỏi payload gửi. Sau khi gửi, hiển thị `outcome` và `assessment.totalScore` từ phản hồi backend.

## 3. Kết quả và điểm trên portfolio

Với bộ tiêu chí hiện tại, dự án **Đạt thẩm định** khi điểm tổng theo trọng số **từ 65/100** và **tất cả điều kiện bắt buộc đều đạt**. Dưới 65 điểm hoặc có bất kỳ điều kiện bắt buộc nào không đạt thì kết quả là **Không đạt**. Backend xét điểm trước khi làm tròn, ví dụ **64,9995** vẫn là Không đạt. Nếu có phần xem trước, dùng `assessmentRubric.passingScore` của hồ sơ.

| Giá trị số của API thẩm định | Chuỗi `verification.status` của portfolio | Nhãn |
|---|---|---|
| `0` | `Pending` | Chờ thẩm định |
| `1` | `Verified` | Đạt thẩm định |
| `2` | `Failed` | Không đạt |
| `3` | `Cancelled` | Đã hủy |

Bỏ `InsufficientEvidence` (`4`) khỏi lựa chọn, bộ lọc và nhãn. Migration chuyển kết quả cũ sang `Failed`. Báo cáo lịch sử có thể có điểm tổng `null`.

- Cập nhật kiểu dự án của `GET /api/profile/portfolio/me`, `GET /api/profile/portfolio/{profileId}` và `GET /api/profile/portfolio/me/eligible-projects`.
- Hiển thị **Điểm thẩm định** từ `project.verification.totalScore`, ví dụ **80/100**. Điểm thuộc lần thẩm định đã chốt gần nhất của chính dự án đó. Hiển thị **0/100** nếu giá trị là 0. Ẩn dòng điểm nếu `verification` hoặc `totalScore` là `null` hay chưa có trường điểm.
- Hiển thị thẩm định viên từ `project.verification.assessor` của chính thẻ dự án.

## 4. Gợi ý bản dịch lỗi

| Mã API | Thông báo |
|---|---|
| `CRITERION_SCORE_REQUIRED` | Vui lòng nhập điểm cho tất cả tiêu chí. |
| `INVALID_CRITERION_SCORE` | Điểm phải từ 0 đến 100 và có tối đa hai chữ số thập phân. |
| `INVALID_CRITERION_REASON` | Vui lòng nhập nhận xét cho mỗi tiêu chí, tối đa 4.000 ký tự. |
| `CONDITION_DECISION_REQUIRED` | Vui lòng chọn Đạt hoặc Không đạt cho tất cả điều kiện bắt buộc. |
| `INVALID_CONDITION_REASON` | Vui lòng nhập lý do cho mỗi điều kiện bắt buộc, tối đa 4.000 ký tự. |
| `REPORT_OUTCOME_MISMATCH` | Hệ thống tính kết quả dựa trên điểm và các điều kiện bắt buộc. Vui lòng tải lại biểu mẫu. |
| `AVAILABILITY_OVERLAP` | Khoảng thời gian này trùng với lịch rảnh đã đăng ký. |
| `AVAILABILITY_IN_USE` | Khoảng thời gian này đang có ca được giữ, đã xác nhận hoặc đã phân công. |
| `INVALID_MEETING_SLOT` | Ca này không hợp lệ. Vui lòng chọn lại từ danh sách ca hiện có. |
| `MEETING_SLOT_UNAVAILABLE` | Ca này đã hết chỗ hoặc trùng lịch. Vui lòng chọn ca khác. |

## 5. Kiểm tra trước bàn giao

- Đăng ký lịch rảnh Chủ nhật 21:00–22:00. Với hồ sơ đủ điều kiện, sinh viên thấy và giữ được ca.
- Lưu và mở lại bản nháp còn thiếu điểm. Gửi báo cáo đầy đủ mà không gửi `evidence`.
- Kiểm tra ba kết quả: **65 điểm và đạt tất cả điều kiện** → Đạt, **dưới 65 điểm** → Không đạt, **80 điểm và có điều kiện không đạt** → Không đạt.
- Kiểm tra portfolio với điểm 80, điểm 0, báo cáo lịch sử chưa có điểm và dự án chưa có kết quả.

Đồng bộ frontend với backend đã áp dụng migration. Nếu môi trường triển khai ghi đè giờ làm việc, cập nhật `ProjectVerification__WorkdayEnd=22:00:00` và bảo đảm danh sách ngày có `Sunday`.

