# 01 — ERD GitHub Identity và Official Contribution

Dùng tên bảng EF thực tế. Ba khối là ba phần của cùng schema. Chỉ liệt kê khóa và cột quan trọng; FK nhiều cột và partial unique index được giải thích bên dưới.

## A. Account, membership, identity và repository

```mermaid
erDiagram
    Accounts ||--o| Users : profile
    Accounts ||--o{ GitHubOAuthConnections : verifies
    Users ||--o{ Projects : creates
    Projects ||--o{ ProjectMembers : contains
    Users ||--o{ ProjectMembers : participates
    Projects ||--o{ ProjectGitMemberIdentities : scopes
    Users ||--o{ ProjectGitMemberIdentities : owns
    GitHubOAuthConnections o|--o{ ProjectGitMemberIdentities : verifies_identity
    ProjectGitMemberIdentities ||--o{ ProjectGitMemberIdentityHistory : records
    Projects ||--o{ ProjectGitMemberIdentityHistory : scopes_history
    Users ||--o{ ProjectGitMemberIdentityHistory : historical_owner
    Projects ||--o{ ProjectGitRepositories : links
    GitHubRepositories ||--o{ ProjectGitRepositories : associated
    GitHubOAuthConnections o|--o{ ProjectGitRepositories : oauth_source
    GitHubAppInstallations ||--o{ GitHubAppRepositoryGrants : grants
    GitHubAppRepositoryGrants o|--o{ ProjectGitRepositories : app_source
    Accounts {
        uuid Id PK
    }
    Users {
        uuid Id PK
        uuid AccountId FK,UK
    }
    Projects {
        uuid Id PK
        uuid CreatorId FK
        short Status
        short Visibility
    }
    ProjectMembers {
        uuid Id PK
        uuid ProjectId FK
        uuid UserId FK
        short Status
        timestamp JoinedAt
        timestamp LeftAt
    }
    GitHubOAuthConnections {
        uuid Id PK
        uuid AccountId FK
        string ProviderAccountId
        string Login
        short Status
    }
    ProjectGitMemberIdentities {
        uuid Id PK
        uuid ProjectId FK
        uuid UserProfileId FK
        uuid VerifiedByConnectionId FK
        long ExternalAccountId
        short Status
        timestamp LinkedAt
        timestamp UnlinkedAt
    }
    ProjectGitMemberIdentityHistory {
        uuid Id PK
        uuid IdentityId FK
        uuid ProjectId FK
        uuid UserProfileId FK
        uuid VerifiedByConnectionId FK
        uuid PerformedByProfileId FK
        long ExternalAccountId
        short Action
        short NewStatus
        timestamp OccurredAt
    }
    GitHubRepositories {
        uuid Id PK
        long ProviderRepositoryId UK
        string FullName
        boolean IsPrivate
    }
    ProjectGitRepositories {
        uuid Id PK
        uuid ProjectId FK
        uuid GitHubRepositoryId FK
        uuid OAuthConnectionId FK
        uuid GitHubAppRepositoryGrantId FK
        short CredentialSource
        short AccessStatus
        boolean SyncPaused
        timestamp UnlinkedAt
    }
    GitHubAppInstallations {
        uuid Id PK
        long ProviderInstallationId UK
        short Status
        long AuthorizationGeneration
    }
    GitHubAppRepositoryGrants {
        uuid Id PK
        uuid InstallationId FK
        long ProviderRepositoryId
        timestamp RevokedAt
        long AuthorizationGeneration
    }
```

Không có FK Identity → ProjectMembers.Id hoặc Identity → repository. Identity gắn ProjectId + UserProfileId + numeric actor; Creator có thể là participant mà không cần membership row riêng. Grant.ProviderRepositoryId là GitHub numeric ID, **không phải** FK tới GitHubRepositories.Id.

## B. Sync, evidence và frozen membership

