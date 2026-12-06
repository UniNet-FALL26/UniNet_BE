# 06 — Domain, services, interfaces và DTOs

Tên class là tên C# thực tế. Class Domain không kế thừa service. Các association ghi FK là quan hệ persistence, **không khẳng định có navigation property**.

## A. Domain associations và frozen facts

```mermaid
classDiagram
    class Account {
        +Guid Id
        +UserProfile Profile
    }
    class UserProfile {
        +Guid Id
        +Guid AccountId
        +Account Account
    }
    class ProjectMember {
        +Guid ProjectId
        +Guid UserId
    }
    class GitHubOAuthConnection {
        +Guid Id
        +Guid AccountId
        +string ProviderAccountId
    }
    class ProjectGitMemberIdentity {
        +Guid ProjectId
        +Guid UserProfileId
        +long ExternalAccountId
        +Guid VerifiedByConnectionId
    }
    class ProjectGitMemberIdentityHistory {
        +Guid IdentityId
        +Guid UserProfileId
        +long ExternalAccountId
        +DateTimeOffset OccurredAt
    }
    class ProjectGitRepository {
        +Guid ProjectId
        +Guid GitHubRepositoryId
    }
    class GitEvidenceVersion {
        +Guid Id
        +string FrozenFactsJson
        +string ContentHash
    }
    class ProjectEvidenceObservation {
        +Guid ProjectGitRepositoryId
        +Guid GitSyncJobId
        +Guid GitEvidenceVersionId
    }
    class ProjectGitEvidenceSnapshot {
        +Guid Id
        +Guid ProjectId
        +bool Finalized
    }
    class ProjectGitEvidenceSnapshotEntry {
        +Guid SnapshotId
        +Guid ProjectEvidenceObservationId
    }
    class GitContributionRun {
        +Guid GitEvidenceSnapshotId
        +Guid PeerSnapshotId
        +string InputSnapshotJson
        +string ResultsJson
    }
    class OfficialContributionRun {
        +Guid Id
        +string State
        +string ResultHash
    }
    class OfficialContributionRelease {
        +Guid RunId
        +int Version
        +Guid PreviousRunId
    }
    class GitFrozenFacts {
        <<record>>
        +int SchemaVersion
        +string Category
        +string ExternalObjectId
    }
    class GitFrozenActor {
        <<record>>
        +string Role
        +string ProviderAccountId
    }
    Account "1" -- "0..1" UserProfile : navigation
    Account "1" -- "0..*" GitHubOAuthConnection : FK
    UserProfile "1" -- "0..*" ProjectMember : FK
    UserProfile "1" -- "0..*" ProjectGitMemberIdentity : FK owner
    GitHubOAuthConnection "0..1" -- "0..*" ProjectGitMemberIdentity : FK verifier
    ProjectGitMemberIdentity "1" -- "0..*" ProjectGitMemberIdentityHistory : FK
    ProjectGitRepository "1" -- "0..*" ProjectEvidenceObservation : FK
    GitEvidenceVersion "1" -- "0..*" ProjectEvidenceObservation : FK
    ProjectGitEvidenceSnapshot "1" -- "0..*" ProjectGitEvidenceSnapshotEntry : FK
    ProjectEvidenceObservation "1" -- "0..*" ProjectGitEvidenceSnapshotEntry : composite FK
    ProjectGitEvidenceSnapshot "1" -- "0..*" GitContributionRun : composite FK
    GitContributionRun "1" -- "0..1" OfficialContributionRun : shared ID FK
    OfficialContributionRun "1" -- "0..1" OfficialContributionRelease : FK
    GitFrozenFacts "1" *-- "0..*" GitFrozenActor : owned record values
    GitEvidenceVersion ..> GitFrozenFacts : serialized JSON contract
```

Nullable Guid properties trong nguồn được rút gọn thành Guid trong box; multiplicity 0..1/optional fields trong ERD mới là thông tin cardinality. Composition chỉ dùng cho actor record values trong frozen facts, không dùng để suy ra cascade delete ở database.

## B. OAuth và identity boundaries

```mermaid
classDiagram
    class IGitHubOAuthService {
        <<interface>>
        +StartAsync()
        +ProcessCallbackAsync()
        +CompleteAsync()
        +GetConnectionsAsync()
    }
    class IProjectGitIdentityService {
        <<interface>>
        +LinkAsync()
        +UnlinkAsync()
        +ReactivateAsync()
        +GetAsync()
    }
    class IGitHubProviderClient {
        <<interface>>
        +GetAuthenticatedUserAsync()
        +GetSyncPageAsync()
    }
    class IGitHubTokenProtector {
        <<interface>>
        +Protect()
        +Unprotect()
    }
    class GitHubOAuthService {
        +StartAsync()
        +CompleteAsync()
    }
    class ProjectGitIdentityService {
        +LinkAsync()
        +UnlinkAsync()
        +ReactivateAsync()
    }
    class GitHubCredentialService {
        +GetValidAccessTokenAsync()
    }
    class GitHubOAuthController
    class ProjectGitController
    class UniNetDbContext
    class GitHubOAuthConnectionResponse
    class ProjectGitMemberIdentityResponse
    IGitHubOAuthService <|.. GitHubOAuthService
    IProjectGitIdentityService <|.. ProjectGitIdentityService
    GitHubOAuthController --> IGitHubOAuthService : constructor
    ProjectGitController --> IProjectGitIdentityService : constructor
    GitHubOAuthService --> IGitHubProviderClient : constructor
    GitHubOAuthService --> IGitHubTokenProtector : constructor
    GitHubOAuthService --> UniNetDbContext : constructor
    ProjectGitIdentityService --> GitHubCredentialService : constructor
    ProjectGitIdentityService --> IGitHubProviderClient : constructor
    ProjectGitIdentityService --> UniNetDbContext : constructor
    GitHubOAuthService ..> GitHubOAuthConnectionResponse : returns
    ProjectGitIdentityService ..> ProjectGitMemberIdentityResponse : returns
```

