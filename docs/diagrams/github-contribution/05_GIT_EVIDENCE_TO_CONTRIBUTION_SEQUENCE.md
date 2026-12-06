# 05 — Evidence hai repositories tới một Official Contribution

Chia thành ingestion/capture và calculation/publication. Historical Attribution xảy ra tại **calculation**: Git snapshot freeze evidence membership/coverage; Run freeze roster, identity history và scoring inputs.

## A. Combined Adjustment, scoped sync và capture

```mermaid
sequenceDiagram
    actor Creator
    participant FE as CombinedAdjustment
    participant API as OfficialContributionController
    participant Adjust as GitContributionAdjustmentService
    participant Jobs as GitSyncJobService
    participant Coordinator as GitContributionAdjustmentWorker
    participant Worker as GitSyncWorker
    participant Processor as GitHubSyncJobProcessor
    participant GH as GitHub API
    participant Official as OfficialContributionService
    participant Snapshot as ProjectGitEvidenceSnapshotService
    participant DB as PostgreSQL

    Note over Creator,DB: Preconditions: Project Completed, OfficialV2, hai associations đã linked/authorized.<br/>Student A có identities actor A và B verified trong Project.<br/>Sync credentials là quyền repository, không phải bằng chứng owner activity.
    Creator->>FE: Bắt đầu điều chỉnh Git và Peer
    FE->>API: POST /api/projects/{projectId}/contribution/v2/adjustments, requestId
    API->>Adjust: StartAsync
    Adjust->>DB: Serializable, lock Project, Creator, mode, scope, overlap checks
    loop Mỗi currently linked association hợp lệ
        Adjust->>Jobs: RequestManualSyncAsync với scoped options
        Jobs->>DB: Tạo Manual job, không dùng job của Project khác
        Adjust->>DB: Lưu AdjustmentRepository với association và JobId
    end
    Adjust->>DB: COMMIT plan và jobs
    Adjust-->>FE: Durable adjustment và pinned jobs
    loop Coordinator chọn từng approved job trong deadline
        Coordinator->>Worker: RunPinnedAsync với ProjectId, AssociationId, JobId
        Worker->>Jobs: Claim đúng Manual JobId
        Jobs->>DB: Atomic claim, authorization checks, lease
        Worker->>Processor: ProcessAsync(claimedJob)
        loop Mỗi category, scope và page
            Processor->>DB: Load authorization snapshot/generation trước fetch
            Processor->>GH: Repository-scoped access check và GetSyncPageAsync
            GH-->>Processor: Fetched facts, pagination, rate-limit data
            Processor->>DB: BEGIN Serializable, lease và authorization row locks
            Processor->>DB: Revalidate state, grant/installation generations, credential identity
            alt Lease/auth/integrity thay đổi
                Processor->>DB: ROLLBACK page, checkpoint không advance
                Processor-->>Worker: Safe classified failure
                Worker->>Jobs: FailAsync theo retryability và bounded budget
            else Page hợp lệ
                Processor->>Processor: GitEvidenceFactsExtractor và canonical validation
                Processor->>DB: PersistItemAsync, reuse hoặc insert immutable EvidenceVersion
                Processor->>DB: EP-06 Observation và checkpoint cùng transaction
                Processor->>DB: COMMIT page
            end
        end
        opt Processor hoàn tất hợp lệ
            Worker->>Jobs: CompleteAsync đúng current lease
            Jobs->>DB: Durable Completed
        end
    end
    FE->>API: GET /api/projects/{projectId}/contribution/v2/adjustments/{id}
    API->>Adjust: ReadAsync, Describe
    Adjust-->>FE: SyncCompleted chỉ khi mọi job và checkpoint proof đạt
    Creator->>FE: Chốt Git snapshot
    FE->>API: POST /api/projects/{projectId}/contribution/v2/adjustments/{id}/git-snapshot
    API->>Adjust: CaptureAsync
    Adjust->>DB: Serializable, Fresh checks, lock association/repository/grant/installation
    Adjust->>Official: CaptureAsync(project, cutoff)
    Official->>Snapshot: CaptureAsync
    Snapshot->>DB: Select project observations qua association/job/version
    Snapshot->>DB: Header, exact entries, completed checkpoint receipts, Finalized=true
    Adjust->>DB: GitSnapshotId, GitCaptured, COMMIT
    Adjust-->>FE: Persisted snapshot ID
```

Snapshot capture độc lập dùng Repeatable Read; trong adjustment nó dùng Serializable transaction có sẵn. Selection bao gồm retained historical associations của Project để audit, không chỉ observations của hai jobs mới. Fresh/readiness checks chống mix một attempt đã đổi scope; calculation vẫn phải kiểm tra eligibility.