```mermaid
erDiagram
    ProjectGitRepositories ||--o{ GitSyncJobs : schedules
    GitSyncJobs ||--o{ GitSyncCheckpoints : progresses
    GitHubRepositories ||--o{ GitHubProviderObjects : contains
    GitHubProviderObjects ||--o{ GitEvidenceVersions : versions
    ProjectGitRepositories ||--o{ ProjectEvidenceObservations : observes
    GitSyncJobs ||--o{ ProjectEvidenceObservations : retrieves
    GitEvidenceVersions ||--o{ ProjectEvidenceObservations : referenced
    Projects ||--o{ ProjectGitEvidenceSnapshots : captures
    ProjectGitEvidenceSnapshots ||--o{ ProjectGitEvidenceSnapshotEntries : freezes
    ProjectEvidenceObservations ||--o{ ProjectGitEvidenceSnapshotEntries : selected
    ProjectGitRepositories ||--o{ ProjectGitEvidenceSnapshotEntries : scoped_entry
    ProjectGitEvidenceSnapshots ||--o{ ProjectGitEvidenceSnapshotCoverage : receipts
    ProjectGitRepositories ||--o{ ProjectGitEvidenceSnapshotCoverage : scoped_receipt
    GitSyncJobs ||--o{ ProjectGitEvidenceSnapshotCoverage : completed_job
    GitSyncCheckpoints ||--o{ ProjectGitEvidenceSnapshotCoverage : completed_scope
    GitSyncJobs {
        uuid Id PK
        uuid ProjectGitRepositoryId FK
        uuid GitHubRepositoryId FK
        short SyncType
        short Status
        uuid LeaseId
        timestamp LeaseExpiresAt
        int RetryCount
    }
    GitSyncCheckpoints {
        uuid Id PK
        uuid SyncJobId FK
        string Category
        string ScopeKey
        short Status
        long ItemsProcessed
    }
    GitHubProviderObjects {
        uuid Id PK
        uuid GitHubRepositoryId FK
        string Category
        string ExternalObjectId
    }
    GitEvidenceVersions {
        uuid Id PK
        uuid GitHubProviderObjectId FK
        uuid GitHubRepositoryId FK
        int EvidenceSchemaVersion
        int CanonicalizationVersion
        string HashAlgorithm
        string ContentHash
        jsonb FrozenFactsJson
        string EvidenceStatus
    }
    ProjectEvidenceObservations {
        uuid Id PK
        uuid ProjectGitRepositoryId FK
        uuid GitSyncJobId FK
        uuid GitEvidenceVersionId FK
        uuid GitHubRepositoryId FK
        string Category
        string ScopeKey
        timestamp ObservedAt
        string RetrievalCompleteness
    }
    ProjectGitEvidenceSnapshots {
        uuid Id PK
        uuid ProjectId FK
        timestamp ObservationCutoff
        int CapturePolicyVersion
        boolean Finalized
    }
    ProjectGitEvidenceSnapshotEntries {
        uuid SnapshotId PK,FK
        uuid ProjectEvidenceObservationId PK,FK
        uuid GitEvidenceVersionId FK
        uuid ProjectId FK
        uuid ProjectGitRepositoryId FK
    }
    ProjectGitEvidenceSnapshotCoverage {
        uuid SnapshotId PK,FK
        uuid GitSyncCheckpointId PK,FK
        uuid ProjectId FK
        uuid ProjectGitRepositoryId FK
        uuid GitSyncJobId FK
        string Category
        string ScopeKey
        long ItemsProcessed
    }
```

Version.GitHubRepositoryId tham gia FK nhiều cột tới provider object; không vẽ một standalone FK không tồn tại. Entry tham chiếu version qua composite FK tới Observation, không có FK độc lập Entry → Version.

## C. Peer, calculation, Official lifecycle và adjustment

