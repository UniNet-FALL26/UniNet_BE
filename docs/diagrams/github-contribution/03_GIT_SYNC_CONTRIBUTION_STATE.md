# 03 — Sync, snapshot, Peer và Official publication

Các máy trạng thái dưới độc lập. GitSyncJob dùng thuộc tính **Status**; Adjustment/Official dùng **State**; snapshot dùng boolean **Finalized**.

## A. GitSyncJobStatus

```mermaid
stateDiagram-v2
    [*] --> Pending: enqueue Initial, Manual hoặc Scheduled hợp lệ
    Pending --> Running: claim có lock, lease và scope checks
    RetryScheduled --> Running: đến NextAttemptAt, claim hợp lệ
    Running --> Running: heartbeat hoặc reclaim lease đã hết hạn
    Running --> Completed: processor xong, CompleteAsync đúng lease
    Running --> RetryScheduled: lỗi retryable, còn retry budget
    Running --> Failed: lỗi permanent hoặc hết retry budget
    Pending --> Cancelled: authorization lifecycle hoặc abandon hợp lệ
    RetryScheduled --> Cancelled: authorization lifecycle hoặc abandon
    Running --> Cancelled: lifecycle fencing, hoặc abandon khi lease hết hạn
    Paused --> Cancelled: abandon được phép
    note right of Paused
        Enum có Paused, không suy ra một
        API pause/resume job chung.
        Association.SyncPaused là field khác.
    end note
    note right of Running
        Stale lease không được persist page.
        Deadline/cancellation không ép Completed.
    end note
```

Hosted worker phân loại integrity failure thành lỗi permanent; lỗi provider/database transient theo bounded retry. Authorization generation mismatch dùng policy fetch-again hiện có. Worker dừng không đồng nghĩa job đã Completed; durable status là nguồn thật.

## B. Checkpoint và snapshot

```mermaid
stateDiagram-v2
    [*] --> Pending
    Pending --> InProgress: page đầu commit, còn pagination
    Pending --> Completed: page đầu commit, không còn pagination
    InProgress --> InProgress: page commit thành công
    InProgress --> Completed: hết pagination
    note right of InProgress
        Evidence, Observation và checkpoint
        cùng page transaction.
        Rollback giữ checkpoint đã commit trước đó.
    end note
```

GitSyncCheckpointStatus còn khai báo **Incomplete**, nhưng processor hiện không gán nó. Không vẽ một transition retrieval-limit chưa được triển khai. Page đầu có thể đi thẳng từ Pending tới Completed; lỗi page rollback không tạo checkpoint tiến thêm.

```mermaid
stateDiagram-v2
    state "Finalized = false" as Capturing
    state "Finalized = true" as Frozen
    [*] --> Capturing: header và exact membership trong transaction
    Capturing --> Frozen: insert entries/receipts rồi finalize
    Capturing --> [*]: lỗi, rollback toàn bộ capture
    note right of Frozen
        Header, entries và receipts bất biến.
        Read bằng persisted SnapshotId.
        Late commit không thêm membership.
    end note
```

Snapshot diagram diễn tả transaction construction, không tạo enum “Capturing/Frozen” trong database. Capture độc lập dùng Repeatable Read; capture trong adjustment có thể tham gia Serializable transaction sẵn có.

## C. ExperimentalPeerCohortStatus dùng bởi Official V2

```mermaid
stateDiagram-v2
    [*] --> Open: roster nhiều người hợp lệ
    [*] --> ReadyToClose: roster chỉ có Creator
    Open --> Collecting: một phần submissions
    Open --> ReadyToClose: submissions đã đủ
    Collecting --> Collecting: submit/edit, chưa đủ
    Collecting --> ReadyToClose: đủ N nhân N-trừ-1
    ReadyToClose --> ReadyToClose: edit với revision hợp lệ
    ReadyToClose --> Closed: close có quyền và completeness checks
    Closed --> Closed: close replay trả cùng snapshot
    note right of Closed
        Một immutable Peer Snapshot/cohort.
        Round mới là cohort mới.
        Không reopen hoặc sửa ratings đã đóng.
    end note
```

Official wrapper yêu cầu Creator cho quản lý cohort. Service Peer dùng lại có leader/Creator guard; không đồng nhất điều đó với việc mọi Leader được quản lý Official workflow.

## D. Persisted GitContributionAdjustment.State

