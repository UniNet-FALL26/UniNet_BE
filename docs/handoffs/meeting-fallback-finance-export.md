# UniNet – Google Meet dự phòng và xuất báo cáo tài chính (Backend handoff)

## 1. Triển khai backend

- Jitsi luôn là lựa chọn đầu tiên. Khi chưa có phòng, BE tạo tên phòng Jitsi ngẫu nhiên và thử HTTP GET URL (timeout 8 giây). 2xx/3xx cho biết trang phản hồi, không chứng minh media hoạt động. Nếu lỗi HTTP, timeout hoặc cấu hình Jitsi không hợp lệ, BE thử Google Meet nếu đã bật và có đủ credential.
- Không tự đổi phòng đã tồn tại trên GET/join: người dùng không bị tách thành nhiều phòng. Assessor được phân công dùng API switch nếu phòng đã tạo nhưng không vào được, lỗi 502 trong trình duyệt, âm thanh/video lỗi, hoặc cần quay lại Jitsi. Phòng cũ vẫn được giữ nếu tạo phòng mới thất bại.
- Link Google được tạo thật qua POST https://meet.googleapis.com/v2/spaces. Không dùng token Google Sign-In của sinh viên. ExternalMeetingId lưu resource name của Google, không lưu token trong DB.
- Chuyển phòng không reset start/end/report deadline; link hết công bố sau khi End. API chỉ kiểm soát quyền truy cập link qua UniNet, không thể thu hồi link bên thứ ba đã được chia sẻ hoặc buộc mọi người rời phòng cũ. Không tự động end conference bên ngoài.
- PostgreSQL dùng transaction + advisory try-lock cho mutations cùng assignment; conflict trả 409. Không tự retry POST Google: timeout sau khi Google đã tạo room hoặc DB commit thất bại có thể để lại một room bên Google chưa được UniNet sử dụng; không có provider idempotency key cho spaces.create. Chỉ một room được lưu/advertise bởi UniNet.

### Migration

Migration: 20261231120000_AddMeetingProviders
Thêm 3 cột nullable vào ProjectVerifications: MeetingProvider (varchar20), MeetingJoinUrl (varchar500), ExternalMeetingId (varchar200). Dữ liệu cũ không backfill; MeetingRoomName cũ được hiểu là Jitsi. Không tạo bảng mới. Không cần migration cho báo cáo.

Backup DB, xác nhận connection string đúng môi trường (biến ConnectionStrings__UniNet ưu tiên hơn .env), review SQL trước khi apply:

```powershell
dotnet ef migrations script 20261228100000_AddTransactionPaidAmount 20261231120000_AddMeetingProviders --project UniNet.Infrastructure --startup-project UniNet.API --output meeting-providers.sql
dotnet ef database update --project UniNet.Infrastructure --startup-project UniNet.API
```

Chỉ chạy update khi đã kiểm tra các migration còn thiếu và có backup; không chạy trực tiếp trên database production chưa được xác nhận. Sau đó deploy BE mới.

## 2. Đăng ký Google Meet (thực hiện bởi chủ tài khoản Google)

1. Vào https://console.cloud.google.com/ – chọn project UniNet hiện tại hoặc tạo project UniNet Meeting.
2. APIs & Services > Library, tìm Google Meet API và Enable. API service: meet.googleapis.com.
3. Google Auth Platform > Branding: điền app name, email hỗ trợ, email developer. Audience: nếu tài khoản Gmail thường, chọn External, Testing và thêm chính email tài khoản tạo cuộc họp vào Test users. Workspace Internal chỉ dùng được nếu tổ chức cho phép.
4. Data Access: thêm scope https://www.googleapis.com/auth/meetings.space.created (sensitive). Không thêm Drive hoặc Calendar scopes nếu không cần.
5. Clients > Create client > Web application, tên UniNet Meet Backend. Authorized redirect URI chính xác: https://developers.google.com/oauthplayground (không cần tạo callback FE).
6. Vào https://developers.google.com/oauthplayground/ , bánh răng > Use your own OAuth credentials. Nhập Client ID và Client Secret vừa tạo ở Playground, chọn Access type Offline. Không dùng credential mặc định của Playground.
7. Step 1: nhập scope https://www.googleapis.com/auth/meetings.space.created vào ô Input your own scopes > Authorize APIs. Chọn đúng tài khoản Google dùng để tổ chức và cấp quyền. Step 2: Exchange authorization code for tokens. Lưu Refresh token vào nơi bí mật. Nếu thiếu token, thu hồi grant cũ/đồng ý lại với offline consent.
8. Cấu hình biến môi trường local (.env không commit) hoặc Azure Container Apps > Secrets và Environment variables. Gán ClientSecret/RefreshToken qua secret reference. Không gửi token qua chat, screenshot hoặc log. Không đưa secret vào UniNet_FE Vercel.

