# Hướng dẫn AI triển khai cho UniNet_Dashboard

Dùng API client, Bearer token và modal hiện có. Route đã gồm /api. Các UUID và thời điểm bên dưới là ví dụ.

## Gán chuyên ngành cho thẩm định viên

| API | Request | 200 |
| --- | --- | --- |
| GET /api/specializations | Không body | Mảng chuyên ngành đang hoạt động |
| GET /api/admin/assessors/{userId}/specializations | Không body | Mảng chuyên ngành đã gán, có thể gồm mục ngừng hoạt động |
| PUT /api/admin/assessors/{userId}/specializations | JSON chứa specializationIds | Mảng chuyên ngành sau khi lưu |

API theo userId yêu cầu Admin đang hoạt động và quyền staff.manage. userId là UserProfiles.Id, phân biệt với accountId và ID onboarding. Response mỗi mục:

```json
{"id":"00000000-0000-4000-8000-000000000001","code":"SOFTWARE_ENGINEERING","name":"Kỹ thuật phần mềm","isActive":true}
```

Trong chi tiết assessor, thêm nút **Gán chuyên ngành** để mở dropdown theo tên. Tải cả danh mục và các mục hiện có, đánh dấu mục đã gán. Chọn mục mới sẽ lưu ngay. PUT thay thế toàn bộ tập nên gửi các ID hiện có cộng với ID vừa chọn, bỏ trùng. Ví dụ đang có A và chọn B:

```json
{"specializationIds":["00000000-0000-4000-8000-000000000001","00000000-0000-4000-8000-000000000002"]}
```

Giới hạn 30 ID đang hoạt động. Mảng rỗng xóa toàn bộ. Nếu danh sách cũ có mục ngừng hoạt động, báo rõ và chặn thao tác thêm cho đến khi xử lý có chủ đích, tránh âm thầm bỏ mục cũ. Khóa dropdown trong lúc tải/lưu. Thành công thì cập nhật từ response. Nếu lỗi thì giữ dữ liệu cũ, hiển thị lỗi tại dropdown.

## Đối soát thanh toán phí thẩm định

Cả hai mutation thẩm định yêu cầu Admin đang hoạt động và quyền verification.evidence.review. GET /api/admin/project-verifications/{verificationId} không body, trả HTTP 200 với wrapper detail. Dùng detail.verification.id, projectTitle, status, bookingStatus, reservationId, scheduledStartAt, scheduledEndAt, bookingConfirmedAt. Dùng detail.project.status, packageId, meetingStartAt, meetingEndAt, assignments, finalResult và payments. Mỗi payments[] gồm transactionId, packageId, status, amount, paidAt, refunds, requiresManualReview, failureReason. Mỗi refunds[] có id, amount, status, reason, completedAt, requestedByUserId, requestedAt, requestSource.

Đặt nút **Đối soát thanh toán** theo giao dịch trong chi tiết hồ sơ. Popup hiển thị tên dự án, mã giao dịch, số tiền VND, trạng thái và lịch gốc. Xác nhận gọi POST /api/admin/project-verifications/{verificationId}/payments/{transactionId}/reconcile, không body. Response 200 là TransactionResponse trực tiếp:

```json
{
  "id":"00000000-0000-4000-8000-000000000011",
  "verificationId":"00000000-0000-4000-8000-000000000012",
  "packageId":"00000000-0000-4000-8000-000000000013",
  "amountVnd":150000,"currency":"VND","status":1,"provider":"PayOS",
  "providerOrderCode":"123456","providerPaymentLinkId":"example-link","checkoutUrl":null,
  "paidAt":"2026-12-01T10:07:00Z","expiredAt":"2026-12-01T10:05:00Z",
  "createdAt":"2026-12-01T09:50:00Z","updatedAt":"2026-12-01T10:07:01Z",
  "reconciliationRequired":false,"requiresReview":true,
  "diagnosticCode":"LATE_PAYMENT_REVIEW_REQUIRED","qrCode":null
}
```

PaymentStatus dùng cho thanh toán và hoàn tiền: 0 Pending, 1 Success, 2 Failed. Giữ popup mở và tải lại chi tiết sau 200. HTTP 200 có thể chứa mã lỗi PayOS trong diagnosticCode. Phân nhánh:

| Kết quả | Hiển thị |
| --- | --- |
| Status 0 hoặc 2 | Hiện trạng thái và chẩn đoán, ẩn khôi phục |
| Status 1 và bookingStatus 2 | Đã thanh toán và xác nhận lịch, ẩn khôi phục |
| Status 1, requiresReview true, mã LATE_PAYMENT_REVIEW_REQUIRED hoặc BOOKING_PAYMENT_REVIEW_REQUIRED, lịch đủ điều kiện | Hiện ngay **Khôi phục lịch đã thanh toán** trong popup sau khi cập nhật chi tiết |
| Status 1 còn lại | Hiện đã ghi nhận thanh toán và lý do cần xử lý nếu có, ẩn khôi phục |

