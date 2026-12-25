# UniNet_Dashboard – Triển khai chức năng hồ sơ nhân viên

Đối chiếu UniNet_BE và Dashboard ngày 24/12/2026. Mục tiêu: Admin, Accountant, Verifier, Moderator tự cập nhật hồ sơ cá nhân. Không thay đổi quản lý nhân sự, không cần migration.

## 1. Phạm vi

- Menu tài khoản chung cho 4 role, không có Assessor, Student, Partner. Assessor sử dụng FE.
- Cho sửa họ tên, biệt danh, avatar, giới thiệu, email liên hệ, điện thoại, địa chỉ. Email đăng nhập, role, permissions, trạng thái account, IsVerified và ngày tạo chỉ đọc. Không chỉnh CoverUrl, không thêm StaffJson. Không sửa hồ sơ nhân viên khác, kể cả Admin.
- Việc cập nhật không làm mất IsVerified.

## 2. File cần điều chỉnh

| File | Công việc |
|---|---|
| src/components/layout/Header.tsx | Account dropdown: Hồ sơ cá nhân, Đổi mật khẩu (nếu triển khai), Đăng xuất; avatar/initials, tên và role. |
| src/services/auth.service.ts | Thêm getMe, updateStaffProfile, tái sử dụng mapRole, API client. |
| src/types/auth.ts | StaffProfileRequest, AuthContextType; Account.profile có thể null. |
| src/context/AuthContext.tsx | Action cập nhật currentUser và auth storage. |
| src/services/api.ts, dashboard-session.ts | Giữ interceptor, Bearer, refresh, session generation. |
| Router/layout | Route hoặc modal hồ sơ chung sau ProtectedRoute, dùng cho bốn role; không tạo bốn màn hình riêng. |

Client có base URL /api (dev proxy /api), gọi /profile/me và /profile/staff; không lặp /api/api. Không hardcode deployment hay dùng mock.

## 3. API xem hồ sơ

GET /api/profile/me (hoặc GET /api/auth/me; chỉ gọi một). Bearer. HTTP 200 AccountResponse trực tiếp, không trả token mới. Ví dụ JSON minh họa:

    {
      "id": "c23da469-f248-491e-9e1b-e17b2cf9be2c",
      "email": "an@uninet.example",
      "role": 4,
      "status": 1,
      "emailVerified": false,
      "profile": {
        "id": "47f0eaf5-5c9a-47d6-8bd5-c813538a13bf",
        "fullName": "Nguyễn Văn An",
        "nickname": "An",
        "displayName": "An",
        "avatarUrl": null,
        "coverUrl": null,
        "bio": null,
        "contactEmail": null,
        "phone": null,
        "address": null,
        "isVerified": true,
        "organizationName": null,
        "universityName": null,
        "major": null,
        "studentCode": null,
        "partnerType": null,
        "industry": null,
        "website": null,
        "websites": [],
        "assessorJson": null,
        "introduction": null
      },
      "profileComplete": true,
      "createdAt": "2026-12-17T03:00:00Z"
    }

Role: Verifier=3, Moderator=4, Accountant=5, Admin=6; Student=0, Partner=1, Assessor=2 không thuộc staff. AccountStatus Pending=0, Active=1, Suspended=2, Deleted=3. Active mới được sửa. Root id là accountId, profile.id là profileId; API self-profile không nhận ID. Dùng mapRole/dashboardRole hiện tại. displayName từ nickname, fullName riêng. profile=null -> lỗi hồ sơ, không tạo form giả.

## 4. API cập nhật

PUT /api/profile/staff, Bearer, Content-Type application/json; response 200 AccountResponse như GET, không wrapper/token. Request:

    {
      "fullName": "Nguyễn Văn An",
      "nickname": "An",
      "avatarUrl": null,
      "bio": "Nhân viên kiểm duyệt UniNet",
      "contactEmail": "an.contact@example.com",
      "phone": "0901234567",
      "address": "TP. Hồ Chí Minh"
    }

Không gửi accountId/profileId/role/status/permissions/email/isVerified.

    export type StaffProfileRequest = {
      fullName: string;
      nickname: string | null;
      avatarUrl: string | null;
      bio: string | null;
      contactEmail: string | null;
      phone: string | null;
      address: string | null;
    };
    const getMe = async () =>
      (await apiClient.get<Account>('/profile/me')).data;
    const updateStaffProfile = async (value: StaffProfileRequest) =>
      (await apiClient.put<Account>('/profile/staff', value)).data;

| Field | Validation BE |
|---|---|
| fullName | Required, trim, 1–255 ký tự |
| nickname | null/omitted giữ biệt danh cũ; string trim 1–100, không whitespace-only |
| avatarUrl | null/rỗng xóa ảnh; giữ URL cũ nếu không đổi; policy ảnh |
| bio | Nullable, max 4000 |
| contactEmail | Nullable, max 255, email hợp lệ có dấu chấm, không display name |
| phone | Nullable, max 30, 7–15 chữ số, cho phép + đầu chuỗi, (), khoảng trắng, chấm, gạch nối; giữ string |
| address | Nullable, max 2000 |

PUT: bỏ qua/null trường optional (trừ nickname) sẽ ghi null. Gửi toàn bộ form kể cả field không đổi, không PATCH partial làm mất dữ liệu. Body limit 32768 bytes.

### State/auth sau khi lưu

