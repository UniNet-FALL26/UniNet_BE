# Phân tích onboarding UniNet trên Azure Container Apps

**Rủi ro chính là thiếu `AssessorOnboarding__RepresentativePosition`**. File `.env` local có đủ tám giá trị bạn liệt kê. Mẫu mặc định `ASSESSOR-AGREEMENT-V2` của backend hiện tại còn dùng `{{RepresentativePosition}}`. Nếu Azure chạy mẫu này và không có giá trị chức vụ, gửi hồ sơ hợp lệ sẽ trả **HTTP 503 `CONTRACT_DETAILS_NOT_CONFIGURED`** ngay lúc dựng hợp đồng. Phiên kiểm tra không phân giải được tên miền Azure, nên chưa xác nhận được revision, cấu hình hiệu lực hoặc response thực tế.

## Các biến dùng trong hợp đồng

Tất cả các biến dưới đây có tiền tố `AssessorOnboarding__`.

| Biến | Kiểm tra và ảnh hưởng |
|---|---|
| `CompanyName`, `CompanyAddress` | Đã có trong file local. Hiển thị thông tin đơn vị |
| `CompanyTaxCode`, `CompanyPhone` | Đã có. Nhập dưới dạng văn bản để giữ số 0 đầu |
| `RepresentativeName` | Đã có. Hiển thị tên người đại diện |
| `RepresentativePosition` | Thiếu trong file local. Điền chức vụ thực tế của người đại diện |
| `CompanyEmail` | Đã có. Đây là email liên hệ ghi trong hợp đồng |
| `MinimumWithdrawalAmount`, `PaymentProcessingDays` | Đã có. Mẫu tự thêm đơn vị VNĐ và ngày làm việc. Các giá trị này dùng để dựng nội dung hợp đồng |