```mermaid
erDiagram
    Projects ||--o| ProjectContributionWorkflows : chooses
    ProjectContributionWorkflows ||--o{ OfficialContributionRuns : governs
    Projects ||--o{ ExperimentalPeerCohorts : opens
    ExperimentalPeerCohorts ||--o{ ExperimentalPeerSubmissions : collects
    Users ||--o{ ExperimentalPeerSubmissions : evaluator
    Users ||--o{ ExperimentalPeerSubmissions : evaluatee
    ExperimentalPeerSubmissions ||--o{ ExperimentalPeerRevisions : history
    ExperimentalPeerCohorts ||--o| ExperimentalPeerSnapshots : closes
    ProjectGitEvidenceSnapshots ||--o{ GitContributionRuns : input
    ExperimentalPeerSnapshots o|--o{ GitContributionRuns : peer_input
    GitContributionRuns ||--o| OfficialContributionRuns : lifecycle
    OfficialContributionRuns ||--o{ OfficialContributionAudits : audits
    OfficialContributionRuns ||--o| OfficialContributionPublications : first_receipt
    OfficialContributionRuns ||--o| OfficialContributionReleases : publishes
    OfficialContributionRuns o|--o{ OfficialContributionReleases : previous_run
    Projects ||--o{ GitContributionAdjustments : adjusts
    GitContributionAdjustments ||--o{ GitContributionAdjustmentRepositories : plans
    GitSyncJobs ||--o| GitContributionAdjustmentRepositories : pinned_job
    ProjectGitEvidenceSnapshots o|--o{ GitContributionAdjustments : captured
    ExperimentalPeerCohorts o|--o{ GitContributionAdjustments : new_round
    OfficialContributionRuns o|--o{ GitContributionAdjustments : draft
    ProjectContributionWorkflows {
        uuid ProjectId PK,FK
        string Mode
    }
    ExperimentalPeerCohorts {
        uuid Id PK
        uuid ProjectId FK
        jsonb RosterJson
        string RosterHash
        short Status
    }
    ExperimentalPeerSubmissions {
        uuid Id PK
        uuid CohortId FK
        uuid EvaluatorId FK
        uuid EvaluateeId FK
        int Score
        int Revision
    }
    ExperimentalPeerRevisions {
        uuid Id PK
        uuid SubmissionId FK
        int Revision
    }
    ExperimentalPeerSnapshots {
        uuid Id PK
        uuid ProjectId FK
        uuid CohortId FK,UK
        jsonb InputJson
        string InputHash
        jsonb ScoresJson
    }
    GitContributionRuns {
        uuid Id PK
        uuid ProjectId FK
        uuid GitEvidenceSnapshotId FK
        uuid PeerSnapshotId FK
        string ScoringPolicyVersion
        string InputHash
        jsonb InputSnapshotJson
        jsonb ResultsJson
        jsonb NormalizedResultsJson
        short Status
    }
    OfficialContributionRuns {
        uuid Id PK,FK
        uuid ProjectId FK
        uuid RequestId
        string State
        int Revision
        string ResultHash
    }
    OfficialContributionAudits {
        uuid Id PK
        uuid RunId FK
        int Revision
        string Action
    }
    OfficialContributionPublications {
        uuid ProjectId PK,FK
        uuid RunId FK,UK
        uuid PublishedById FK
        timestamp PublishedAt
    }
    OfficialContributionReleases {
        uuid RunId PK,FK
        uuid ProjectId FK
        int Version
        uuid PreviousRunId FK
        uuid PublishedById FK
        timestamp PublishedAt
    }
    GitContributionAdjustments {
        uuid Id PK
        uuid ProjectId FK
        uuid GitSnapshotId FK
        uuid PeerCohortId FK
        uuid RunId FK
        uuid BasePublishedRunId
        string State
    }
    GitContributionAdjustmentRepositories {
        uuid AdjustmentId PK,FK
        uuid AssociationId PK,FK
        uuid ProjectId FK
        uuid RepositoryId FK
        uuid JobId FK,UK
    }
```

