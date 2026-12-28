# UniNet — Hướng dẫn đồng bộ FE và Dashboard (28/12/2026)

Phạm vi: các thay đổi BE trong phiên làm việc về thanh toán, lịch thẩm định và ngày thực hiện dự án. Không đổi API pathname. Chỉ deploy FE/Dashboard sau khi BE đã áp dụng migration và kiểm thử.

## 1. DB và nguyên tắc tài chính

Migration mới: `20261228100000_AddTransactionPaidAmount`.

- `Transactions.Amount`: phí gói tại thời điểm tạo checkout, giữ nguyên.
- `Transactions.PaidAmount`: tổng số VND PayOS xác nhận đã nhận, nullable, không âm. Null nghĩa là chưa có thông tin xác nhận; dữ liệu cũ không backfill giả.
- Không lưu số tài khoản ngân hàng người chuyển. Tiền thiếu/dư tính từ Amount và PaidAmount.
- Chi trả assessor và doanh thu dịch vụ lấy từ Amount (tỷ lệ hoa hồng snapshot); tiền dư không phải doanh thu.
- Thanh toán thiếu trong thời hạn: giữ Pending, tiếp tục dùng checkout cũ. Chỉ xác nhận lịch khi PayOS xác nhận PAID và tổng nhận đủ phí.
- Checkout đã được PayOS xác nhận đóng, có tiền: Failed (không cung cấp dịch vụ cho attempt này), tạo yêu cầu hoàn lại toàn bộ số thực nhận. Được tạo checkout mới nếu lịch khả dụng. Hai giao dịch độc lập.
- Thanh toán dư: Success nếu PayOS xác nhận PAID, xác nhận lịch nếu hold hợp lệ; tạo hoàn tiền phần dư. Không chặn assignment/report/commission vì refund tiền dư.
- Thanh toán trùng attempt: lưu tiền thực nhận, đánh dấu duplicate, tạo hoàn toàn bộ khoản trùng; không tạo assignment hoặc hoa hồng thứ hai.
- Không tạo refund lặp khi nhận webhook/đối soát lặp. Hệ thống tự tạo yêu cầu, không tự chuyển tiền ngân hàng. Kế toán/Admin vẫn cần duyệt, xác minh nguồn và xác nhận chứng từ chuyển tiền.
- Nếu PayOS chưa xác nhận đóng hoặc không xác định số tiền, không được tạo checkout chồng lên. Giao dịch nằm ngoài order mà PayOS không đối soát được cần kiểm tra sao kê.

## 2. UniNet_FE — màn hình đặt lịch và thanh toán

### API đang sử dụng

| API | Công dụng |
| --- | --- |
| GET /api/projects/verifications/{verificationId} | Chi tiết hồ sơ, bookingStatus, lịch, payments và refunds |
| GET /api/projects/verifications/{verificationId}/meeting-slots?from=...&to=... | Lịch khả dụng |
| PUT /api/projects/verifications/{verificationId}/meeting | Giữ lịch/đổi lịch trước thanh toán, body startAt/endAt ISO-8601 |
| POST /api/project-verifications/{verificationId}/payments | Tạo checkout cho hold còn hạn |
| POST /api/project-verifications/{verificationId}/payments/renew | Đối soát và làm mới checkout hết hạn, giữ lại lịch cũ nếu còn chỗ |
| GET /api/project-verifications/{verificationId}/payments/{transactionId} | Trạng thái transaction |
| POST /api/project-verifications/{verificationId}/payments/{transactionId}/reconcile | Đối soát trực tiếp |

Thêm các thuộc tính nullable trong payment DTO (camelCase):

```ts
type PaymentAmounts = {
  paidAmount?: number | null;
  remainingAmount?: number | null;
  excessAmount?: number | null;
};
```

TransactionResponse có amountVnd (phí), còn phần payments trong chi tiết hồ sơ có amount (phí). Không thay đổi ý nghĩa của hai trường này.

Ví dụ phí 100.000, PayOS xác nhận nhận 40.000: amountVnd=100000, paidAmount=40000, remainingAmount=60000, excessAmount=0. Pending; hiển thị "Đã nhận 40.000 đ — còn thiếu 60.000 đ". Nếu paidAmount=null, hiển thị "Chưa xác nhận số tiền thực nhận", không mặc định 0 và không tự đánh dấu đã thanh toán.

### Quy tắc UI