```env
Jitsi__BaseUrl=https://meet.jit.si/
Jitsi__HealthCheckEnabled=true
GoogleMeet__Enabled=true
GoogleMeet__ClientId=<OAuth client ID>
GoogleMeet__ClientSecret=<OAuth client secret>
GoogleMeet__RefreshToken=<refresh token>
# GoogleMeet__AccessType=OPEN
```

Mặc định GoogleMeet__Enabled=false (không cấu hình không ảnh hưởng các phòng Jitsi khỏe mạnh). Không cần Meeting__PrimaryProvider; Jitsi được cố định làm chính theo yêu cầu. AccessType mặc định theo tài khoản Google. Chỉ bật OPEN sau khi chấp nhận rằng bất kỳ người có link có thể tham gia mà không gõ cửa; không chia sẻ link công khai. Kiểm thử host thực tế, chính sách khách ngoài tổ chức và việc tham gia khi chủ tài khoản tạo không online. Google không đảm bảo host vắng mặt luôn vào được chỉ nhờ API tạo space. Nếu cần, dùng tài khoản tổ chức/policy phù hợp hoặc chủ phòng tham gia/admit khách.

Tài khoản Gmail miễn phí: cuộc họp nhóm 3+ có giới hạn khoảng 60 phút. Ca UniNet 60 phút nên cần kiểm thử hoặc dùng gói phù hợp. External Testing refresh token thường hết hạn sau 7 ngày với scope Meet: tạo lại khi test, hoặc publish/hoàn thành yêu cầu verification để dùng lâu dài. Không coi OAuth Testing là sản xuất. Nếu revoke token, Jitsi vẫn hoạt động, nhưng Google sẽ trả lỗi.

Tài liệu chính thức:
- https://developers.google.com/workspace/meet/api/reference/rest/v2/spaces/create
- https://developers.google.com/workspace/meet/api/guides/authenticate-authorize
- https://developers.google.com/identity/protocols/oauth2/web-server
- https://developers.google.com/identity/protocols/oauth2
- https://support.google.com/meet/answer/7317473

## 3. UniNet_FE – tích hợp

Giữ các API cũ:
- GET /api/assignments/{assignmentId}/meeting
- POST /api/assignments/{assignmentId}/meeting (không body, idempotent nếu đã có phòng)
- POST /api/assignments/{assignmentId}/meeting/join
- POST /api/verificator/assignments/{assignmentId}/meeting/start
- POST /api/verificator/assignments/{assignmentId}/meeting/end

Metadata thêm provider: "Jitsi" | "GoogleMeet" | null, availableProviders: string[] (cấu hình được, không phải health status).
Join response thêm provider, joinUrl luôn là URL do BE trả. roomName vẫn trả marker khác null cho Google để tương thích code cũ; không dùng roomName để tự ghép URL. Chưa có phòng provider=null. Phòng legacy provider=Jitsi. Kết thúc joinUrl=null.

API mới (chỉ Assessor được phân công):
POST /api/assignments/{assignmentId}/meeting/switch-provider
Content-Type: application/json
{ "provider": "GoogleMeet", "expectedProvider": "Jitsi" }
Hoặc provider=Jitsi, expectedProvider=GoogleMeet. Nếu chưa có phòng, bỏ expectedProvider. Trả MeetingResponse như GET. Nếu target hiện tại trùng, trả lại phòng (idempotent). Không cho student/member switch.