Network fetch ngoài page transaction. Heartbeat chạy qua worker; generation fencing và checkpoint không bị thay bởi coordinator. Coordinator không scheduled-poll mọi repository, không tự capture hoặc publish.

## B. Peer round, attribution, scoring và publication

```mermaid
sequenceDiagram
    actor Creator
    actor Members
    participant FE as UniNet FE
    participant API as OfficialContributionController
    participant Adjust as GitContributionAdjustmentService
    participant Official as OfficialContributionService
    participant Peer as ExperimentalPeerCohortService
    participant Engine as GitExperimentalContributionService
    participant Reader as ProjectGitEvidenceSnapshotReader
    participant Validator as GitSnapshotEvidenceValidator
    participant Attribution as GitHistoricalAttributionService
    participant Scoring as ExperimentalGitScoringV1
    participant Normalization as GitPeerNormalization
    participant PublicAPI as PublishedContributionController
    participant PublicReader as PublishedContributionReader
    participant DB as PostgreSQL

    Creator->>API: POST /api/projects/{projectId}/contribution/v2/adjustments/{id}/peer-round
    API->>Adjust: OpenPeerAsync
    Adjust->>Official: ReadinessAsync và OpenPeerAsync
    Official->>Peer: OpenAsync với toàn bộ effective roster, gồm Creator
    Peer->>DB: Freeze cohort roster/hash
    loop Mỗi authenticated participant đánh giá người khác
        Members->>FE: Rating 1–5, comment tùy chọn
        FE->>API: PUT /api/projects/{projectId}/contribution/v2/peer-cohorts/{cohortId}/evaluations/{evaluateeId}
        API->>Official: SubmitPeerAsync
        Official->>Peer: SubmitAsync với evaluator từ JWT
        Peer->>DB: Không self-review, unique pair, revision và audit
    end
    Creator->>API: POST /api/projects/{projectId}/contribution/v2/peer-cohorts/{cohortId}/close
    API->>Official: ClosePeerAsync
    Official->>Peer: CloseAsync sau completeness guards
    Peer->>DB: Immutable Peer Snapshot, cohort Closed
    Creator->>API: POST /api/projects/{projectId}/contribution/v2/adjustments/{id}/run
    API->>Adjust: CreateRunAsync
    Adjust->>Official: CreateAsync, bind GitSnapshotId và closed PeerSnapshotId
    Official->>Engine: CreateOfficialAsync
    Engine->>Reader: ReadAsync, persisted membership, project/private authorization
    Reader->>Validator: Validate từng selected historical version
    Validator-->>Reader: GitSnapshotEvidenceValidation và reason
    Reader-->>Engine: SnapshotEvidenceStatus Valid, Incomplete, Unsupported hoặc Corrupt
    Engine->>DB: Read roster và verified project history tới Git cutoff
    Engine->>Engine: SelectLatestEvidence và ExperimentalGitScoringV2.Filter
    loop Mỗi activity đủ frozen facts
        Engine->>Attribution: Resolve(project, actorId, activityAt, cutoff, roster, history)
        Attribution-->>Engine: actor A hoặc B về cùng Student UserProfileId, hoặc reason
    end
    Engine->>Engine: V2 timeline, PR relationships và eligibility checks
    Engine->>Scoring: Calculate, dùng shared category/dedup arithmetic
    Scoring-->>Engine: Member category weights, verified external denominator, exclusions
    Engine->>Normalization: Calculate GitShare, PeerShare và largest remainder
    alt Corrupt, unsupported hoặc required evidence/attribution không đủ
        Engine-->>Official: NotReady hoặc classified error
        Official-->>FE: Không tạo official score giả
    else Git và Peer Ready theo policy
        Engine->>DB: GitContributionRun với frozen input JSON/hash/results
        Official->>DB: OfficialContributionRun Draft cùng calculation ID
        Adjust->>DB: Bind RunId và DraftCreated
        Official-->>FE: Preview, một result mỗi roster member
    end
    Creator->>FE: Xem kết quả và xác nhận Duyệt và công bố
    FE->>API: POST /api/projects/{projectId}/contribution/v2/runs/{runId}/approve-and-publish
    API->>Official: ApproveAndPublishAsync
    Official->>DB: BEGIN Serializable, project lock, revision và expected current release
    Official->>Engine: ValidateOfficialAsync từ frozen inputs
    Official->>DB: Review, Approved, Finalized và audit rows
    Official->>DB: Append Release vN+1, PreviousRunId, giữ release cũ
    Official->>DB: COMMIT atomic publication
    Note over Official,DB: Validation/revision conflict rollback tất cả.<br/>Published vN vẫn current cho tới commit thành công.
    Members->>FE: Mở tab Thành viên
    FE->>PublicAPI: GET /api/projects/{projectId}/contribution/v2/results/public
    PublicAPI->>PublicReader: ReadAsync(projectId, accountId)
    PublicReader->>DB: Check project visibility, current release MAX Version, frozen normalized roster
    PublicReader-->>FE: Chỉ member IDs, final percentages, version và PublishedAt
    FE-->>Members: Published Contribution Percent, không tự tính điểm
```

