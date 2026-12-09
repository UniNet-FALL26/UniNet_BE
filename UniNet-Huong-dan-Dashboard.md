# Hướng dẫn cập nhật Dashboard UniNet

## Gỡ mục Kiểm duyệt dự án khỏi sidebar

- Xóa mục **Kiểm duyệt dự án** cho cả Admin và Moderator. Dọn khai báo menu theo quyền, badge đếm, breadcrumb, liên kết từ trang tổng quan và polling.
- Gỡ màn danh sách chờ duyệt, màn chi tiết và hộp thoại duyệt/từ chối. Với URL cũ được lưu, chuyển về trang tổng quan hoặc hiện “Chức năng kiểm duyệt dự án đã được gỡ bỏ.”
- Giữ các mục **Thẩm định dự án**, **Phân công thẩm định** và **Quản lý chuyên ngành**. Kiểm duyệt sinh viên, đối tác và cộng đồng có luồng riêng.

| HTTP | Endpoint đã gỡ |
| --- | --- |
| GET | `/api/projects/pending`, `/api/project-hub/pending` |
| POST | `/api/projects/{projectId}/approve`, `/api/project-hub/{projectId}/approve` |
| POST | `/api/projects/{projectId}/reject`, `/api/project-hub/{projectId}/reject` |
| GET, POST | `/api/projects/{id}/moderation` |

## Quản lý chuyên ngành

1. Tải danh mục qua `GET /api/admin/specializations`.
2. Gửi `PUT /api/admin/specializations/{id}` với `code` và `name` hiện tại cùng `isActive: false`. Khi kích hoạt lại, gửi `isActive: true`.

~~~json
{
  "code": "SOFTWARE_ENGINEERING",
  "name": "Kỹ thuật phần mềm",
  "isActive": false
}
~~~

3. Trong lúc lưu, khóa nút xác nhận. Khi thành công, cập nhật dòng theo phản hồi và hiện “Đã ngưng hoạt động chuyên ngành.” hoặc “Đã kích hoạt chuyên ngành.”
4. Khi nhận `409 SPECIALIZATION_IN_USE`, giữ nguyên trạng thái và hiện thông báo bên dưới. BE chặn nếu chuyên ngành có liên kết với thẩm định viên hoặc có dự án từng được phân công thẩm định viên. API danh mục chỉ trả `id`, `code`, `name`, `isActive`, nên xác định trường hợp bị chặn từ phản hồi thao tác lưu.
5. Khi dữ liệu thay đổi đồng thời, tải lại danh mục trước khi cho người dùng thử lại.

Nút xác nhận dùng **Ngưng hoạt động**. Nội dung hộp thoại dùng “Bạn có muốn ngưng hoạt động chuyên ngành này không?”

Màn chi tiết phân công dành cho Admin có quyền phù hợp có thể đọc thêm `project.details` tại `GET /api/assignments/{id}`. Hai danh sách `documents` và `media` chứa `name`, `type` và `url` để hiển thị và mở tệp.

## Thông báo tiếng Việt

Ánh xạ lỗi `{ code, message }` theo mã và ngữ cảnh thao tác. Khi thiếu mã, dùng HTTP status rồi đến câu mặc định. Lưu mã gốc trong log kỹ thuật.

| Mã hoặc HTTP | Nội dung hiển thị |
| --- | --- |
| `SPECIALIZATION_IN_USE` · 409 | Không thể ngưng hoạt động chuyên ngành vì chuyên ngành này có thẩm định viên hoặc có dự án đã được phân công thẩm định viên. |
| `SPECIALIZATION_CONFLICT`, `CONCURRENT_MODIFICATION` · 409 | Dữ liệu vừa được cập nhật. Vui lòng tải lại danh sách và thử lại. |
| `SPECIALIZATION_NOT_FOUND` · 404 | Không tìm thấy chuyên ngành. Vui lòng tải lại danh sách. |
| `SPECIALIZATION_CODE_EXISTS` · 409 | Mã chuyên ngành đã tồn tại. Vui lòng nhập mã khác. |
| `INVALID_SPECIALIZATION` · 400 khi tạo/sửa | Mã chuyên ngành phải có từ 1 đến 100 ký tự, chỉ gồm chữ cái A–Z, chữ số và dấu gạch dưới. Tên chuyên ngành phải có từ 1 đến 255 ký tự. |
| `INVALID_SPECIALIZATION` · 400 khi gán cho thẩm định viên | Vui lòng chọn tối đa 30 chuyên ngành đang hoạt động. |
| `INVALID_SPECIALIZATION` · 400 khi gán cho dự án | Vui lòng chọn một chuyên ngành đang hoạt động. |
| `SPECIALIZATION_REQUIRED` · 400 hoặc 409 | Vui lòng chọn chuyên ngành cho dự án. |
| `SPECIALIZATION_INACTIVE` · 409 | Chuyên ngành của dự án đã ngưng hoạt động. |
| `SPECIALIZATION_LOCKED` · 409 | Không thể đổi chuyên ngành sau khi dự án đã có yêu cầu thẩm định. |
| `ASSESSOR_NOT_FOUND` · 404 | Không tìm thấy hồ sơ thẩm định viên. |
| `PROJECT_NOT_FOUND` · 404 | Không tìm thấy dự án. |
| `INVALID_PAGINATION` · 400 | Số trang phải lớn hơn 0 và số bản ghi mỗi trang phải từ 1 đến 100. |
| `ASSIGNMENT_NOT_FOUND` · 404 | Không tìm thấy lượt phân công thẩm định. |
| `UNAUTHORIZED` hoặc 401 | Phiên đăng nhập đã hết hạn hoặc không hợp lệ. Vui lòng đăng nhập lại. |
| `FORBIDDEN` hoặc 403 | Bạn không có quyền thực hiện thao tác này. |
| Lỗi lưu chưa có mã | Không lưu được thay đổi. Vui lòng thử lại. |

## Kiểm tra bàn giao

- [ ] Sidebar của Admin và Moderator đã gỡ mục Kiểm duyệt dự án. Mở URL cũ không phát sinh request đến API đã gỡ.
- [ ] Ngưng hoạt động chuyên ngành có thẩm định viên bị chặn và hiện đúng câu tiếng Việt.
- [ ] Chuyên ngành có dự án đã được phân công vẫn bị chặn khi đã gỡ liên kết chuyên ngành với thẩm định viên.
- [ ] Chuyên ngành đủ điều kiện ngưng hoạt động cập nhật đúng trạng thái sau khi lưu.
- [ ] Các màn thẩm định và phân công hiện có vẫn mở đúng theo quyền.