Các file FE cần sửa:
- src/services/assessor.service.ts: bổ sung provider/availableProviders vào AssessorMeeting và join response; thêm switchMeetingProvider(id, provider, expectedProvider) gọi POST trên.
- src/types/verification-meeting.ts: bổ sung fields optional để tương thích BE cũ, validate giá trị enum, dùng safeMeetingUrl và kiểm tra host Google khi provider=GoogleMeet.
- src/app/(assessor)/assessor-assessments/[id].tsx: ở khối meeting, label nền tảng hiện tại, nút "Chuyển sang Google Meet" khi Jitsi đang dùng và Google có trong availableProviders; nút "Quay lại Jitsi" khi Google đang dùng. Nếu chưa tạo phòng, vẫn cho tạo phòng chính và có nút Google khi cấu hình khả dụng. Dùng canUseMeeting và mutate hiện có, cập nhật setRoom từ response và refresh detail, confirm trước khi chuyển, tránh bấm đồng thời. Không reset report draft/actual start. Nếu create lỗi Jitsi/Google, hiển thị error thay vì start cuộc họp.
- src/components/projects/VerificationMeetingScreen.tsx: tên nền tảng động, bỏ câu chỉ nhắc Jitsi; hiển thị trạng thái "Phòng họp đã đổi, vui lòng tham gia lại bằng link mới", không cho sinh viên chuyển.
- src/hooks/useVerificationMeeting.ts: read/join luôn lấy link mới, so sánh provider hoặc joinUrl thay đổi, không tự mở thêm tab, không sử dụng link cached. canCreate giữ quyền chủ dự án hiện tại.
- src/services/project-errors.ts và reportErrorMessage (assessor.service.ts): dịch JITSI_UNAVAILABLE, GOOGLE_MEET_NOT_CONFIGURED, GOOGLE_MEET_UNAVAILABLE, INVALID_MEETING_PROVIDER, MEETING_CONFLICT. Với MEETING_CONFLICT refresh rồi cho thao tác lại.
- UI chỉ hiển thị nút tham gia/bắt đầu/chuyển khi đến giờ như nghiệp vụ hiện tại; kết thúc không gọi API bên ngoài; giữ hạn report 48h từ meeting end trên UniNet.

## 4. UniNet_Dashboard – báo cáo

GET /api/admin/finance/report.xlsx?fromDate=2026-12-01&toDate=2026-12-31&type=ProjectVerification
- fromDate, toDate: ISO yyyy-MM-dd, cho cả hai hoặc bỏ cả hai (all time); end inclusive theo UTC+7. type optional: Advertisement hoặc ProjectVerification.
- File Content-Type application/vnd.openxmlformats-officedocument.spreadsheetml.sheet; Content-Disposition bao-cao-tai-chinh-yyyyMMdd.xlsx.
- GET /api/admin/finance/report.csv cũ vẫn hoạt động, tiếng Việt UTF8 BOM, 9 chỉ số, thêm cột đơn vị. CSV chỉ tổng hợp toàn hệ thống, không có filter.
- Cần cả finance.view và finance.report.export, roles Admin/Accountant. Lỗi INVALID_REPORT_PERIOD hoặc REPORT_TOO_LARGE (50.000 dòng mỗi nhóm, thu hẹp kỳ), INVALID_TRANSACTION_TYPE, FORBIDDEN.
- Định dạng: 6 sheet, header tiếng Việt, số tiền VND, freeze hàng đầu, autofilter các sheet chi tiết. Số quá 15 chữ số Excel lưu text chính xác thay vì làm tròn. Text người dùng lưu inline string để không bị thực thi công thức. Không xuất số tài khoản ngân hàng.

src/services/finance.service.ts:
```ts
report: async (filters?: {fromDate?: string; toDate?: string; type?: 'Advertisement' | 'ProjectVerification'}, format: 'xlsx' | 'csv' = 'xlsx') => {
  const response = await apiClient.get(base + '/report.' + format, {
    params: format === 'xlsx' ? filters : undefined,
    responseType: 'blob',
  });
  const url = URL.createObjectURL(response.data);
  const link = document.createElement('a');
  link.href = url;
  link.download = 'bao-cao-tai-chinh.' + format;
  document.body.appendChild(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
},
```

