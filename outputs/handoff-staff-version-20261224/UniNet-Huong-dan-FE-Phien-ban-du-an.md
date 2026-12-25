# UniNet_FE – Triển khai phiên bản dự án

Đối chiếu BE và UniNet_FE ngày 24/12/2026. Người ngoài chỉ xem bản hiện tại, thông tin và kết quả tổng quan; chủ dự án/thành viên xem lịch sử, thay đổi và báo cáo chi tiết.

## 1. Nghiệp vụ

- Tạo dự án version=1, hiển thị v1.0. Database dùng int. Sửa trước thẩm định giữ version; sau kết quả chính thức Verified/Failed, lần sửa nội dung liên quan thẩm định đầu tiên tăng version +1; sửa tiếp khi chưa thẩm định không tăng.
- Không tăng khi lưu không đổi hoặc chỉ đổi logo. Pending khóa sửa. Hủy yêu cầu không tạo version. Thẩm định lại không đổi nội dung vẫn cùng version, có thể có nhiều yêu cầu.
- Theo dõi tên/mô tả/chuyên ngành/công nghệ/tính năng/kết quả/tài liệu/media/link/thời gian/thành viên/vai trò và thông tin dự án ngoài; không tăng do tuyển dụng, logo, tổng kết cá nhân, Git thông thường.
- FE không gửi version lúc create/update/verification và không tự tăng. Backend quyết định. Không kế thừa điểm/badge/ngày đạt/assessor của bản cũ. Snapshot cũ lưu trong ProjectVerifications, không audit từng lần lưu. Legacy projectVersion=null không đoán v1.0.
- Ví dụ v1 đạt 80 -> sửa -> v2 chưa thẩm định -> sửa tiếp vẫn v2 -> v2 không đạt -> sửa -> v3 chưa thẩm định.

## 2. File FE cần sửa

| File | Nội dung |
|---|---|
| src/types/project-hub.ts; src/services/project-hub.service.ts | Types và 2 GET mới, currentRoot /project-hub, không fallback plural. |
| src/components/projects/hub/ProjectHubDetailScreen.tsx | Badge version, summary đúng current, tab Lịch sử phiên bản riêng nội bộ; giữ projectReportAccessKey. |
| src/components/projects/hub/PartnerProjectDetailScreen.tsx | Wrapper chung, chỉ current/summary. |
| src/components/projects/hub/ProjectVerificationCard.tsx | CTA/status current version. |
| src/components/projects/VerificationDossierScreen.tsx; VerificationResultScreen.tsx | Badge version của hồ sơ đang xem. |
| src/types/project-verification.ts; src/services/project-verification.service.ts | Verification.projectVersion nullable; giữ workflow hiện tại. |
| src/services/assessor.service.ts; src/components/assessor/AssignmentDetailContent.tsx | AssignmentDetail.projectVersion ở root; hiển thị trong chi tiết ca/report. |
| src/types/portfolio.ts; src/components/profile/PortfolioProjectCard.tsx; PortfolioProjectDetails.tsx | version/projectVersion, CV/Portfolio, detail đúng nguồn. |
| Mine/Discover/project cards/entry point CV và Partner | Current version; không gọi lịch sử N+1. |

Tận dụng HubPanel, HubStatus, HubAction, modal, navigation, i18n, API client và theme hiện có. Kiểm tra router thực tế, không tạo trang trùng.

## 3. Phân quyền và privacy

| Hành động | Chủ | Thành viên active | Student ngoài nhóm | Partner |
|---|---|---|---|---|
| Xem current content nếu có quyền truy cập | Có | Có | Có | Có |
| Xem summary: status/score/assessor/date | Có | Có | Có | Có |
| Lịch sử, so sánh | Có | Có | Không | Không |
| Báo cáo chi tiết: criteria/checks/findings/recommendations | Có | Có | Không | Không |
| Sửa nội dung chính/đăng ký thẩm định | Có nếu hợp lệ | Không | Không | Không |
| Thêm tài liệu/demo | Có | Theo quyền BE | Không | Không |

Chỉ cho gọi history/report khi account Student, response đúng viewerKey/accountId và projectId, isOwner===true hoặc isMember===true. Giữ projectReportAccessKey; không dựa membership stale từ card/route. Cache key accountId+projectId+version, abort/clear khi đổi account/project/route. Former member không xem. Hidden: chủ/member đọc lịch sử, không sửa/thẩm định. Assessor được phân công xem assignment theo riêng, không dùng API history Student.