ProjectGitController còn inject manager/repository/sync/activity interfaces; sơ đồ này chỉ lấy dependency phục vụ Identity. OAuth options và token protector là Backend boundary, không truyền credentials tới DTO FE.

## C. Snapshot, attribution, calculation và publication

```mermaid
classDiagram
    class IGitContributionSnapshotAccess {
        <<interface>>
        +CaptureAsync()
        +ReadAsync()
    }
    class ProjectGitContributionSnapshotAccess
    class ProjectGitEvidenceSnapshotService {
        +CaptureAsync()
    }
    class ProjectGitEvidenceSnapshotReader {
        +ReadAsync()
    }
    class GitSnapshotEvidenceValidator {
        <<static>>
        +Validate()
    }
    class GitHistoricalAttributionService {
        <<static>>
        +Resolve()
        +ResolveCommit()
    }
    class GitExperimentalContributionService {
        +CreateRunAsync()
        ~CreateOfficialAsync()
        ~ValidateOfficialAsync()
    }
    class ExperimentalGitScoringV2 {
        <<static>>
        +Filter()
        +ApplyCommitTimeline()
    }
    class ExperimentalGitScoringV1 {
        <<static>>
        +Calculate()
        +CalculateGit()
    }
    class GitPeerNormalization {
        <<static>>
        +Calculate()
    }
    class ExperimentalPeerCohortService {
        +OpenAsync()
        +SubmitAsync()
        +CloseAsync()
    }
    class OfficialContributionService {
        +CreateAsync()
        +ApproveAndPublishAsync()
        +VersionsAsync()
    }
    class GitContributionAdjustmentService {
        +StartAsync()
        +CaptureAsync()
        +OpenPeerAsync()
        +CreateRunAsync()
    }
    class OfficialContributionController
    class PublishedContributionController
    class PublishedContributionReader {
        +ReadAsync()
    }
    class OfficialRunResponse
    class PublishedContributionResponse
    class ProjectGitEvidenceSnapshotRead
    IGitContributionSnapshotAccess <|.. ProjectGitContributionSnapshotAccess
    ProjectGitContributionSnapshotAccess --> ProjectGitEvidenceSnapshotService : constructor
    ProjectGitContributionSnapshotAccess --> ProjectGitEvidenceSnapshotReader : constructor
    GitExperimentalContributionService --> IGitContributionSnapshotAccess : constructor
    GitExperimentalContributionService ..> GitHistoricalAttributionService : static resolve
    GitExperimentalContributionService ..> ExperimentalGitScoringV2 : V2 policy filter
    GitExperimentalContributionService ..> ExperimentalGitScoringV1 : shared arithmetic
    GitExperimentalContributionService ..> GitPeerNormalization : final allocation
    ProjectGitEvidenceSnapshotReader ..> GitSnapshotEvidenceValidator : static validation
    ProjectGitEvidenceSnapshotReader ..> ProjectGitEvidenceSnapshotRead : returns
    OfficialContributionService --> GitExperimentalContributionService : constructor
    OfficialContributionService --> ProjectGitEvidenceSnapshotService : constructor
    OfficialContributionService --> ProjectGitEvidenceSnapshotReader : constructor
    OfficialContributionService --> ExperimentalPeerCohortService : constructor
    GitContributionAdjustmentService --> OfficialContributionService : constructor
    OfficialContributionController --> OfficialContributionService : constructor
    OfficialContributionController --> GitContributionAdjustmentService : constructor
    PublishedContributionController --> PublishedContributionReader : constructor
    PublishedContributionReader ..> GitExperimentalContributionService : static result hash verification
    OfficialContributionService ..> OfficialRunResponse : returns
    PublishedContributionReader ..> PublishedContributionResponse : returns minimal DTO
```

UniNetDbContext được inject vào capture, reader, engine, Peer, Official, adjustment và PublishedReader; TimeProvider được inject vào engine/Peer. Không vẽ lặp các cạnh đó để giảm giao cắt. Static policy dependencies không phải constructor injection. OfficialService dùng concrete internal engine, không giả định một interface Official service không có trong source.