1. GET me khi mở trang, tạo local form và initial snapshot; Hủy khôi phục initial.
2. Disable Lưu lúc loading/không đổi/validation lỗi; chống double submit.
3. Sau HTTP 200 lấy AccountResponse làm nguồn dữ liệu chuẩn; cập nhật currentUser.account/profile, name (displayName/fullName/nickname/email), avatar, description, email, role/roleName.
4. Ghi cả uninet_account và uninet_auth_user, setCurrentUser. Không dùng saveAuthData vì hàm đó tạo session generation mới và yêu cầu token; không thay accessToken/refreshToken/expiresAt.
5. Kiểm tra accountId + session generation trước khi commit response, bỏ response của phiên đã logout/đổi account; nếu refresh xung đột thì reload me. Header cập nhật ngay và F5 đúng.
6. Reset form từ response; toast “Cập nhật thông tin cá nhân thành công.” Nếu lỗi giữ form, không báo thành công sai.

## 5. Upload ảnh – blocker cần phối hợp BE

POST /api/profile/images, multipart/form-data field file, Bearer. JPG/JPEG/PNG/WebP từ 1 byte đến 5 MiB. Response 200 { "url": "https://res.cloudinary.com/..." }. Browser/Axios tự đặt boundary. Chọn ảnh, validate, preview, upload rồi gửi avatarUrl trong PUT staff; không lưu base64/blob.

**Lưu ý phát hiện khi rà soát:** ProfileImagesController upload Cloudinary nhưng không tạo PortraitAssets. Staff() gọi PortraitAssetPolicy.Retain() và yêu cầu URL res.cloudinary.com mới có PortraitAssets thuộc tài khoản. Upload có thể thành công nhưng PUT báo INVALID_PORTRAIT_ASSET. /api/ai-images chỉ cho Student, không dùng cho staff. Không bypass bằng URL giả hoặc đổi host. BE cần đồng bộ upload/ownership (ghi asset tương ứng hoặc xác minh ảnh profile thuộc account), sau đó test end-to-end. Trước fix, cho giữ/xóa ảnh cũ; chưa bật đổi ảnh mới hoặc xử lý lỗi rõ. Đây là blocker BE chưa sửa trong tài liệu này.

## 6. UI

Trang/modal “Thông tin cá nhân”; header avatar + tên + role; nhóm thông tin chung và liên hệ, 2 cột desktop/1 cột mobile. Read-only email đăng nhập, vai trò, trạng thái/xác minh. Lưu thay đổi/Hủy, loading, retry, field validation, keyboard focus. Không đưa profile staff vào khu quản lý quyền hay profile công khai.

## 7. Lỗi

| HTTP/code | Thông báo |
|---|---|
| 400 INVALID_NAME | Họ tên phải có 1–255 ký tự. |
| 400 INVALID_NICKNAME | Biệt danh phải có 1–100 ký tự. |
| 400 INVALID_PROFILE | Dữ liệu hồ sơ không hợp lệ; map lỗi trường. |
| 400 INVALID_PORTRAIT_ASSET | Ảnh không thuộc tài khoản hoặc hết hạn. |
| 400 INVALID_IMAGE | Chọn JPG, PNG hoặc WebP tối đa 5 MB. |
| 400 validation problem | Đọc errors theo field, không giả định luôn có code. |
| 401 | Refresh theo interceptor; hết phiên chuyển login. |
| 403 FORBIDDEN_ROLE / body rỗng | Không có quyền chỉnh sửa. |
| 403 ACCOUNT_SUSPENDED | Tài khoản không hoạt động. |
| 404 ACCOUNT_NOT_FOUND / PROFILE_NOT_FOUND | Không tìm thấy tài khoản/hồ sơ. |
| 413/mạng/5xx | Không lưu được, giữ form để thử lại. |

## 8. Đổi mật khẩu (API hiện có, tùy tích hợp menu)

POST /api/auth/change-password, Bearer, JSON:

    {
      "currentPassword": "OldPassword123",
      "newPassword": "NewPassword456",
      "confirmPassword": "NewPassword456"
    }

All required max 1024; newPassword 8–1024, có chữ và số; confirm khớp chính xác. Không trim/log password. Thành công 204 No Content; BE tăng SessionVersion và thu hồi session. Clear auth local rồi chuyển login, không refresh/logout với token cũ; không parse JSON. Lỗi 400 INVALID_PASSWORD, PASSWORD_MISMATCH, INVALID_CURRENT_PASSWORD; 409 LOCAL_PASSWORD_UNAVAILABLE, PASSWORD_CHANGE_CONFLICT; 401/429. Form riêng, show/hide password.

## 9. Acceptance

- [ ] 4 role staff xem/sửa được; Student/Partner/Assessor bị chặn.
- [ ] GET lại đúng, role/permissions/email đăng nhập/status/IsVerified không đổi.
- [ ] Xóa field nullable; nickname null giữ nguyên; field không sửa giữ đúng.
- [ ] Header, storage, F5, refresh, chuyển account nhất quán.
- [ ] Validation, 400/403/404/timeout, loading, retry, responsive.
- [ ] Avatar giữ/xóa; upload mới chờ fix mục 5.
- [ ] Đổi password nếu làm: sai/mismatch/weak, 204 logout và login lại.

Nguồn BE: ProfileController.cs, ProfileService.cs, AuthContracts.cs, AuthService.cs, PasswordService.cs, ProfileImagesController.cs, PortraitAssetPolicy.cs, AccountRole.cs. API Staff đã implement; deploy BE tương ứng trước integration test, không migration riêng.