**Privacy gap BE:** GET /api/project-hub/{id}/verified-version hiện cho Partner và trả cả result.reports + snapshot. Không dùng endpoint này ở detail công khai, CV/Portfolio hoặc Partner. Không gọi list/detail/result/draft/history/report cho outsider; chỉ dùng summary. Ngừng gọi API không ngăn truy cập trực tiếp. BE cần redaction/disable hoặc đổi contract endpoint để không lộ báo cáo/snapshot chi tiết cho người ngoài; test trực tiếp token Partner trước release. Tài liệu chưa sửa BE.

## 4. API hiện tại: Project Hub

GET /api/project-hub/{projectId}; GET /api/project-hub/mine; GET /api/project-hub/discover. Bearer; response HubProject giữ field cũ, thêm version và currentVersionVerificationStatus.

Ví dụ trích phần liên quan:

    {
      "id": "92492622-86af-4ba3-8b73-bcdbc968f28d",
      "title": "UniNet",
      "version": 2,
      "currentVersionVerificationStatus": "NotVerified",
      "isOwner": true,
      "isMember": true,
      "verification": null
    }

Ví dụ v2 đạt:

    {
      "id": "92492622-86af-4ba3-8b73-bcdbc968f28d",
      "version": 2,
      "currentVersionVerificationStatus": "Verified",
      "verification": {
        "id": "7bfc8169-4df4-4fb1-abed-fd0ec815dbb0",
        "status": "Verified",
        "projectVersion": 2,
        "finalizedAt": "2026-12-24T04:00:00Z",
        "verifiedAt": "2026-12-24T04:00:00Z",
        "totalScore": 85.5,
        "assessor": {
          "userId": "6508d506-f0cb-44d6-a6eb-4d832a4485bf",
          "fullName": "Nguyễn Văn An",
          "nickname": "An",
          "avatarUrl": null
        }
      }
    }

verification.id = verificationId, không projectId/assignmentId/reportId. Chỉ show score/badge/assessor/date nếu verification.projectVersion == version. verifiedAt chỉ Verified; finalizedAt cả Failed. Không dùng project.updatedAt làm ngày đạt. Assessor.userId là profileId, link GET /api/profile/assessor/{profileId} theo routing sẵn có; null thì không tạo link giả. Điểm 0 hợp lệ, không score || null; không tự quyết Pass từ score vì có mandatory checks. 
Summary status string; dossier enum Pending=0, Verified=1, Failed=2, Cancelled=3. NotVerified là label server, không phải enum DB. Summary bỏ Cancelled; chỉ hủy thì NotVerified. Trước deploy version/status undefined thì ẩn badge version, show chưa có thông tin, không đoán 1 hoặc gọi latestFinalResult để suy diễn. explicit NotVerified + verification null thì hiện “Phiên bản hiện tại chưa thẩm định”. Legacy /api/projects cũng có version; ưu tiên hub, không merge ghi đè version/verification.

| Status | Label |
|---|---|
| NotVerified | Chưa thẩm định |
| Pending | Chờ thẩm định |
| Verified | Đạt thẩm định |
| Failed | Không đạt thẩm định |
| Cancelled (hồ sơ riêng) | Đã hủy |
| unknown/thiếu | Chưa có thông tin thẩm định |

## 5. API mới: danh sách phiên bản

GET /api/project-hub/{projectId}/versions?page=1&pageSize=20

Bearer, Student chủ/member active. page=1, pageSize=20 (clamp 1–50). Descending version; mỗi version một item, gồm current kể cả chưa có hồ sơ. List không tải snapshot.

    {
      "projectId": "92492622-86af-4ba3-8b73-bcdbc968f28d",
      "currentVersion": 3,
      "latestVerifiedVersion": 1,
      "legacyVerificationCount": 0,
      "items": [
        {
          "version": 3, "isCurrent": true, "verificationStatus": "NotVerified",
          "verificationId": null, "verificationCount": 0, "totalScore": null,
          "finalizedAt": null, "verifiedAt": null, "snapshotCapturedAt": null
        },
        {
          "version": 2, "isCurrent": false, "verificationStatus": "Failed",
          "verificationId": "30c8628c-c342-4566-8f5e-75cfcaf7aa76",
          "verificationCount": 1, "totalScore": 60, "verifiedAt": null,
          "finalizedAt": "2026-12-22T04:00:00Z",
          "snapshotCapturedAt": "2026-12-21T04:30:00Z"
        },
        {
          "version": 1, "isCurrent": false, "verificationStatus": "Verified",
          "verificationId": "7bfc8169-4df4-4fb1-abed-fd0ec815dbb0",
          "verificationCount": 1, "totalScore": 80,
          "finalizedAt": "2026-12-18T03:30:00Z",
          "verifiedAt": "2026-12-18T03:30:00Z",
          "snapshotCapturedAt": "2026-12-17T09:00:00Z"
        }
      ],
      "totalVersions": 3, "page": 1, "pageSize": 20
    }

