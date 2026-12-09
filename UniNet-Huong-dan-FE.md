# Hướng dẫn cập nhật FE UniNet

## Bỏ bước kiểm duyệt dự án

- Gỡ mục **Kiểm duyệt dự án** khỏi sidebar nếu FE có. Gỡ nút **Gửi kiểm duyệt**, nhãn **Chờ kiểm duyệt**, trạng thái chờ duyệt sau khi tạo/sửa và các điều kiện bật nút dựa trên kết quả kiểm duyệt.
- Xóa lời gọi `GET /api/projects/{id}/moderation` và `POST /api/projects/{id}/moderation`, kể cả polling và cache liên quan.
- Sau khi tạo qua `POST /api/projects` hoặc `POST /api/project-hub`, dùng dữ liệu trả về để cập nhật danh sách. Dự án mới có trạng thái `Active` (1). Với dự án cũ còn `Pending` (0) hoặc `Rejected` (3), hiển thị “Đang chờ” hoặc “Đã bị từ chối”, bỏ lời nhắc gửi duyệt. Migration BE chuyển các dự án còn chờ theo luồng kiểm duyệt cũ sang `Active`.
- Giữ luồng **Thẩm định dự án**, đặt lịch, thanh toán và xem kết quả thẩm định.

## Màn chi tiết của thẩm định viên

Lấy danh sách qua `GET /api/assignments/me`. Khi mở một mục, gọi `GET /api/assignments/{id}`, với `id` là ID phân công. BE kiểm tra quyền và người được phân công.

| Trường | Hiển thị |
| --- | --- |
| `project.title`, `description`, `projectField`, `specialization`, `leader`, `members`, `skills` | Thông tin cơ bản và nhóm dự án. Các trường trong dòng này nằm trong `project`. |
| `project.logoUrl`, `project.technologies`, `project.recruitment` | Logo, công nghệ và thông tin tuyển thành viên khi có |
| `project.details.description`, `features`, `results` | Mô tả chi tiết, tính năng và kết quả. Các trường trong dòng này nằm trong `project.details`. |
| `project.details.startDate`, `actualEndDate`, `completedAt` | Mốc thời gian. Giữ nguyên ngày lịch đối với trường chỉ có ngày. |
| `project.details.documents`, `media`, `links` | Tài liệu, ảnh/video và liên kết. Dùng `file.url` để mở tệp. |
| `project.externalDetails` | Thông tin khai báo của dự án ngoài hệ thống khi có |
| `report`, `assessmentRubric` | Giữ phần báo cáo và tiêu chí thẩm định hiện có. |

Tệp có `name`, `url`, `type` (`document`, `image`, `video`) và có thể có `sizeBytes`, `uploadedAt`, `uploadedBy`. Dùng `project.details?.documents ?? []` và tương tự cho media, links. Dùng nhãn “Chưa có tài liệu đính kèm” khi danh sách rỗng.

## Career Profile

Áp dụng cho `GET /api/profile/portfolio/me`, `GET /api/profile/portfolio/{profileId}` và `GET /api/profile/portfolio/me/eligible-projects`. Đọc `verification.assessor` của từng dự án.

~~~ts
type PortfolioAssessor = {
  userId: string
  fullName: string
  nickname: string
  avatarUrl: string | null
}
~~~

- Khi có `verification?.assessor?.userId`, hiển thị tên thẩm định viên có thể bấm. Điều hướng qua route hồ sơ hiện có của FE. Dùng `userId` làm `profileId` khi gọi `GET /api/profile/public/{profileId}`. API hồ sơ cần đăng nhập, kể cả khi khách xem Career Profile công khai.
- Khi thiếu assessor, ẩn liên kết và giữ nhãn kết quả nếu `verification` có dữ liệu.
- Nhãn `verification.status` dùng `Verified` → “Đạt chuẩn”, `Failed` → “Không đạt”, `InsufficientEvidence` → “Chưa đủ cơ sở đánh giá”, `Pending` → “Chờ thẩm định”, `Cancelled` → “Đã hủy”.

## Thông báo tiếng Việt

Với lỗi dạng `{ code, message }`, tra câu tiếng Việt theo `code`. Khi thiếu mã, dùng HTTP status theo ngữ cảnh và câu mặc định. Giữ mã kỹ thuật trong log.

| Mã hoặc HTTP | Nội dung hiển thị |
| --- | --- |
| `ASSIGNMENT_NOT_FOUND` hoặc 404 khi xem phân công | Không tìm thấy lượt phân công này hoặc bạn không còn được phân công thẩm định dự án. |
| `PROFILE_NOT_FOUND` hoặc 404 khi mở hồ sơ | Không tìm thấy hồ sơ thẩm định viên. |
| `PROJECT_NOT_FOUND` | Không tìm thấy dự án. |
| `SPECIALIZATION_REQUIRED` | Vui lòng chọn chuyên ngành cho dự án. |
| `INVALID_SPECIALIZATION`, `SPECIALIZATION_INACTIVE` | Vui lòng chọn một chuyên ngành đang hoạt động. |
| `SPECIALIZATION_LOCKED` | Không thể đổi chuyên ngành sau khi dự án đã có yêu cầu thẩm định. |
| `SPECIALIZATION_CONFLICT`, `CONCURRENT_MODIFICATION`, `PROJECT_CONFLICT` | Dữ liệu vừa được cập nhật. Vui lòng tải lại và thử lại. |
| `UNAUTHORIZED` hoặc 401 | Phiên đăng nhập đã hết hạn hoặc không hợp lệ. Vui lòng đăng nhập lại. |
| `FORBIDDEN` hoặc 403 | Bạn không có quyền thực hiện thao tác này. |
| Lỗi mở tệp | Không mở được tệp. Vui lòng thử lại. |
| Lỗi tải chưa có mã | Không tải được dữ liệu. Vui lòng thử lại. |

## Kiểm tra bàn giao

- [ ] Tạo/sửa dự án, kiểm tra sidebar và xác nhận FE không gọi API kiểm duyệt cũ.
- [ ] Mở phân công có tài liệu, ảnh/video và phân công thiếu dữ liệu. Thử tài khoản khác hoặc phân công đã hủy.
- [ ] Mở đúng hồ sơ thẩm định viên từ Career Profile. Thử trường hợp thiếu assessor và trường hợp khách chưa đăng nhập.