Tám giá trị trong file local đều **không có dấu gạch chéo ngược ở cuối**. Khi nhập trên Azure, điền từng biến riêng và bỏ dấu `\` nếu đoạn sao chép có ký tự này. Bộ đọc `.env` giữ nguyên ký tự đó nếu nó thực sự nằm trong giá trị. Vì các trường trên là chuỗi, ký tự dư có thể xuất hiện nguyên văn trong hợp đồng. Backend hiện lưu nội dung và PDF gốc khi dựng hợp đồng, nên sửa các biến này có hiệu lực khi dựng tài liệu tiếp theo.

## Vì sao local chạy được

File local có `AssessorOnboarding__TemplatePath` riêng. Mẫu đó có thể thiếu placeholder chức vụ, hoặc bản local đang dùng build khác. Biến môi trường và tham số chạy cũng có thể ghi đè `.env`. Để phân biệt, đối chiếu mẫu thực tế và cấu hình hiệu lực local với image Azure.

Docker build của repo loại `.env*` qua `.dockerignore`. Khi dùng image build từ repo, khai báo biến trong Azure Portal tại **Container Apps → Revisions and replicas → Create new revision → Environment variables**. Sau khi lưu, kiểm tra revision đã sẵn sàng và đang nhận traffic. [Microsoft Learn](https://learn.microsoft.com/en-us/azure/container-apps/environment-variables)

## Cách kiểm tra trên Azure

1. Xác nhận revision chạy đúng image, có `AssessorOnboarding__Enabled=true`, tám biến hiện có và `AssessorOnboarding__RepresentativePosition`. Để trống `TemplatePath` nếu dùng mẫu đóng gói. Nếu dùng mẫu riêng, kiểm tra file thực sự tồn tại trong container.
2. Đặt `AssessorOnboarding__PublicBaseUrl=https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io`. Giá trị là origin HTTPS, bỏ phần `/api` và `/swagger/index.html`. Kiểm tra `FontPath` trỏ đến font hỗ trợ tiếng Việt, `StoragePath` là đường dẫn tuyệt đối ngoài `wwwroot`, và `KeyRingPath` dùng nơi lưu bền vững qua các revision.
3. Mở [health](https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/health) và [Swagger](https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/swagger/index.html). Swagger mở được xác nhận trang API phản hồi. Luồng dựng hợp đồng cần được kiểm tra qua request nộp hồ sơ.
4. Tạo lời mời thử trên Azure, mở biểu mẫu rồi xem **Network → Response** của `POST /api/assessor-onboarding/profile`.

| Response | Cách xử lý |
|---|---|
| `200` kèm `contractLink` | Mở hợp đồng và kiểm tra chức vụ, tiếng Việt, số tiền và thời hạn |
| `503 CONTRACT_DETAILS_NOT_CONFIGURED` | Kiểm tra chức vụ trước, sau đó kiểm tra các placeholder còn lại trong mẫu đang chạy |
| `503 CONTRACTS_DISABLED` | Kiểm tra `Enabled` trên revision nhận request |
| `503` HTML hoặc body rỗng | Xem trạng thái revision, log khởi động và ingress. Khi bật onboarding, backend kiểm tra đường dẫn mẫu, font và một số cấu hình lưu trữ ngay lúc khởi động |

## Email lời mời

Email trong hợp đồng và địa chỉ gửi thư dùng cấu hình riêng. API tạo lời mời có thể trả `201` và link ngay cả khi chưa có email được gửi. Nếu onboarding tắt khi tạo, lời mời đó không được xếp vào hàng đợi. Nếu bật, worker gửi email sau request.

- **Brevo** dùng `AssessorOnboarding__MailProvider=Brevo`, `AssessorOnboarding__Brevo__ApiKey` qua secret reference và `AssessorOnboarding__Brevo__From` đã xác minh. Đối chiếu log giao dịch trong Brevo sau khi tạo lời mời thử.
- **SMTP** dùng nhóm `AssessorOnboarding__Smtp__` gồm `Host`, `Port`, `From`, `Username` và `Password`. Để trống `PickupDirectory` trên production. Nếu không khai báo `MailProvider`, backend mặc định dùng SMTP.
- Nếu Azure và Render cùng dùng cơ sở dữ liệu, worker trên một host có thể nhận email do host kia tạo. Khi điều tra, đối chiếu log trên cả hai và kiểm tra khả năng giải mã dữ liệu hàng đợi bằng khóa Data Protection. Link trong email lấy origin từ instance tạo lời mời.

## Thay đổi cần áp dụng trong .env và trên Azure

| Nơi cấu hình | Thêm hoặc sửa |
|---|---|
| Backend `.env` local | Hai biến PayOS thẩm định bên dưới đã được thêm. Nếu kiểm thử bằng mẫu V2, bổ sung `AssessorOnboarding__RepresentativePosition=<chức vụ thực tế>` cạnh `AssessorOnboarding__RepresentativeName`. Giữ origin local cho onboarding khi chạy local. |
| Backend `.env.example` | Đã điền hai URL PayOS làm mẫu. Các giá trị bí mật lấy từ cấu hình riêng của môi trường. |
| Azure Container Apps | Thêm hai biến PayOS vào **Environment variables** của container backend. Thêm chức vụ đại diện, giữ tám trường hợp đồng ở bảng trên và đặt `AssessorOnboarding__PublicBaseUrl` theo origin Azure. File local không được đưa vào Docker image theo cấu hình build của repo. |

### Biến onboarding có thể bỏ

| Biến | Điều kiện |
|---|---|
| `AssessorOnboarding__TemplatePath` và `AssessorOnboarding__TemplateVersion` | Bỏ cả hai khi dùng mẫu V2 đi kèm image. Backend tự chọn mẫu và phiên bản. Giữ cả hai nếu dùng mẫu riêng, với đường dẫn bên trong container. |
| `AssessorOnboarding__SignatureStatement` | Bỏ nếu dùng câu xác nhận ký mặc định. Giữ nếu cần nội dung riêng. |
| `AssessorOnboarding__Smtp__PickupDirectory` | Bỏ trên Azure. Pickup chỉ dành cho Development. |
| Nhóm `AssessorOnboarding__Smtp__*` hoặc `AssessorOnboarding__Brevo__*` | Có thể bỏ nhóm của phương thức không được chọn. Giữ cả hai nhóm cũng được. Backend dùng đúng một phương thức theo `MailProvider`, mặc định là SMTP, và không tự chuyển phương thức khi gửi lỗi. |

Giữ `AssessorOnboarding__Enabled=true`, `PublicBaseUrl`, `StoragePath`, `FontPath` và `KeyRingPath` để chạy onboarding trên Azure. Khi chuyển từ mẫu riêng sang mẫu mặc định, kiểm tra hợp đồng tạo mới vì nội dung và các trường bắt buộc có thể thay đổi. Giữ volume và key ring hiện có khi tạo revision mới để backend tiếp tục xử lý dữ liệu đã mã hóa.

### URL chuyển hướng PayOS cho phí thẩm định dự án

```env
Payments__Verification__ReturnUrl=https://uninet-pearl.vercel.app/payment/result
Payments__Verification__CancelUrl=https://uninet-pearl.vercel.app/payment/result
```

UniNet_FE dùng chung `/payment/result` cho cả hai kết quả. Trang khôi phục ngữ cảnh thanh toán từ trình duyệt hoặc ứng dụng và gọi backend để kiểm tra trạng thái. Nếu mở URL trên trình duyệt khác hoặc mất phiên, người dùng có thể phải đăng nhập, mở lại hồ sơ đã thanh toán hoặc quay về ứng dụng. Query của PayOS chỉ là thông tin chuyển hướng. Trạng thái giao dịch dựa trên xác nhận từ backend.

- Điền đủ cả hai biến. Trong backend hiện tại, khi nhóm `Payments__Verification__*` đã có cấu hình, thiếu một URL hoặc dùng URL không hợp lệ có thể khiến checkout trả `503 PAYMENT_NOT_CONFIGURED` . Backend không bổ sung URL còn thiếu từ cặp biến dùng chung.
- Kiểm tra image Azure có hỗ trợ `Payments:Verification`. Giữ cấu hình `Payments__Advertisement__*` riêng cho luồng quảng cáo.
- PayOS gắn URL khi tạo link thanh toán. Link cũ có thể tiếp tục dùng URL cũ, kể cả khi backend trả lại giao dịch đang chờ. Dùng giao dịch thử mới để kiểm tra cả return lẫn cancel.
- URL chuyển hướng đưa người dùng về frontend. Cấu hình webhook PayOS vẫn trỏ tới backend và cần hoạt động để cập nhật giao dịch. Bản build web local có route `/payment/result`; URL Vercel chưa được xác minh trực tiếp trong phiên kiểm tra.

### Kiểm tra sau khi deploy

1. Tạo revision với image đúng phiên bản và các biến trong bảng trên. Kiểm tra revision sẵn sàng, đã nhận traffic và `/health` phản hồi.
2. Tạo lời mời thử. Kiểm tra nhận email, nộp hồ sơ và mở hợp đồng, gồm chức vụ và câu xác nhận ký. Nếu gặp 503, xem code trong bảng chẩn đoán phía trên.
3. Mở `https://uninet-pearl.vercel.app/payment/result` trực tiếp để kiểm tra route. Trong môi trường kiểm thử, tạo link PayOS mới, kiểm tra hủy và hoàn tất thanh toán bằng hai giao dịch thử riêng, rồi đối chiếu kết quả trên trang với trạng thái giao dịch backend.

## Mã nguồn đối chiếu

- `UniNet.API/Services/LocalEnvConfiguration.cs` và `.dockerignore`
- `UniNet.API/Program.cs` và `UniNet.API/Contracts/assessor-agreement-v2.txt`
- `UniNet.Application/Services/AssessorContractFiles.cs`, `AssessorOnboardingService.cs` và `AssessorContractTasks.cs`
- `UniNet_FE/src/app/payment/result.tsx`, `UniNet.Application/Services/PaymentOptions.cs` và `TransactionService.cs`