| Tình huống | UI |
| --- | --- |
| Chưa tạo checkout | Cho đổi lịch hoặc thanh toán |
| Pending, chưa nhận tiền | Cho đổi lịch; backend kiểm tra và đóng checkout cũ trước khi giữ lịch mới |
| Pending, đã nhận một phần | Hiển thị số tiền còn thiếu; giữ checkout cũ trong thời hạn, không cho đổi lịch/tạo QR trùng |
| Hết hạn | Nút "Thanh toán lại"; gọi renew; nếu lịch hết chỗ thì cho chọn lịch mới |
| Failed + CLOSED_PAYMENT_REFUND_REQUIRED | Hiển thị "Checkout đã đóng — đang xử lý hoàn tiền"; được đặt/ thanh toán lại khi lịch khả dụng |
| Success + excessAmount > 0 | Hiển thị thanh toán đủ và thông báo phần dư đang được hoàn (đọc refunds để biết trạng thái thực tế) |
| Success + DUPLICATE_PAYMENT_REVIEW_REQUIRED | Hiển thị giao dịch trùng đang được xử lý; không lấy giao dịch này để xác nhận lịch |
| Success nhưng booking chưa Confirmed | Hiển thị chờ xử lý lịch; không mở meeting chỉ dựa trên status transaction |

Không giả định renew luôn trả checkoutUrl mới: có thể trả giao dịch đang Pending/đang đối soát. Luôn dùng transactionId, expiredAt, qrCode/checkoutUrl mới do BE trả, không dùng QR cũ sau khi đổi lịch. Nếu backend yêu cầu đối soát, reload chi tiết/trạng thái sau đó thử lại. Nút thanh toán/đổi lịch chỉ được bật theo quyền chủ dự án và trạng thái thực tế.

Các diagnosticCode (transaction) / failureReason (detail) cần Việt hóa:

| Code | Nhãn |
| --- | --- |
| PARTIAL_PAYMENT_PENDING | Đã thanh toán một phần |
| CLOSED_PAYMENT_REFUND_REQUIRED | Link đã đóng, đang xử lý hoàn tiền |
| PARTIAL_PAYMENT_REVIEW_REQUIRED | Giao dịch thiếu cũ cần đối soát |
| CLOSED_PAYMENT_RECONCILIATION_REQUIRED | Cần xác nhận số tiền thực nhận |
| PAYMENT_DATA_MISMATCH | Dữ liệu thanh toán không khớp, cần đối soát |
| PAYMENT_RECONCILIATION_REQUIRED, PAYMENT_PENDING | Cần xử lý giao dịch trước khi đổi lịch |
| BOOKING_ALREADY_PAID, VERIFICATION_ALREADY_PAID | Đã thanh toán, không thể đổi lịch |
| VERIFICATION_LOCKED | Hồ sơ đã được phân công hoặc khóa chỉnh sửa |
| MEETING_SLOT_UNAVAILABLE | Lịch không còn khả dụng, vui lòng chọn lịch khác |
| LATE_PAYMENT_REVIEW_REQUIRED, BOOKING_PAYMENT_REVIEW_REQUIRED | Đã nhận tiền nhưng cần Admin xử lý lịch |
| DUPLICATE_PAYMENT_REVIEW_REQUIRED | Thanh toán trùng, đang xử lý hoàn tiền |

### Hủy và xem phiên bản

- Assessor hủy ca: hồ sơ vẫn Pending/Confirmed để Admin phân công người khác cùng giờ hoặc hoàn tiền. Student hủy hồ sơ trước thanh toán không cần assign lại. Chính sách Student hủy sau thanh toán chưa thay đổi; không mở nút hủy nếu BE đang khóa. Hủy trực tiếp hồ sơ Pending chưa tự đóng checkout ngay trong API hủy; worker tiếp tục đối soát.
- GET /api/project-hub/{id}/versions: item có projectVersionId=null nghĩa là chưa có snapshot. Không gọi GET /api/project-hub/{id}/versions/{version} cho item như vậy (PROJECT_VERSION_NOT_FOUND); dùng thông tin dự án hiện tại với phiên bản hiện tại chưa có snapshot.

## 3. UniNet_FE — ngày bắt đầu/kết thúc dự án

