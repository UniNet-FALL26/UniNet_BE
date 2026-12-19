# Tích hợp tỷ lệ hoa hồng thẩm định vào UniNet Dashboard

Backend đã có API đọc và lưu tỷ lệ. Màn **Cài đặt tài chính** cần chuyển từ `localStorage` sang API. Khi sinh viên thanh toán thành công và booking được xác nhận, backend chốt số tiền assessor dựa trên giao dịch. Dashboard chỉ quản lý cấu hình và hiển thị số liệu.

## 1. API cấu hình

| Thao tác | Endpoint đầy đủ | Quyền backend |
| --- | --- | --- |
| Đọc tỷ lệ hiện hành | `GET /api/admin/finance/verification-commission` | Admin hoặc Accountant có `finance.view` |
| Cập nhật tỷ lệ | `PUT /api/admin/finance/verification-commission` | Admin hoặc Accountant có `finance.wallet.credit` |

Dùng `apiClient` trong `src/services/api.ts` để gửi Bearer token theo luồng đăng nhập hiện có. Với base URL đã có `/api`, truyền đường dẫn `/admin/finance/verification-commission`.

### Request của PUT

```json
{
  "assessorRate": 75
}
```

`assessorRate` là số nguyên bắt buộc từ 0 đến 100. Backend tự tính `uninetRate = 100 - assessorRate`. GET không có request body.

### Response 200 của GET và PUT

```json
{
  "assessorRate": 75,
  "uninetRate": 25
}
```

Migration khởi tạo tỷ lệ 80% assessor và 20% UniNet. PUT trả tỷ lệ vừa lưu. Dashboard dùng response này để cập nhật form.

| HTTP | Trường hợp | Thông báo tiếng Việt gợi ý |
| --- | --- | --- |
| 400 | `VERIFICATION_COMMISSION_INVALID` khi thiếu giá trị hoặc tỷ lệ nằm ngoài khoảng 0–100. JSON sai kiểu có thể trả lỗi model binding. | Nhập tỷ lệ assessor là số nguyên từ 0 đến 100. |
| 401 | Phiên đăng nhập thiếu hoặc không hợp lệ. | Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại. |
| 403 | Sai vai trò hoặc thiếu quyền. Backend có thể trả `FORBIDDEN`. | Bạn không có quyền thực hiện thao tác này. |
| Lỗi mạng hoặc 5xx | Không tải hoặc không lưu được cấu hình. | Không thể tải/lưu tỷ lệ hoa hồng. Vui lòng thử lại. |

## 2. Các thay đổi trong Dashboard

1. Trong `src/services/finance.service.ts`, thêm hai hàm gọi GET và PUT. Dùng kiểu response `{ assessorRate: number; uninetRate: number }`.
2. Trong `src/pages/accountant/AccountantSettingsPage.tsx`, dùng chung API cho cả `/admin/financial-settings` và `/accountant/financial-settings`. Khi mở trang, gọi GET và điền form sau khi tải thành công. Bỏ đọc và ghi khóa `uninet_financial_commission_settings`.
3. Cho phép chỉnh một tỷ lệ và tính ô còn lại bằng 100 trừ giá trị vừa sửa. Kiểm tra số nguyên từ 0 đến 100 trước khi gửi. Nút **Khôi phục mặc định** đưa form về 80/20. Chỉ ghi cấu hình lên server khi bấm **Lưu thay đổi**.
4. Khóa nút lưu trong lúc tải hoặc gửi request. Khi PUT thành công, cập nhật từ response rồi mới báo đã lưu. Nếu PUT thất bại, giữ giá trị đang nhập để người dùng sửa hoặc thử lại. Dùng `getApiErrorMessage` và thông báo tiếng Việt dự phòng.
5. Trong `src/pages/accountant/AccountantStatisticsPage.tsx`, lấy khoản doanh thu thẩm định của UniNet từ `verificationPlatformRevenue` trong `GET /api/admin/finance/summary`. Trường tiền được trả dưới dạng chuỗi VND, ví dụ `"25000"`. Dùng hàm định dạng tiền hiện có. `walletIncome` là tổng tiền ghi có vào các ví.

Bản vá có sẵn trong repo backend dưới tên `UniNet_Dashboard_verification_commission.patch`. Có thể kiểm tra và áp dụng từ thư mục `UniNet_Dashboard` bằng các lệnh sau.

```powershell
git apply --check ../UniNet_BE/UniNet_Dashboard_verification_commission.patch
git apply ../UniNet_BE/UniNet_Dashboard_verification_commission.patch
npm run build
```

## 3. Chia tiền và tác động dữ liệu

- Với giao dịch 100.000 đ và tỷ lệ 75/25, phần assessor là 75.000 đ và phần UniNet là 25.000 đ. Backend làm tròn phần assessor đến đồng gần nhất, sau đó lấy tổng phí trừ phần assessor để tính phần UniNet.
- Ví được cộng một lần khi báo cáo chính thức được lưu và lượt thẩm định hoàn tất. Quy tắc áp dụng cho cả kết quả Đạt và Không đạt. Dashboard không gọi API cộng ví thủ công.
- Migration `20261218100000_AddVerificationCommission` thêm một bảng cấu hình có một dòng và cột nullable `Transactions.VerificationAssessorAmount`. Số tiền UniNet được tính từ dữ liệu giao dịch, nên không có cột riêng.
- Các giao dịch đã chốt giữ nguyên số tiền assessor khi tỷ lệ thay đổi. Với lượt đã thanh toán nhưng chưa chốt số tiền và chưa có báo cáo, backend dùng tỷ lệ hiện hành khi lưu báo cáo. Báo cáo đã hoàn tất trước đó không được truy trả tự động.
- Áp dụng migration trên database mục tiêu và triển khai backend trước khi phát hành Dashboard gọi hai endpoint mới.

## 4. Kiểm tra nghiệm thu

- GET tải tỷ lệ đã lưu. PUT lưu 75/25 và mở lại màn hình trên trình duyệt khác vẫn thấy 75/25.
- Thử biên 0/100 và 100/0. Thử nhập số âm, số lẻ hoặc quá 100. Kiểm tra tài khoản thiếu quyền nhận 403 và lỗi lưu không hiện thông báo thành công.
- Xác nhận giao dịch 100.000 đ ở mức 75%, sau đó đổi tỷ lệ sang 80%. Khi báo cáo chính thức hoàn tất, assessor nhận 75.000 đ và phần UniNet là 25.000 đ. Gửi lại báo cáo không tạo thêm bút toán.
- Đối chiếu trường `verificationPlatformRevenue` trong API summary với số hiển thị trên Dashboard.