latestVerifiedVersion = version lớn nhất từng đạt (có thể sau đó cùng version Failed), không chứng nhận dựa trường này. Nếu show ghi “Phiên bản từng đạt gần nhất”. verificationCount gồm cả hủy; summary lần gửi mới nhất không Cancelled. verificationId nullable. Xem mọi lần thẩm định dùng GET /api/projects/{projectId}/verifications?page=1&pageSize=10 trả page,pageSize,totalItems,totalPages,verifications; lọc item.projectVersion và paginate tiếp nếu cần (chưa hỗ trợ query projectVersion). Không load tất cả ngay. legacyVerificationCount >0 note “Có N hồ sơ cũ chưa xác định phiên bản”, link hồ sơ hiện có, không đoán.

## 6. API mới: nội dung và thay đổi

GET /api/project-hub/{projectId}/versions/{version}/changes

Version int (2 không phải 2.0); Student owner/member. Response minh họa:

    {
      "projectId": "92492622-86af-4ba3-8b73-bcdbc968f28d",
      "version": 2, "previousVersion": 1,
      "project": {
        "id": "92492622-86af-4ba3-8b73-bcdbc968f28d",
        "title": "UniNet", "projectField": "Software",
        "description": "Nền tảng hợp tác và cơ hội nghề nghiệp",
        "status": 2, "leaderId": null, "skills": [], "members": [],
        "leader": null, "ownerUserId": null, "externalDetails": null,
        "specialization": null, "details": null, "logoUrl": null,
        "technologies": ["React", ".NET", "Redis"], "recruitment": null,
        "createdAt": "2026-12-01T06:00:00Z", "updatedAt": "2026-12-21T04:00:00Z"
      },
      "capturedAt": "2026-12-21T04:30:00Z",
      "changes": [
        { "field": "technologies", "before": [".NET", "React"], "after": [".NET", "React", "Redis"] },
        { "field": "description", "before": "Nền tảng hợp tác", "after": "Nền tảng hợp tác và cơ hội nghề nghiệp" }
      ]
    }

project = AssignmentProjectResponse (dùng/extend AssessorProject, không phải HubProject). Bản cũ lấy snapshot chính thức, current đọc live, capturedAt null nếu current. previousVersion=null và changes=[] với v1. V>1 changes=[] thì nói không phát hiện khác biệt trong trường được so sánh, không khẳng định không có edit. 404 PROJECT_VERSION_NOT_FOUND nếu version hoặc snapshot bản cần/bản trước không có. Không dựng lịch sử giả.

| field | Nhãn |
|---|---|
| title / description | Tên / Giới thiệu |
| projectField | Lĩnh vực legacy nếu có |
| specialization | Chuyên ngành (ID; tra catalog nếu resolve được) |
| technologies | Công nghệ |
| details.description | Mô tả chi tiết |
| details.features | Tính năng |
| details.results | Vấn đề, giải pháp, mục tiêu, kết quả |
| details.documents | Tài liệu |
| details.media | Hình ảnh/video |
| details.links | Link |
| details.startDate / details.actualEndDate | Ngày bắt đầu/kết thúc |
| members | Thành viên/vai trò/trạng thái |
| leaderId | Trưởng dự án |
| externalDetails | Dự án ngoài |

before/after JSON động: scalar/array/object/null. UI trước-sau, added/removed, file name/type/link hợp lệ, thành viên map userId với tên snapshot nếu có, object collapsible. Null=chưa cập nhật. Không render raw JSON dài hay suy diễn ai/lúc nào sửa từng field; file/repository URL không bảo đảm nội dung ngoài bất biến.