src/pages/accountant/AccountantStatisticsPage.tsx (handleExport), src/pages/admin/FinancePage.tsx (handleExport): modal chọn khoảng ngày tất cả/tháng này/tháng trước/tùy chỉnh; kiểm tra ngày hợp lệ; loại giao dịch; xlsx mặc định; CSV chỉ toàn hệ thống. Không hard-code phạm vi 30 giao dịch đang xem. Nút disable trong lúc tải, chỉ toast thành công sau khi nhận file; lỗi blob JSON hãy parse body để lấy code/message.
src/pages/accountant/AccountantWithdrawalsPage.tsx hiện dùng chung financeService.report() cho nút export rút tiền; đổi wording thành "Xuất báo cáo tài chính" nếu xuất chung, hoặc thiết kế endpoint rút tiền riêng sau này; không thông báo xuất riêng danh sách rút tiền khi chưa có API riêng.
tests/finance-browser-check.cjs: mock /report.xlsx, filename xlsx; thêm cases filter và blob error, giữ CSV case nếu có.

### Giới hạn dữ liệu báo cáo

Không tính toàn bộ tiền thực nhận là doanh thu. Tổng quan phân tách thực nhận theo loại, hoàn tiền, phần nền tảng thẩm định, ghi có ví, rút tiền đã chi. Khoản tạm giữ / thu nhập dự kiến / rút tiền chờ / hoàn tiền chờ là snapshot toàn hệ thống tại thời điểm xuất; không phải số dư lịch sử cuối kỳ và ghi rõ trên sheet. Rút tiền không gán nguồn quảng cáo/thẩm định; không đưa vào sheet rút tiền khi lọc riêng loại. Biến động ví lọc thẩm định dựa theo source reference commission, không quy các bút toán khác thành doanh thu.

PaidAmount là tổng lũy kế; không thể tách các lần trả thiếu/thừa qua các kỳ chỉ từ PaidAt. Báo cáo theo kỳ là quy thuộc lũy kế về ngày thanh toán đã biết, trạng thái chi tiết lúc xuất. Không tự suy diễn giao dịch thiếu PaidAt. Báo cáo ghi rõ hạn chế và không khẳng định đây là sao kê ngân hàng. Doanh thu quảng cáo ghi nhận chưa có policy riêng nên chỉ hiện số thực nhận quảng cáo, tránh gắn nhãn sai. Muốn báo cáo kế toán lịch sử chuẩn cần nguồn sự kiện thanh toán/đối soát ngân hàng.

## 5. Kiểm thử sau deploy

- Jitsi bình thường -> Google không được gọi, cả nhóm dùng cùng link.
- Jitsi HTTP 502 hoặc timeout lúc tạo -> Google nếu bật; mô phỏng bằng test/mock, không sửa URL production để tạo lỗi.
- Phòng Jitsi đã tạo nhưng video lỗi -> Assessor switch, các thành viên refresh và join mới. Switch lỗi -> giữ phòng cũ. Lặp request -> cùng link.
- Student không có quyền switch, assessor không được phân công không được switch, end rồi không switch; không reset start và deadline.
- Google OAuth thành công, inviter/assessor/student thật có thể vào phòng; kiểm tra 3+ người và host vắng mặt.
- XLSX mở bằng Excel/LibreOffice: 6 sheet, tiếng Việt, lọc/số liệu, giao dịch >30 dòng, tiền lớn không làm tròn, không công thức từ text.
- Báo cáo đối chiếu các số liệu toàn thời gian với summary API; kiểm tra hoàn tiền ngoài ngày tạo giao dịch, rút tiền cuối ngày, type filter, phân quyền và CSV cũ.

## 6. Patch giao diện sẵn để áp dụng

Do workspace chỉ cấp quyền ghi UniNet_BE, có 2 patch được tạo từ source FE/Dashboard hiện tại và đã chạy git apply --check thành công. Chưa áp dụng vào hai repo và chưa build/test UI thực tế. Review patch trước khi chạy:

```powershell
# Chạy từ D:\SEP490\UniNet_BE
git -C ../UniNet_FE apply --check ../UniNet_BE/docs/handoffs/UniNet_FE-meeting-finance.patch
git -C ../UniNet_FE apply ../UniNet_BE/docs/handoffs/UniNet_FE-meeting-finance.patch
git -C ../UniNet_Dashboard apply --check ../UniNet_BE/docs/handoffs/UniNet_Dashboard-meeting-finance.patch
git -C ../UniNet_Dashboard apply ../UniNet_BE/docs/handoffs/UniNet_Dashboard-meeting-finance.patch
```

Kiểm tra git diff, TypeScript, UI và test browser sau khi apply; không deploy FE/Dashboard xlsx trước khi BE mới sẵn sàng.