- Bỏ date picker và chỉnh sửa startDate/actualEndDate trong mọi form/tab chỉnh sửa dự án.
- GET /api/project-hub/{id}: details.startDate lấy từ CreatedAt, details.actualEndDate lấy từ CompletedAt (múi giờ UTC+7), null nếu chưa hoàn thành hoặc dữ liệu lịch sử không có timestamp.
- PATCH /api/project-hub/{id}: details.startDate, details.actualEndDate, details.completedAt, timeline không thể sửa ngày; BE bỏ qua các giá trị gửi lên vì tương thích client cũ. Không gửi các trường này.
- POST /api/project-hub/{id}/complete hoặc PATCH /api/projects/status: tự ghi ngày kết thúc; không đặt ngày từ FE.
- Khi xem snapshot phiên bản đã lưu, hiển thị dữ liệu lịch sử của chính snapshot, không ghi đè bằng ngày hiện tại.
- Hạn tuyển thành viên vẫn chỉnh sửa được.

## 4. UniNet_Dashboard — tài chính, hoàn tiền, thẩm định

API:

- GET /api/admin/finance/payments?type=ProjectVerification: bổ sung paidAmount, remainingAmount, excessAmount, diagnosticCode. Tách cột "Phí thẩm định" (amount) và "Thực nhận" (paidAmount) và "Chênh lệch". Null không phải 0; lịch sử chưa có paidAmount chỉ dùng giá gói làm số liệu ước tính có ghi chú.
- GET /api/admin/finance/refunds?type=ProjectVerification: bao gồm refund tự tạo từ hệ thống, requestSource=System. Không lọc bỏ refund chỉ vì transaction nguồn Failed.
- GET /api/admin/finance/summary và report.csv: PaymentsReceived gồm tiền thực nhận (kể cả thiếu/dư); VerificationHeldAmount gồm tiền chưa quyết toán/hoàn; VerificationPlatformRevenue và VerificationAssessorIncome vẫn chỉ theo phí.
- GET /api/admin/project-verifications/{verificationId}: đọc detail.payments với trường số tiền và refunds mới; Admin có thể gọi POST /api/admin/project-verifications/{verificationId}/payments/{transactionId}/reconcile khi cần đối soát, kể cả giao dịch đã Success.

Các lý do hoàn tiền hệ thống:

| Reason | Nội dung |
| --- | --- |
| VERIFICATION_OVERPAYMENT | Hoàn tiền chuyển dư; không hủy thẩm định |
| VERIFICATION_CLOSED_PAYMENT | Hoàn tiền thực nhận của checkout đã đóng |
| VERIFICATION_DUPLICATE_PAYMENT | Hoàn khoản thanh toán trùng |

Refund bắt đầu Pending + Approval=Pending. Không cho thao tác Từ chối nghĩa vụ hoàn tiền hệ thống; nếu nguồn không xác minh được thì giữ chờ xử lý và kiểm tra sao kê.

1. Xem nguồn giao dịch qua GET /api/admin/finance/refunds/{id}/payment-source.
2. Người có quyền review gọi POST /api/admin/finance/refunds/{id}/review với approve=true và reason.
3. Kế toán thực hiện chuyển tiền ngoài UniNet, đúng số tiền và tài khoản nguồn được xác minh.
4. POST /api/admin/finance/refunds/{id}/confirm: bankReference, payingAccount, destinationBankId, destinationAccountNumber, transferredAmount; khi cần chứng từ độc lập thêm sourceEvidenceReference. Không lưu tài khoản thụ hưởng vào DB.
5. Chỉ hiển thị "Đã hoàn tiền" khi refund.status=Success, không phải lúc Admin duyệt.

Nếu payment-source báo PAYMENT_SOURCE_MULTIPLE (nhiều tài khoản chuyển khác nhau) hoặc PAYMENT_SOURCE_MISMATCH, không chuyển tổng tiền tự động đến một tài khoản; cần đối soát sao kê. BE chưa hỗ trợ tách một refund ra nhiều người nhận.

Assessor hủy: tiếp tục dùng POST /api/assignments/{assignmentId}/replace và POST /api/admin/project-verifications/{verificationId}/cancel-and-refund theo nghiệp vụ hiện có. Giữ khả năng assign/recover cho giao dịch đủ phí có refund tiền dư.

## 5. Triển khai và kiểm thử

- Áp dụng migration mới lên DB backup/staging trước khi deploy BE (không chạy tự động trong phiên làm việc).
- Test thiếu rồi bổ sung đủ, thiếu hết hạn, dư, thanh toán lặp cùng order, duplicate order, webhook sai amount, lỗi đối soát, chuyển lại lịch sau đóng checkout, refund nguồn Failed, refund tiền dư không ảnh hưởng wallet/report, thống kê tài chính, khóa timeline và lịch sử snapshot.
- Source test đã bổ sung, môi trường hiện tại không chạy dotnet build/test thành công; chưa xác nhận integration thực tế PayOS và chưa deploy FE/Dashboard.