Khi mở lại hồ sơ, dùng requiresManualReview và failureReason từ detail.payments để nhận diện giao dịch đủ điều kiện, không cần đối soát lại. reconciliationRequired không dùng để quyết định hiện nút. Nếu refresh lỗi, giữ kết quả đối soát và cho tải lại trạng thái lịch.

## Khôi phục lịch đã thanh toán

Điều kiện kiểm tra phía giao diện dựa trên chi tiết mới:

- Giao dịch Success, thuộc một trong hai mã review về lịch, packageId trùng với gói của hồ sơ.
- Hồ sơ Pending (status = 0), bookingStatus là Held (1) hoặc Expired (3), có reservationId. Lịch bắt đầu ở tương lai và kết thúc sau khi bắt đầu. Expired có thể là hết hạn giữ chỗ dù giờ họp còn ở tương lai.
- Dự án Completed (detail.project.status = 2). Chưa diễn ra cuộc họp, chưa có phân công, báo cáo hoặc mốc chốt kết quả.
- Không có hoàn tiền Pending hoặc Success trên giao dịch này. Trong cùng hồ sơ không có giao dịch khác Pending hoặc Success.
- Backend còn kiểm tra người yêu cầu, liên kết reservation của giao dịch và sức chứa giờ họp gốc. Xử lý lỗi từ API ngay cả khi nút đã hiện.

Khi bấm nút, chuyển bước trong cùng popup. Hiện lịch gốc, mã giao dịch, ô **Lý do khôi phục** (bắt buộc 1–2000 ký tự sau trim), nút **Quay lại** và **Xác nhận khôi phục**. Chỉ gửi khi Admin xác nhận. POST /api/admin/project-verifications/{verificationId}/recover-paid-booking với JSON:

```json
{"transactionId":"00000000-0000-4000-8000-000000000011","reason":"Đã kiểm tra PayOS và xác nhận giữ lịch họp ban đầu."}
```

HTTP 200 trả ProjectVerificationResponse trực tiếp, cùng cấu trúc detail.verification:

```json
{
  "id":"00000000-0000-4000-8000-000000000012",
  "projectId":"00000000-0000-4000-8000-000000000014",
  "projectTitle":"Gear Track","status":0,"submittedAt":"2026-12-01T09:50:00Z",
  "scheduledStartAt":"2026-12-03T02:00:00Z","scheduledEndAt":"2026-12-03T03:30:00Z",
  "createdAt":"2026-12-01T09:50:00Z","updatedAt":"2026-12-01T10:10:00Z",
  "bookingStatus":2,"reservationId":"00000000-0000-4000-8000-000000000015",
  "reservedUntil":"2026-12-01T10:05:00Z","bookingConfirmedAt":"2026-12-01T10:10:00Z",
  "assignmentEligibleAt":"2026-12-01T10:10:00Z"
}
```

BookingStatus: 0 None, 1 Held, 2 Confirmed, 3 Expired, 4 Cancelled, 5 Legacy. status của hồ sơ có thể vẫn Pending. Hiện **Đã khôi phục và xác nhận lịch thẩm định**, ẩn nút và tải lại chi tiết cùng danh sách. Chỉ hiện đã phân công khi dữ liệu assignments mới có phân công phù hợp.

## Xử lý lỗi HTTP

Ưu tiên body {code, message}. Xử lý ValidationProblemDetails.errors với 400. Nếu 401/403 không có body, dùng HTTP status. Hiện lỗi ngay trong popup hoặc dropdown. Giữ lý do khi lỗi, khóa nút lúc đang gửi. Với mạng, timeout và 5xx, báo **Chưa xác định được kết quả. Vui lòng tải lại chi tiết trước khi thử lại.** Khi xung đột, refresh dữ liệu và tính lại điều kiện. Không tự động gửi lại mutation.