## D. Worker reuse, không tạo engine thứ hai

```mermaid
classDiagram
    class BackgroundService
    class GitContributionAdjustmentWorker {
        +RunPinnedAsync()
    }
    class GitSyncWorker
    class IGitSyncJobService {
        <<interface>>
    }
    class GitSyncJobService
    class IGitSyncJobProcessor {
        <<interface>>
        +ProcessAsync()
    }
    class GitHubSyncJobProcessor {
        +ProcessAsync()
    }
    class IGitHubProviderClient {
        <<interface>>
    }
    class IServiceScopeFactory {
        <<interface>>
    }
    BackgroundService <|-- GitContributionAdjustmentWorker
    BackgroundService <|-- GitSyncWorker
    IGitSyncJobService <|.. GitSyncJobService
    IGitSyncJobProcessor <|.. GitHubSyncJobProcessor
    GitContributionAdjustmentWorker --> IServiceScopeFactory : constructor
    GitSyncWorker --> IServiceScopeFactory : constructor
    GitContributionAdjustmentWorker ..> GitSyncWorker : constructs pinned consumer
    GitSyncWorker ..> IGitSyncJobService : resolves scoped service
    GitSyncWorker ..> IGitSyncJobProcessor : resolves scoped processor
    GitHubSyncJobProcessor --> IGitHubProviderClient : constructor
```

## Source References

- [Domain identity](../../../UniNet.Domain/Entities/ProjectGitMemberIdentity.cs), [history](../../../UniNet.Domain/Entities/ProjectGitMemberIdentityHistory.cs), [OAuth connection](../../../UniNet.Domain/Entities/GitHubOAuthConnection.cs)
- [EvidenceVersion](../../../UniNet.Domain/Entities/GitEvidenceVersion.cs), [frozen value records](../../../UniNet.Domain/Entities/GitFrozenFacts.cs), [snapshots](../../../UniNet.Domain/Entities/ProjectGitEvidenceSnapshot.cs)
- [Official entities](../../../UniNet.Domain/Entities/OfficialContribution.cs), [calculation entity](../../../UniNet.Domain/Entities/GitContributionRun.cs)
- [OAuth constructor/interfaces](../../../UniNet.Application/Services/GitHubOAuthService.cs), [Identity constructor/interface](../../../UniNet.Application/Services/ProjectGitIdentityService.cs)
- [Provider interface](../../../UniNet.Application/Interfaces/IGitHubProviderClient.cs)
- [Snapshot access interface/adapter and engine constructor](../../../UniNet.Application/Services/GitExperimentalContributionService.cs)
- [Snapshot reader/read records](../../../UniNet.Application/Services/ProjectGitEvidenceSnapshotReader.cs), [validator](../../../UniNet.Domain/Entities/GitSnapshotEvidenceValidator.cs)
- [Historical attribution](../../../UniNet.Application/Services/GitHistoricalAttributionService.cs), [Official engine partial class](../../../UniNet.Application/Services/GitOfficialCalculation.cs)
- [Official constructor](../../../UniNet.Application/Services/OfficialContributionService.cs), [publication partial class](../../../UniNet.Application/Services/OfficialContributionVersions.cs)
- [Adjustment constructor](../../../UniNet.Application/Services/GitContributionAdjustmentService.cs), [Peer constructor](../../../UniNet.Application/Services/ExperimentalPeerCohortService.cs)
- [Official Controller](../../../UniNet.API/Controllers/OfficialContributionController.cs), [Published Controller](../../../UniNet.API/Controllers/PublishedContributionController.cs), [Published reader](../../../UniNet.Application/Services/PublishedContributionReader.cs)
- [Identity DTOs](../../../UniNet.Application/DTOs/ProjectGitIdentityContracts.cs), [Official DTOs](../../../UniNet.Application/DTOs/OfficialContributionContracts.cs), [Published DTOs](../../../UniNet.Application/DTOs/PublishedContributionContracts.cs)
- [GitSyncWorker](../../../UniNet.API/Services/GitSyncWorker.cs), [adjustment worker](../../../UniNet.API/Services/GitContributionAdjustmentWorker.cs), [processor constructor](../../../UniNet.Application/Services/GitHubSyncJobProcessor.cs)

## Important Business Rules / Assumptions / Gaps

- Arrows: solid triangle = C# inheritance; dashed triangle = interface realization; solid arrow = selected constructor association; dotted arrow = call/value dependency. Domain FK associations do not imply C# inheritance/navigation.
- SnapshotEvidenceStatus is a reader classification; GitSnapshotEvidenceValidation is a different validator result enum with Valid, UnsupportedContract, UnsupportedHashAlgorithm, InvalidFacts, IdentityMismatch, HashMismatch.
- C# records/JSON inputs are not additional database entities. FE components are React functions, not C# classes; their participation is described in the sequence diagrams.
- Chỉ vẽ những methods quan trọng, không sao chép mọi overload/option/logger dependency. Chữ ký async được rút gọn bằng tên method, không khẳng định return type giả định.
