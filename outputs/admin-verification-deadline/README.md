# UniNet — Chi tiết yêu cầu thẩm định và hạn báo cáo

Backend đã thay đổi hợp đồng response, không thay đổi database, không cần migration.
Hai bản vá giao diện được tạo từ source hiện tại của các repository bên cạnh; chúng chưa được áp dụng trực tiếp.

## Áp dụng

Có thể áp dụng bản vá FE/Dashboard trước khi BE deploy. Tuy nhiên các trường dữ liệu mới chỉ xuất hiện khi BE đã deploy bản cập nhật. Các lệnh dưới đây sử dụng đường dẫn tuyệt đối, chạy được trong CMD hoặc PowerShell.

```text
git -C "D:\SEP490\UniNet_Dashboard" apply --check "D:\SEP490\UniNet_BE\outputs\admin-verification-deadline\UniNet_Dashboard-verification-deadline.patch"
git -C "D:\SEP490\UniNet_Dashboard" apply "D:\SEP490\UniNet_BE\outputs\admin-verification-deadline\UniNet_Dashboard-verification-deadline.patch"
git -C "D:\SEP490\UniNet_FE" apply --check "D:\SEP490\UniNet_BE\outputs\admin-verification-deadline\UniNet_FE-verification-deadline.patch"
git -C "D:\SEP490\UniNet_FE" apply "D:\SEP490\UniNet_BE\outputs\admin-verification-deadline\UniNet_FE-verification-deadline.patch"
```

Lệnh `--check` chỉ kiểm tra, không chỉnh sửa source. Nếu không có lỗi, chạy lệnh `apply` không có `--check` rồi xem `git status --short` trong repository tương ứng.

Nếu source đã thay đổi và apply --check lỗi, cần đối chiếu lại, không ép ghi đè.

## API

- Admin: GET /api/admin/project-verifications/{verificationId}
  - `detail.project`: thông tin phiên bản gửi thẩm định, hoặc dự án hiện tại nếu hồ sơ cũ không có snapshot.
  - `projectDataSource`: Snapshot hoặc CurrentProject.
  - `currentProjectVersion`: số phiên bản hiện tại.
  - `currentProject`: dữ liệu hiện tại khi phiên bản khác phiên bản trong snapshot; không trộn dữ liệu vào hồ sơ cũ.
  - `detail.projectSnapshotCapturedAt`: thời gian chụp, null nếu chưa có snapshot.
  - `detail.reportDueAt`, `detail.reportDueAtIsEstimated`, `detail.reportReminder`: hạn và nhắc nộp báo cáo.
  - `detail.assignments[]`: các trường hạn, nhắc nộp, tên thẩm định viên, thời điểm hoàn thành và thay thế.
- Assessor: GET /api/assignments/me và GET /api/assignments/{assignmentId}.
  - Thêm `reportDueAtIsEstimated` và `reportReminder` vào mỗi assignment.

## Quy tắc hiển thị

- Hạn báo cáo dự kiến = giờ kết thúc lịch đã đặt + 48 giờ; ghi rõ dự kiến.
- Hạn chính thức = thời điểm kết thúc thực tế + 48 giờ. Khi thay thế thẩm định viên sau buổi gặp: dùng hạn đã lưu của phân công mới hoặc thời điểm phân công mới + 48 giờ nếu dữ liệu cũ thiếu hạn.
- Nếu chưa có cơ sở tính hạn: hiện Chưa xác định.
- Dùng thời gian UTC/offset từ API; định dạng giờ Việt Nam trên giao diện. Không tự tính lại hạn chính thức ở FE.
- Reminder hiển thị khi reportReminder khác null và giờ hiện tại đã tới remindAt. Nếu giờ hiện tại đã tới dueAt thì hiện quá hạn; nếu chưa, hiện sắp tới hạn.
- Ẩn reminder nếu đã nộp báo cáo, hồ sơ hoàn tất/hủy, phân công bị thay thế hoặc hạn chỉ là dự kiến.
- Bản vá hiển thị reminder trên danh sách và thông tin chi tiết của thẩm định viên, cùng chi tiết hồ sơ Admin. Đây là reminder trong giao diện, không phải thông báo đẩy/email; thời điểm nhắc cập nhật khi màn hình render lại.

## Xác minh

- 125/125 tests thuộc ProjectVerificationTests đạt.
- Git apply --check đạt cho cả hai bản vá.
- Không có lỗi TypeScript trong các file thay đổi (kiểm tra overlay trước khi áp dụng).
- Chưa chạy nghiệm thu giao diện bằng trình duyệt và chưa deploy.
