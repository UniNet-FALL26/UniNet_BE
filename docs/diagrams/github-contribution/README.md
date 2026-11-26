# UniNet — Source-based GitHub Identity & Contribution diagrams

Đối chiếu working tree Backend và Frontend ngày **2026-11-24**. Tài liệu mô tả implementation đang có, không phải thiết kế tính năng tương lai. Không có application code, migration, database hoặc scoring policy nào được thay đổi trong task này.

## 1. Danh mục

| Tài liệu | Loại | Nội dung | Khối Mermaid |
|---|---|---|---:|
| [01 — ERD](./01_GITHUB_CONTRIBUTION_ERD.md) | Database | Account/identity/repositories; evidence/snapshot; Peer/calculation/publication/adjustment | 3 |
| [02 — Identity state](./02_GITHUB_IDENTITY_STATE.md) | State | OAuth flow, connection, project identity, hai identities cùng Active | 4 |
| [03 — Sync & Contribution state](./03_GIT_SYNC_CONTRIBUTION_STATE.md) | State | Jobs, checkpoint, snapshot, Peer, adjustment, Official lifecycle và release selection | 7 |
| [04 — Multiple account linking](./04_MULTI_GITHUB_ACCOUNT_SEQUENCE.md) | Sequence | Hai lần OAuth/link, conflict, unlink và reactivate riêng | 2 |
| [05 — Evidence to Contribution](./05_GIT_EVIDENCE_TO_CONTRIBUTION_SEQUENCE.md) | Sequence | Combined adjustment/scoped ingestion/capture; Peer/attribution/scoring/publication/read | 2 |
| [06 — Class diagram](./06_GITHUB_CONTRIBUTION_CLASS.md) | Class | Domain, constructor/interface boundaries, static policy dependencies, worker reuse | 4 |

Mỗi tài liệu có Source References, Important Business Rules và Assumptions/Gaps. Không dùng entity hoặc endpoint giả định.

## 2. Mô hình nhiều accounts → một Student result

1. Account UniNet có một UserProfile trong bảng **Users**, và nhiều GitHubOAuthConnections.
2. Student xác minh từng GitHub account qua OAuth chính thức. Body link chỉ nhận connectionId; owner lấy từ session được xác thực.
3. Trong Project, cùng UserProfileId có nhiều Active ProjectGitMemberIdentities. Unique partial index theo ProjectId + Provider + ExternalAccountId chỉ ngăn một actor có hai active owners trong **cùng Project**.
4. Project có N ProjectGitRepositories. Account A dùng Repo FE, Account B dùng Repo BE là ví dụ; schema không khóa một identity vào một repository.
5. Worker lưu immutable GitEvidenceVersion và project-scoped ProjectEvidenceObservation. Sync credential chứng minh quyền đọc repository, không chứng minh owner của hoạt động.
6. Git snapshot freeze **exact membership** và coverage receipts. Không dựng lại bằng cutoff khi đọc; ObservedAt không phải scoring timestamp.
7. Calculation đọc frozen facts, xác minh numeric actors qua project ownership history/roster rồi map actor A và B về cùng UserProfileId. Roster/history/eligible activities được frozen trong Run input JSON/hash.
8. Dedup và overlap áp dụng theo logical activity, không theo số accounts. Category normalization cộng về UserProfileId; chỉ có một result/member.
9. GitShare và PeerShare chuẩn hóa riêng. Khi hai components complete/applicable: final = 60% GitShare + 40% PeerShare. Category weights giữ Commit 35%, PR 30%, Review 20%, Issue 15%. External không có Peer giả; phần external không chia lại cho members. Largest remainder deterministic.
10. Creator duyệt/công bố rõ ràng. Release ledger append-only chọn current bằng Version lớn nhất theo Project. FE Members đọc percentages đã Published, không tự tính.

Member không có Git identity vẫn có thể tham gia Peer nếu thuộc effective roster; không tự gán Git ownership hoặc fabricated Git credit cho họ.

## 3. Source facts dễ nhầm khi bảo vệ đồ án

