# UniNet — Khắc phục dữ liệu phiên bản dự án và CV/Portfolio

## Nguyên nhân

Migration `20261224100000_AddProjectVersionNumbers` chỉ gán v1 cho một số hồ sơ cũ có snapshot và timestamp khớp tuyệt đối. Hồ sơ cũ còn `ProjectVersion = NULL` bị loại khỏi các query thẩm định phiên bản hiện tại. CV/Portfolio và danh sách chọn dự án đã lọc nhầm theo kết quả thẩm định, làm mất dự án hợp lệ. Dashboard chỉ dùng phân công đang hoạt động, nên không hiện phân công đã hoàn thành.

## Backend (đã sửa trong source)

- Migration bù `20261225100000_BackfillLegacyProjectVersions`: quy ước toàn bộ hồ sơ trước khi quản lý phiên bản thuộc mốc khởi tạo v1. Không sửa trạng thái, ngày, báo cáo, số điểm, dữ liệu snapshot hoặc hồ sơ đã có số phiên bản. Không thêm bảng/cột. Không thể rollback riêng phần gán số này một cách chính xác vì hồ sơ v1 thật và hồ sơ backfill không có cột phân biệt.
- Các API hub, lịch sử, hồ sơ thẩm định, phân công, portfolio và CV dùng cùng quy ước legacy v1, kể cả nếu có bản ghi NULL chưa được backfill. v2 trở lên tuyệt đối không nhận kết quả v1.
- Thẩm định không phải điều kiện thêm hoặc hiển thị dự án trong CV/Portfolio. Giữ điều kiện dự án đã hoàn thành, thuộc người tạo hoặc thành viên đang hoạt động. Dự án chưa thẩm định, đang chờ, không đạt hoặc đã đạt đều được thêm và hiển thị. Chỉ hiển thị huy hiệu đạt, điểm và dữ liệu chứng nhận khi kết quả đạt khớp phiên bản hiện tại. Các dự án và section người dùng chủ động ẩn vẫn được xử lý theo quy tắc hiện có.
- Quyết định terminal cũ thiếu ngày vẫn giữ nguyên kết quả; không tạo ngày giả. Dữ liệu công nghệ JSON cũ được đọc an toàn.
- Nếu thiếu snapshot phiên bản trước, API changes trả `comparisonAvailable=false` và nội dung phiên bản đang xem nếu có; không báo nhầm không có thay đổi. Nếu chính phiên bản cũ thiếu snapshot thì vẫn trả lỗi `PROJECT_VERSION_NOT_FOUND` khi yêu cầu nội dung của nó. Lịch sử kết quả vẫn truy xuất được.
- Người ngoài nhóm không nhận nội dung snapshot hay chi tiết báo cáo qua `verified-version`; dùng hub để lấy trạng thái, điểm, ngày, assessor.

## Áp dụng bản vá giao diện

Hai repository giao diện chỉ có quyền đọc trong phiên BE, nên patch đã được tạo ở đây và kiểm tra `git apply --check`, TypeScript diagnostics trên các file đã sửa trong bộ nhớ. Chưa áp dụng vào source FE/Dashboard và chưa kiểm thử bằng browser/deploy.

Chạy từ `D:\SEP490\UniNet_BE` sau khi kiểm tra git status của hai repository:

```powershell
git -C ..\UniNet_FE apply --check D:/SEP490/UniNet_BE/outputs/version-regression-fix/UniNet_FE-version-regression.patch
git -C ..\UniNet_FE apply D:/SEP490/UniNet_BE/outputs/version-regression-fix/UniNet_FE-version-regression.patch
git -C ..\UniNet_Dashboard apply --check D:/SEP490/UniNet_BE/outputs/version-regression-fix/UniNet_Dashboard-assignment-overview.patch
git -C ..\UniNet_Dashboard apply D:/SEP490/UniNet_BE/outputs/version-regression-fix/UniNet_Dashboard-assignment-overview.patch
```

Không force apply nếu có xung đột; đối chiếu các file thay đổi. Bản vá FE này thay thế bản vá trước đó: picker và gallery không lọc theo trạng thái thẩm định, thống nhất preview CV và chỉnh sửa. CV đã nộp trước đây vẫn hiển thị quyết định đã lưu trong snapshot, không gán phiên bản giả. Dashboard phân biệt phân công đang hoạt động và hoàn thành.

## Kiểm tra database (chỉ SELECT)

Backup database trước khi migration. Kiểm tra đúng connection string của môi trường muốn cập nhật. Không reset/drop database.

```sql
SELECT p."Id", p."Title", p."Version", v."Id" AS "VerificationId",
       v."ProjectVersion", v."Status", v."FinalizedAt",
       v."ProjectSnapshotJson" IS NOT NULL AS "HasSnapshot"
FROM "Projects" p
JOIN "ProjectVerifications" v ON v."ProjectId" = p."Id"
WHERE p."Title" ILIKE '%FairSplit%' OR p."Title" ILIKE '%MediCheck%' OR p."Title" ILIKE '%UniCare%'
ORDER BY p."Title", v."SubmittedAt" DESC;

SELECT "Status", COUNT(*) FROM "ProjectVerifications"
WHERE "ProjectVersion" IS NULL GROUP BY "Status";
```

Sau khi áp dụng cả hai migration phiên bản và deploy BE, query đếm NULL phải không còn hồ sơ legacy. `Status=1` là Verified, `Status=2` Failed, `Status=0` Pending, `Status=3` Cancelled. Không gán Verified bằng SQL nếu hồ sơ chưa thật sự đạt.

## Kiểm thử tích hợp sau deploy

- Dự án legacy đã đạt và chưa có số phiên bản: hub phải trả `version=1`, `verification.projectVersion=1`, `currentVersionVerificationStatus=Verified`; các API lịch sử và portfolio trả cùng kết quả. Ngày/điểm chỉ hiện nếu có dữ liệu thật.
- Người sở hữu/thành viên đang hoạt động của dự án đã hoàn thành: API eligible-projects trả mọi dự án đủ điều kiện thành viên và trạng thái dự án, bất kể trạng thái thẩm định. Kiểm tra cả 4 trạng thái chưa thẩm định, chờ, không đạt, đạt. Các lựa chọn phải hiện nhất quán trong editor, CV công khai và CV ứng tuyển.
- Chỉnh sửa nội dung nghiệp vụ sau thẩm định v1: tăng lên v2, dự án vẫn xuất hiện ở CV công khai và không có badge/score v1 trên v2. Thẩm định v2 đạt sẽ hiện huy hiệu và điểm mới mà không cần chọn thêm dự án lần nữa.
- Dự án có các hồ sơ v1 khác nhau: không tạo một version cho mỗi attempt. Kết quả thẩm định cùng version được chọn theo chính sách hiện hành (hub hiển thị attempt mới nhất, CV dùng quyết định terminal mới nhất).
- User ngoài dự án chỉ xem summary; API versions/changes và report chi tiết không cho phép truy cập.
- Dashboard hồ sơ Verified có phân công Completed phải hiển thị thẩm định viên và báo cáo đã gửi thay vì yêu cầu phân công lại.

Giới hạn: v1 là mốc kế thừa tại thời điểm đưa chức năng phiên bản vào hệ thống, không có ý nghĩa rằng nội dung hiện tại chắc chắn giống hoàn toàn nội dung được thẩm định trước thời điểm đó. Dữ liệu lịch sử chưa từng lưu không thể khôi phục trung thực. Không chạy migration hoặc deploy lên database thật trong phiên sửa code này.