OfficialContributionRuns.Id đồng thời là ID calculation trong GitContributionRuns qua FK (Id, ProjectId). Không có bảng per-member Official V2 result riêng: roster/results frozen trong JSON calculation. ContributionResults và ContributionCalculationRuns thuộc **legacy V1**, không phải nơi ghi Git Official V2. BasePublishedRunId là audit value, không được cấu hình FK.

## Important Business Rules

| Constraint | Ý nghĩa |
|---|---|
| OAuth unique (AccountId, ProviderAccountId), filter Status=0 | N GitHub accounts/UniNet account; không phải global actor ownership |
| Identity unique (ProjectId, Provider, ExternalAccountId), filter Status=0 | Tối đa một active owner/actor/project; member có N actors |
| Identity index (ProjectId, UserProfileId, Status) không unique | Không giới hạn một identity/member |
| Membership unique (ProjectId, UserId) | Không biến Identity thành quan hệ 1:1 |
| Association unique (ProjectId, GitHubRepositoryId), filter UnlinkedAt IS NULL | Một active link/pair; repository có thể thuộc nhiều projects |
| EP-06 unique (association, job, category, scope, version) | Không chứa page/cursor |
| Observation composite FKs | Job, version, association phải cùng repository |
| Entry composite FKs | Snapshot/project, observation/version/association và association/project phải khớp |
| Coverage composite FKs + triggers | Receipt từ completed checkpoint/job, không phải activity giả |
| Peer unique (CohortId, EvaluatorId, EvaluateeId) | Score 1–5, không self-review, edits có revision history |
| Release unique (ProjectId, Version) | Append-only ledger; current là version lớn nhất |
| Adjustment partial unique ProjectId khi chưa Published/Failed | Một adjustment chưa kết thúc/project |

FK provenance, history, snapshots, Peer và Official trong các configurations được dẫn dùng Restrict. Ngoại lệ: Account → Users Cascade; Project → ProjectMembers Cascade; Project → ProjectContributionWorkflow Cascade. Trigger bất biến vẫn có thể chặn thao tác dù FK cho phép cascade. Các audit-user FK phụ không vẽ hết để giảm giao cắt.

## Source References

- [UniNetDbContext: Accounts, Users, Projects, ProjectMembers, legacy Contribution](../../../UniNet.Infrastructure/Data/UniNetDbContext.cs)
- [OAuth/repository mapping](../../../UniNet.Infrastructure/Data/GitHubIntegrationConfiguration.cs)
- [Identity/history constraints](../../../UniNet.Infrastructure/Data/ProjectGitMemberIdentityConfiguration.cs)
- [App installation/grant mapping](../../../UniNet.Infrastructure/Data/GitHubAppInstallationConfiguration.cs)
- [Sync mapping](../../../UniNet.Infrastructure/Data/GitSyncConfiguration.cs)
- [Evidence composite FKs/EP-06](../../../UniNet.Infrastructure/Data/GitEvidenceConfiguration.cs)
- [Snapshot entry/coverage FKs](../../../UniNet.Infrastructure/Data/ProjectGitEvidenceSnapshotConfiguration.cs)
- [Peer mapping](../../../UniNet.Infrastructure/Data/ExperimentalPeerConfiguration.cs)
- [Calculation mapping](../../../UniNet.Infrastructure/Data/GitContributionConfiguration.cs)
- [Official mapping](../../../UniNet.Infrastructure/Data/OfficialContributionConfiguration.cs)
- [Adjustment mapping](../../../UniNet.Infrastructure/Data/GitContributionAdjustmentConfiguration.cs)
- [Current EF model snapshot](../../../UniNet.Infrastructure/Data/Migrations/UniNetDbContextModelSnapshot.cs)

## Assumptions / Gaps

- Không có entity GitHubAccount hay FK từ frozen actor JSON tới OAuth connection. Attribution resolve numeric ID qua project history.
- Mermaid không thể biểu diễn đầy đủ partial indexes, JSON roster membership hoặc triggers; bảng rules bổ sung các giới hạn đó.
- Không suy ra schema live đã migrate từ schema source; task này không kết nối database.