## 7. Types và service

    export type VersionVerificationStatus =
      'NotVerified' | 'Pending' | 'Verified' | 'Failed' | 'Cancelled';
    // HubProject: version?: number;
    // currentVersionVerificationStatus?: VersionVerificationStatus;
    // PortfolioProjectVerification: projectVersion?: number | null;
    // PortfolioProject: version?: number | null;
    // Verification: projectVersion?: number | null;
    // AssignmentDetail: projectVersion?: number | null;
    export type ProjectVersionItem = {
      version: number; isCurrent: boolean;
      verificationStatus: VersionVerificationStatus;
      verificationId: string | null; verificationCount: number;
      totalScore: number | null; finalizedAt: string | null;
      verifiedAt: string | null; snapshotCapturedAt: string | null;
    };
    export type ProjectVersionHistory = {
      projectId: string; currentVersion: number;
      latestVerifiedVersion: number | null; legacyVerificationCount: number;
      items: ProjectVersionItem[]; totalVersions: number; page: number; pageSize: number;
    };
    export type JsonValue = null | boolean | number | string | JsonValue[] | { [key: string]: JsonValue };
    export type ProjectVersionChange = { field: string; before: JsonValue; after: JsonValue };
    export type ProjectVersionComparison = {
      projectId: string; version: number; previousVersion: number | null;
      project: AssessorProject; // Extend theo AssignmentProjectResponse nếu thiếu.
      capturedAt: string | null; changes: ProjectVersionChange[];
    };

Trong projectHubService:

    versions: (projectId: string, page = 1, pageSize = 20, signal?: AbortSignal) =>
      apiRequest<ProjectVersionHistory>(
        currentRoot + '/' + id(projectId) + '/versions?' +
        new URLSearchParams({ page: String(page), pageSize: String(pageSize) }),
        { signal, feedback: false }
      ),
    versionChanges: (projectId: string, version: number, signal?: AbortSignal) =>
      apiRequest<ProjectVersionComparison>(
        currentRoot + '/' + id(projectId) + '/versions/' + version + '/changes',
        { signal, feedback: false }
      ),

currentRoot đã xử lý /api; không read() fallback /project-hubs của 2 API mới. Không gọi khi chưa rõ quyền.

## 8. UI và lưu state

### A. Outsider/Partner
Badge vX.0 ở header/card, thông tin hiện tại, summary status/score/assessor/date. Không history, báo cáo chi tiết, tiêu chí hay nhận xét. Không gọi result/report/history. Nếu v1 đạt v2 chưa thẩm định, không hiện logo xác nhận v1. Không thêm request trên từng card.

### B. Owner/member
Thêm tab “Lịch sử phiên bản” (Tab='versions'), chỉ render khi membership được xác nhận; deep link không quyền về tổng quan. Load versions khi mở tab; list descending version, Hiện tại, trạng thái, tổng điểm, ngày finalized/verified, số lần thẩm định. Không coi snapshotCapturedAt là ngày tạo version.
Click item gọi changes, panel/modal read-only; xem các trường trước-sau. Không ghi đè live project state từ snapshot. Nút Xem hồ sơ khi verificationId có giá trị -> route hồ sơ cũ (GET /api/projects/verifications/{verificationId}, /result); back về tab history. Nhiều lần thẩm định xem list có phân trang mục 5. V1 chưa có previous; missing snapshot hiển thị trạng thái riêng, không ảnh hưởng detail. Loading/retry/empty từng panel.

### C. Mutation
PATCH /api/project-hub/{projectId} giữ request hiện có không thêm version. addResource, member update/invitation acceptance, đổi chuyên ngành cũng có thể tăng version. Nếu response HubProject dùng trực tiếp, API khác reload hub. So sánh previous.version vs response.version: tăng toast “Đã cập nhật dự án. Phiên bản mới v2.0 chưa được thẩm định.” Không tự tăng. Hint trước sửa bản đã đánh giá: thay đổi liên quan thẩm định sẽ tạo version mới. Invalidate detail/mine/discover/history/portfolio eligibility/dossier; clear old report, refetch focus. 409 reload và thử lại, Pending/Hidden giữ policy BE.