## Source References

- [Official Controller: adjustment, Peer, capture, Run, approval routes](../../../UniNet.API/Controllers/OfficialContributionController.cs)
- [Adjustment StartAsync, Fresh, CaptureAsync, OpenPeerAsync, CreateRunAsync](../../../UniNet.Application/Services/GitContributionAdjustmentService.cs)
- [AdjustmentWorker.RunPinnedAsync](../../../UniNet.API/Services/GitContributionAdjustmentWorker.cs)
- [GitSyncWorker và heartbeat/error handling](../../../UniNet.API/Services/GitSyncWorker.cs)
- [GitSyncJobService: Manual enqueue, claim, retry, completion](../../../UniNet.Application/Services/GitSyncJobService.cs)
- [GitHubSyncJobProcessor.ProcessAsync/PersistItemAsync](../../../UniNet.Application/Services/GitHubSyncJobProcessor.cs)
- [Snapshot capture](../../../UniNet.Application/Services/ProjectGitEvidenceSnapshotService.cs), [Reader](../../../UniNet.Application/Services/ProjectGitEvidenceSnapshotReader.cs), [Validator](../../../UniNet.Domain/Entities/GitSnapshotEvidenceValidator.cs)
- [Peer service](../../../UniNet.Application/Services/ExperimentalPeerCohortService.cs)
- [Official service và guards](../../../UniNet.Application/Services/OfficialContributionService.cs)
- [Calculation BuildActivities và frozen history](../../../UniNet.Application/Services/GitExperimentalContributionService.cs)
- [Official frozen-input revalidation](../../../UniNet.Application/Services/GitOfficialCalculation.cs)
- [Attribution.Resolve](../../../UniNet.Application/Services/GitHistoricalAttributionService.cs)
- [V2 filtering](../../../UniNet.Application/Services/ExperimentalGitScoringV2.cs), [shared scoring/dedup](../../../UniNet.Application/Services/ExperimentalGitScoringV1.cs), [normalization](../../../UniNet.Application/Services/GitPeerNormalization.cs)
- [Atomic publication/version ledger](../../../UniNet.Application/Services/OfficialContributionVersions.cs)
- [Public results Controller](../../../UniNet.API/Controllers/PublishedContributionController.cs), [PublishedContributionReader](../../../UniNet.Application/Services/PublishedContributionReader.cs)
- [FE CombinedAdjustment](../../../../UniNet_FE/src/components/projects/contribution/CombinedAdjustment.tsx), [PeerEvaluation](../../../../UniNet_FE/src/components/projects/contribution/PeerEvaluation.tsx), [service routes](../../../../UniNet_FE/src/services/contribution.service.ts)

## Important Business Rules

- Commit SHA dedup toàn project; PR/Review/Issue theo category + repository + object identity. Commit đã được đại diện trong merged PR không được cộng lại. Conflicting duplicate attribution fail closed.
- Category weights: Commit 35%, PR 30%, Review 20%, Issue 15%. Final dùng GitShare 60% + PeerShare 40% khi hai components applicable/complete; normalization riêng và deterministic largest remainder.
- Verified external có Git mass trong denominator, không có Peer giả và không phân bổ phần external lại cho members. NotReady/InsufficientData không xuất final percentages.
- Giữ các limitations partial patch overlap/force-push/coverage thực tế; không suy ra Complete từ job Completed.
- Raw mutable provider payload không phải nguồn dựng historical calculation. Evidence schema/hash/canonical facts và frozen membership được kiểm chứng.
- Public results route hiện **yêu cầu authenticated Student**. Public-project outsider có thể đọc; anonymous không được phép. Private/restricted theo project access, không công khai ratings/comments/evidence.

## Assumptions / Gaps

- Hai repositories là ví dụ scope; source hỗ trợ N associations. Không có API chính thức chỉ riêng diagram để map account → repository.
- Shared arithmetic class vẫn tên ExperimentalGitScoringV1 dù Official chạy V2 filter/policy; không có service giả định OfficialGitScoringV2.Calculate.
- Sơ đồ bỏ qua các HTTP polling reads lặp và DTO forwarding để dễ đọc; không bỏ checkpoint/auth checks khỏi execution.
- Task tài liệu không sync/capture/close Peer/create Run/publish hoặc xác minh deployment live.