| Điểm | Implementation |
|---|---|
| UserProfile table | Tên bảng là Users, không phải UserProfiles |
| Project member → identity | Quan hệ nghiệp vụ thông qua ProjectId/UserProfileId, không FK tới ProjectMembers.Id |
| Official calculation | GitContributionRun giữ JSON frozen input/results; OfficialContributionRun dùng shared ID và lifecycle riêng |
| Legacy Contribution | ContributionCycle/ContributionCalculationRun/ContributionResult không bị thay bằng Git lifecycle |
| Published | API projection từ release; persisted Official State vẫn Finalized |
| SyncCompleted | Adjustment response projection; không nằm trong persisted State CHECK |
| Current publication | OfficialContributionReleases có Version lớn nhất; OfficialContributionPublications giữ receipt lần publish đầu |
| Attribution time | Calculation, không phải Git snapshot capture |
| Validator vs Reader | GitSnapshotEvidenceValidation và SnapshotEvidenceStatus là hai enum khác nhau |
| Technical validity vs scoring | Valid không tự đủ eligibility; incomplete/unsupported/corrupt không tự được điểm |
| Public results | Authenticated Student route; outsider có quyền xem public project được đọc. Không anonymous hiện tại |
| FE multiple accounts | Đã triển khai trong source: collection display, additional-link và per-account management |

## 4. Render và validation

Các tài liệu dùng CommonMark fenced code blocks với language **mermaid**. Có thể:

- Mở bằng Markdown preview có Mermaid support.
- Copy **phần bên trong fence** vào [Mermaid Live Editor](https://mermaid.live).
- Khi export, giữ nguyên Mermaid source và dùng renderer có hỗ trợ Mermaid; không cần server hoặc dữ liệu UniNet để render.

### Kết quả kiểm tra

- **22/22 khối PASS parse và render SVG** với Mermaid **11.17.2**.
- **22/22 khối PASS parse và render SVG** với Mermaid **12.3.0**.
- Render chạy trên Chromium headless, thư viện cài ngoài application repositories. SVG chỉ dùng để kiểm tra trong memory, không cần screenshots/images.
- Toàn bộ relative source/document links đã được kiểm tra tồn tại.
- Đã đối chiếu tên bảng/FK/index với EF configurations và current ModelSnapshot; enum/state projections với services; API paths với Controllers; constructor/interface dependencies với class declarations.
- Chỉ chạy kiểm tra tài liệu/Mermaid và diff whitespace; không chạy application tests, Git Sync, migrations hoặc thao tác nghiệp vụ trong task này.

Hai version render là hai lần kiểm tra cùng 22 diagrams, **không phải 44 sơ đồ khác nhau**. Kết quả không chứng minh mọi plugin Markdown cũ đều có Mermaid support.

## 5. Source entry points

- [DbContext và model composition](../../../UniNet.Infrastructure/Data/UniNetDbContext.cs)
- [Current EF ModelSnapshot](../../../UniNet.Infrastructure/Data/Migrations/UniNetDbContextModelSnapshot.cs)
- [OAuth service](../../../UniNet.Application/Services/GitHubOAuthService.cs), [identity service](../../../UniNet.Application/Services/ProjectGitIdentityService.cs)
- [Historical attribution resolver](../../../UniNet.Application/Services/GitHistoricalAttributionService.cs)
- [Processor/atomic writer](../../../UniNet.Application/Services/GitHubSyncJobProcessor.cs), [job service](../../../UniNet.Application/Services/GitSyncJobService.cs)
- [Snapshot service](../../../UniNet.Application/Services/ProjectGitEvidenceSnapshotService.cs), [snapshot reader](../../../UniNet.Application/Services/ProjectGitEvidenceSnapshotReader.cs), [historical validator](../../../UniNet.Domain/Entities/GitSnapshotEvidenceValidator.cs)
- [Calculation engine](../../../UniNet.Application/Services/GitExperimentalContributionService.cs), [official frozen revalidation](../../../UniNet.Application/Services/GitOfficialCalculation.cs)
- [Official workflow service](../../../UniNet.Application/Services/OfficialContributionService.cs), [publication versions](../../../UniNet.Application/Services/OfficialContributionVersions.cs)
- [Combined adjustment](../../../UniNet.Application/Services/GitContributionAdjustmentService.cs), [coordinator](../../../UniNet.API/Services/GitContributionAdjustmentWorker.cs)
- [Official API](../../../UniNet.API/Controllers/OfficialContributionController.cs), [minimal Published reader](../../../UniNet.Application/Services/PublishedContributionReader.cs)
- [FE Members identities/Published percent](../../../../UniNet_FE/src/components/projects/github/ProjectGitMemberRows.tsx), [account picker](../../../../UniNet_FE/src/components/projects/github/GitHubAccountPicker.tsx)
- [FE repository linking](../../../../UniNet_FE/src/components/projects/github/GitRepositoryLinkDialog.tsx)
- [FE Contribution panel](../../../../UniNet_FE/src/components/projects/contribution/ProjectContributionPanel.tsx), [combined adjustment](../../../../UniNet_FE/src/components/projects/contribution/CombinedAdjustment.tsx), [Peer evaluation](../../../../UniNet_FE/src/components/projects/contribution/PeerEvaluation.tsx)

### Migration sources đã đối chiếu, không thực thi

- [Evidence versioning](../../../UniNet.Infrastructure/Data/Migrations/20261113165539_AddGitEvidenceVersioning.cs)
- [Cross-repository integrity](../../../UniNet.Infrastructure/Data/Migrations/20261113232726_HardenGitEvidenceCrossRepositoryIntegrity.cs)
- [App authorization generation](../../../UniNet.Infrastructure/Data/Migrations/20261114070301_AddAppAuthorizationGeneration.cs)
- [Snapshot persistence/immutability](../../../UniNet.Infrastructure/Data/Migrations/20261114151603_AddProjectGitEvidenceSnapshots.cs)
- [Peer cohorts và V2 policy](../../../UniNet.Infrastructure/Data/Migrations/20261118151344_AddExperimentalPeerCohortsAndGitPolicyV2.cs)
- [Coverage receipts](../../../UniNet.Infrastructure/Data/Migrations/20261119164008_AddProjectGitSnapshotCoverageReceipts.cs)
- [Official workflow](../../../UniNet.Infrastructure/Data/Migrations/20261119190820_AddOfficialContributionV2Workflow.cs)
- [Publication versions](../../../UniNet.Infrastructure/Data/Migrations/20261123061945_AddOfficialContributionPublicationVersions.cs)
- [Combined adjustments](../../../UniNet.Infrastructure/Data/Migrations/20261123071955_AddGitContributionAdjustments.cs)

### Test source minh chứng implementation, không rerun ở task tài liệu

- [ProjectGitIdentityServiceTests](../../../UniNet.Tests/ProjectGitIdentityServiceTests.cs): nhiều accounts cùng member, PostgreSQL link/unlink/reactivate độc lập, active-owner conflict.
- [GitHistoricalAttributionTests](../../../UniNet.Tests/GitHistoricalAttributionTests.cs): verified historical attribution, ownership conflict và same-owner reactivation.
- [OfficialContributionPostgresTests](../../../UniNet.Tests/OfficialContributionPostgresTests.cs): OfficialAggregatesTwoVerifiedAccountsAcrossRepositoriesAndFreezesBothOwners.
- [ExperimentalGitScoringV1Tests](../../../UniNet.Tests/ExperimentalGitScoringV1Tests.cs): duplicate SHA và Commit/PR overlap.
- [FE browser fixture](../../../../UniNet_FE/tests/project-github-browser-check.cjs): nhiều usernames, second link, per-account unlink/reactivate, session/project switching.

## 6. Implementation limitations

- HistoricalOwnershipConflict không bị bỏ qua khi một actor đã từng có nhiều owners trước cutoff. Diagram không vẽ một transfer-by-time policy thay thế.
- Partial patch overlap và một số force-push/retrieval provenance vẫn có limitations theo V2 source. Không quảng bá “mọi Git activity đều chấm được”.
- GitSyncCheckpointStatus.Incomplete và GitSyncJobStatus.Paused có trong enum nhưng không được suy diễn thành các transitions/API chung chưa có.
- Callback allowlists, GitHub App Settings, execution flags và migration readiness phụ thuộc deployment. Sơ đồ source không xác nhận môi trường live đã sẵn sàng.
- Anonymous Published read chưa được triển khai theo project-detail authorization hiện tại.
- Giữ tên ExperimentalPeerCohort/ExperimentalGitScoringV2 vì Official workflow dùng lại các implementation đó; không giả lập class/service tên mới.
- Native device/provider consent không được kiểm chứng bằng việc render sơ đồ.

## 7. Gợi ý đưa vào báo cáo đồ án

1. **ERD A + B + C** cho chương thiết kế dữ liệu, kèm bảng partial unique/composite FK.
2. **Sequence 04 A** để giải thích hai GitHub accounts có cùng UniNet owner mà không suy diễn từ login.
3. **Sequence 05 A/B** làm luồng kiến trúc chính từ sync tới Published percentage.
4. **State 03 E** để giải thích Draft replacement không thay đổi release cũ và atomic publication.
5. **Class 06 C/D** cho phân tầng application và reuse worker. Không cần đưa toàn bộ class diagram lên một slide.

Giữ các Source References và Assumptions/Gaps trong phụ lục để phân biệt implementation với giới hạn đã biết.