| HTTP và code | Tiếng Anh từ backend | Thông báo tiếng Việt |
| --- | --- | --- |
| 400 INVALID_SPECIALIZATION | Provide at most 30 valid specialization IDs. / All specializations must exist and be active. | Chọn tối đa 30 chuyên ngành hợp lệ và đang hoạt động. |
| 404 ASSESSOR_NOT_FOUND | Assessor profile not found. Use the profile userId, not accountId. | Không tìm thấy hồ sơ thẩm định viên. |
| 409 SPECIALIZATION_CONFLICT | Specializations changed concurrently. Reload and retry. | Danh sách chuyên ngành vừa thay đổi. Vui lòng tải lại và chọn lại. |
| 401 UNAUTHORIZED | Invalid authentication session. | Phiên đăng nhập không hợp lệ. Vui lòng đăng nhập lại. |
| 403 FORBIDDEN | An active admin account is required. / Thiếu quyền nghiệp vụ | Bạn không có quyền thực hiện thao tác này. |
| 404 TRANSACTION_NOT_FOUND | Verification payment not found. | Không tìm thấy giao dịch của hồ sơ này. |
| 409 UNSUPPORTED_PAYMENT_PROVIDER | This payment provider is not supported for reconciliation. | Giao dịch này không hỗ trợ đối soát qua nhà cung cấp hiện tại. |
| 409 PAYMENT_DATA_MISMATCH | Provider order, amount, currency or payment-link ID does not match this transaction. / PayOS has not confirmed the full payment amount. | Thông tin giao dịch chưa khớp hoặc PayOS chưa xác nhận đủ tiền. |
| 409 PAYMENT_ASSOCIATION_MISMATCH | Payment does not belong to this verification's requester and package. | Giao dịch không khớp người yêu cầu hoặc gói thẩm định. |
| 409 PAYMENT_CONFLICT | Payment data changed concurrently. Reload and retry the same operation. | Giao dịch vừa thay đổi. Vui lòng tải lại trước khi đối soát lại. |
| 400 INVALID_REASON hoặc lỗi field Reason | Reason must contain 1 to 2000 characters. | Nhập lý do khôi phục từ 1 đến 2000 ký tự. |
| 404 VERIFICATION_NOT_FOUND | Verification not found. | Không tìm thấy hồ sơ thẩm định. |
| 404 PAYMENT_NOT_FOUND | Payment does not belong to this verification. | Giao dịch không thuộc hồ sơ thẩm định này. |
| 409 BOOKING_RECOVERY_NOT_ALLOWED | Only an unfinalized paid hold with a future meeting can be recovered. / A case with assignments or reports cannot be recovered. | Lịch không đủ điều kiện khôi phục. Kiểm tra giờ họp, phân công và báo cáo. |
| 409 PAYMENT_NOT_RECOVERABLE | Recovery requires one successful matching payment under booking review and no pending or completed refund. | Cần đúng một giao dịch thành công đang chờ xử lý lịch và không có hoàn tiền đang chờ hoặc đã hoàn tất. |
| 409 BOOKING_CAPACITY_UNAVAILABLE | The original meeting no longer has available capacity. | Khung giờ họp ban đầu đã hết chỗ. |
| 409 PROJECT_NOT_COMPLETED | Only completed projects are eligible. | Chỉ dự án đã hoàn thành mới đủ điều kiện thẩm định. |
| 409 VERIFICATION_CONFLICT | Data changed concurrently. Reload and try again. | Hồ sơ vừa thay đổi. Vui lòng tải lại trước khi thử lại. |

## Mã chẩn đoán trong HTTP 200

| diagnosticCode / failureReason | Tiếng Việt |
| --- | --- |
| LATE_PAYMENT_REVIEW_REQUIRED | Đã ghi nhận thanh toán sau khi điều kiện giữ chỗ hết hiệu lực. |
| BOOKING_PAYMENT_REVIEW_REQUIRED | Đã ghi nhận thanh toán nhưng chưa thể tự động xác nhận lịch. |
| DUPLICATE_PAYMENT_REVIEW_REQUIRED | Phát hiện giao dịch thanh toán trùng cần kiểm tra. |
| PARTIAL_PAYMENT_PENDING | Đã nhận một phần số tiền, đang chờ thanh toán đủ. |
| PARTIAL_PAYMENT_REVIEW_REQUIRED | Giao dịch thanh toán một phần cần kiểm tra. |
| PROVIDER_PAYMENT_CLOSED | Lệnh thanh toán đã đóng và chưa ghi nhận tiền. |
| CLOSED_PAYMENT_RECONCILIATION_REQUIRED | Lệnh thanh toán đã đóng nhưng chưa xác định được số tiền đã nhận. |
| PROVIDER_REJECTED | PayOS từ chối yêu cầu đối soát. |
| PROVIDER_STATUS_UNKNOWN | Chưa xác minh được trạng thái với PayOS. |
| INVALID_PROVIDER_SIGNATURE | Không xác thực được chữ ký phản hồi từ PayOS. |
| INVALID_PROVIDER_RESPONSE | Phản hồi từ PayOS không đủ dữ liệu hoặc không hợp lệ. |

Mã chưa biết dùng thông báo tiếng Việt theo thao tác, kèm mã kỹ thuật để tra cứu.

## Nghiệm thu

- Chọn B cho assessor đang có A, tải lại thấy A và B. Thử danh mục vừa bị vô hiệu hóa và userId sai.
- Đối soát giao dịch đang chờ, lỗi nhà cung cấp trong 200, giao dịch đã xác nhận lịch và giao dịch thanh toán muộn đủ điều kiện. Chỉ trường hợp cuối hiện khôi phục.
- Khôi phục thành công thì chi tiết cập nhật bookingStatus = 2. Thử lịch hết chỗ, có hoàn tiền và dữ liệu đổi trong lúc popup mở để kiểm tra lỗi tiếng Việt.
- Kiểm tra bấm lặp, thiếu quyền và timeout ở cả ba thao tác.

Nguồn UniNet_BE gồm SpecializationsController, SpecializationService, AdminProjectVerificationController, AdminProjectVerificationService, TransactionService, TransactionMapping và ProjectVerificationMapping.