### D. Hồ sơ thẩm định và Assessor
POST /api/projects/{projectId}/verifications giữ request packageId. VerificationDetail.verification.projectVersion int nullable. Màn hình hồ sơ/result dùng version này, legacy null ẩn/“Chưa xác định phiên bản”, không lấy live version. GET /api/assignments/{id} AssignmentDetailResponse.projectVersion ở root, projectSnapshotCapturedAt; show vX.0 ở màn hình assessor dùng snapshot. Không đổi payment, meeting, assignment, rubric/report flow.

### E. CV/Portfolio/Partner
PortfolioProject.version và verification.projectVersion. Chỉ hiện dự án UniNet đạt khi status Verified và projectVersion==version; bản mới chưa đạt ẩn khỏi public CV/Portfolio và list chọn. BE lọc portfolio công khai và hồ sơ ứng tuyển mới; eligible-projects vẫn có thể trả chưa đạt nên FE phải lọc. Không xóa vĩnh viễn lựa chọn đã lưu. Manual project không projectId không gắn chứng nhận giả.
Nếu cùng version tái thẩm định Pending, Portfolio có thể dùng official result gần nhất của chính version; hub show Pending. Không dùng điểm version khác. Chi tiết từ CV/Portfolio/Partner gọi current hub bằng projectId, không verified-version, back đúng nguồn. Hồ sơ ứng tuyển đã gửi là snapshot lịch sử, không tự chỉnh/xóa; mở link dự án sống xem current.

## 9. Lỗi

| HTTP/code | Message |
|---|---|
| 401 | Phiên đăng nhập hết hạn. |
| 403 FORBIDDEN hoặc body rỗng | Không có quyền xem lịch sử phiên bản. |
| 404 PROJECT_NOT_FOUND | Không tìm thấy dự án. |
| 404 PROJECT_VERSION_NOT_FOUND | Không có dữ liệu phiên bản đáng tin cậy. |
| 404 VERIFIED_VERSION_NOT_AVAILABLE | Không có kết quả đạt bản hiện tại; không fallback báo cáo cũ. |
| 409 PROJECT_VERIFICATION_IN_PROGRESS | Dự án đang thẩm định, đợi hoàn tất mới sửa. |
| 409 PROJECT_HIDDEN | Dự án đã bị ẩn, không thể sửa/thẩm định. |
| 409 PROJECT_CONFLICT / SPECIALIZATION_CONFLICT | Dữ liệu vừa thay đổi, tải lại và thử lại. |
| 404 route chưa deploy | Lịch sử chưa khả dụng; không dựng dữ liệu giả. |
| Mạng/5xx | Không tải được, thử lại riêng panel. |

Code/status thực tế, không coi mọi 404 là route thiếu. Timestamp UTC -> VN timezone; date-only giữ ngày.

## 10. Acceptance

- [ ] Tạo v1, sửa trước thẩm định giữ v1; sau đạt/fail sửa -> v2; sửa tiếp giữ v2; no-op/logo không tăng.
- [ ] Pending khóa sửa, hủy không tăng, retry cùng version, 409 rõ.
- [ ] Bản mới không mượn score/logo/assessor/date cũ ở public/card/portfolio, kể cả cache/refocus.
- [ ] Owner/member thấy history/diff/report đúng verificationId. Nonmember/Partner chỉ summary, không gọi report/history; direct token ngoài nhóm bị từ chối (riêng verified-version BE cần fix).
- [ ] Hidden owner/member đọc, không sửa; nonmember không đọc; former member/đổi account xóa cache.
- [ ] Dossier sinh viên/assessor vẫn v1 dù live v2.
- [ ] v1 changes=[], 404 missing snapshot, legacy null/count, score 0, assessor/date null, nhiều attempt, pagination.
- [ ] CV/Portfolio/eligible list đúng version, click detail/back đúng nguồn.
- [ ] Không gọi /api/api, /project-hubs cho API mới, N+1; loading/retry/abort/responsive.

## 11. Điều kiện release

BE migration 20261224100000_AddProjectVersionNumbers và deploy rồi mới integration test. FE không migrate. Legacy ProjectVersion=null vẫn giữ report cũ nhưng không chứng nhận live version nếu thiếu căn cứ. Handoff không tạo API mới ngoài contract đã có.

Nguồn BE: ProjectHubController.cs, ProjectHubContracts.cs, ProjectHubService.Versions.cs, VerificationProjectVersions.cs, ProjectVerificationSummaries.cs, ProjectVerificationContract.cs, AssignmentContract.cs, PortfolioContracts.cs/PortfolioService.cs.