```mermaid
stateDiagram-v2
    [*] --> Syncing: StartAsync, jobs Manual được pin
    Syncing --> GitCaptured: CaptureAsync, mọi receipt hợp lệ
    GitCaptured --> PeerOpen: OpenPeerAsync, Git Ready
    PeerOpen --> DraftCreated: CreateRunAsync, Peer Snapshot đã đóng
    DraftCreated --> Published: StartAsync lần sau nhận biết release cũ
    Syncing --> Failed: AbandonAsync, lease guard
    GitCaptured --> Failed: AbandonAsync trước khi có Peer/Run
    note right of Syncing
        GET có thể suy ra SyncCompleted hoặc Failed.
        SyncCompleted không được lưu vào State.
    end note
    note right of DraftCreated
        GET suy ra Published nếu đã có release.
        Publication không cần sửa adjustment ngay.
    end note
```

Abandon không được phép sau khi có PeerCohortId/RunId. Response Failed do job/deadline không tự chứng minh persisted State đã đổi thành Failed. Không có auto-publish sau sync, capture hoặc close Peer.

## E. OfficialContributionRun.State và release ledger

```mermaid
stateDiagram-v2
    [*] --> Draft: CreateAsync, Git và Peer Ready
    Draft --> Review: submit
    Review --> Approved: approve
    Review --> Rejected: reject có feedback
    Rejected --> Review: submit lại
    Approved --> Finalized: finalize, validate frozen inputs
    note right of Finalized
        Persisted enum-string dừng ở Finalized.
        Published là API projection khi có release.
    end note
```

```mermaid
stateDiagram-v2
    state "Release vN đang current" as CurrentN
    state "vN vẫn current, Draft mới tồn tại" as WithDraft
    state "Release vN+1 đang current" as CurrentNext
    CurrentN --> WithDraft: Creator chuẩn bị adjustment hoặc round mới
    WithDraft --> WithDraft: sync, Peer, preview hoặc validation failure
    WithDraft --> CurrentNext: Creator ApproveAndPublishAsync, transaction commit
    note right of CurrentNext
        Append release có Version tăng và PreviousRunId.
        Release vN giữ nguyên trong history.
        Current chọn MAX Version theo Project.
    end note
```

Release diagram mô tả read-model selection, không phải enum table. Atomic approval chạy các state transitions hợp lệ tới Finalized rồi append release trong **một Serializable transaction**. Revision, expected current PublishedRunId và frozen input validation phải đúng; lỗi rollback tất cả. Các API submit/approve/finalize/publish riêng vẫn tồn tại.

## Source References

- [GitSyncJobStatus](../../../UniNet.Domain/Enums/GitSyncJobStatus.cs), [GitSyncCheckpointStatus](../../../UniNet.Domain/Enums/GitSyncCheckpointStatus.cs)
- [GitSyncJobService: claim, CompleteAsync, retry/failure](../../../UniNet.Application/Services/GitSyncJobService.cs)
- [GitSyncWorker: scoped execution, heartbeat, error classification](../../../UniNet.API/Services/GitSyncWorker.cs)
- [GitHubSyncJobProcessor: page transaction/checkpoint](../../../UniNet.Application/Services/GitHubSyncJobProcessor.cs)
- [Snapshot CaptureAsync](../../../UniNet.Application/Services/ProjectGitEvidenceSnapshotService.cs)
- [Peer enum/entities](../../../UniNet.Domain/Entities/ExperimentalPeerCohort.cs), [OpenAsync/SubmitAsync/CloseAsync](../../../UniNet.Application/Services/ExperimentalPeerCohortService.cs)
- [Peer PostgreSQL completeness/immutability triggers](../../../UniNet.Infrastructure/Data/Migrations/20261118151344_AddExperimentalPeerCohortsAndGitPolicyV2.cs)
- [Adjustment StartAsync, Describe, CaptureAsync, AbandonAsync](../../../UniNet.Application/Services/GitContributionAdjustmentService.cs)
- [Persisted Adjustment constraints](../../../UniNet.Infrastructure/Data/GitContributionAdjustmentConfiguration.cs)
- [Official NextState, Map](../../../UniNet.Application/Services/OfficialContributionService.cs)
- [ApproveAndPublishAsync, PublishRelease, CurrentRelease](../../../UniNet.Application/Services/OfficialContributionVersions.cs)
- [Official persisted State constraints](../../../UniNet.Infrastructure/Data/OfficialContributionConfiguration.cs)

## Important Business Rules / Assumptions / Gaps

- Completed job không tự chứng minh evidence Complete hoặc scoring Ready. Technical validation, retrieval coverage, attribution và scoring eligibility là các lớp khác nhau.
- Giữ naming ExperimentalPeer/ExperimentalGitScoringV2 vì đó là tên implementation đang được Official wrapper dùng, không đổi tên thành engine giả định.
- GitContributionRun.Status là lifecycle calculation/experimental riêng; không thay bằng OfficialContributionRun.State. Publication được kiểm chứng bằng release ledger.
- Không vẽ đường resume arbitrary từ Paused/Failed vì source không cung cấp một transition API chung như vậy.
