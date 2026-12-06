# 02 — OAuth connection và Project Git Identity

OAuth flow, OAuth connection và Project identity là ba state machines độc lập. Xác minh một account không tự liên kết identity vào mọi Project; unlink identity không đồng nghĩa disconnect OAuth.

## A. OAuth authorization flow

```mermaid
stateDiagram-v2
    [*] --> AwaitingCallback: StartAsync, user đã đăng nhập
    AwaitingCallback --> Processing: callback state hợp lệ, chưa dùng
    AwaitingCallback --> Expired: quá hạn
    Processing --> Denied: GitHub trả provider error
    Processing --> Failed: thiếu code hoặc provider thất bại
    Processing --> AwaitingCompletion: ExchangeCodeAsync và GetAuthenticatedUserAsync
    AwaitingCompletion --> Completed: CompleteAsync đúng AccountId và actor
    AwaitingCompletion --> Expired: completion quá hạn
    note right of AwaitingCompletion
        FE nhận githubFlowId và githubStatus.
        Chưa phải Project Identity.
    end note
    note right of Completed
        Upsert OAuth connection theo
        AccountId và ProviderAccountId.
    end note
```

Invalid state, callback replay, sai UniNet account hoặc actor mismatch là **guard failures**, không phải enum mới. Diagram chỉ vẽ các chuyển trạng thái có trong service; không giả định mọi enum có thể chuyển tới mọi enum khác.

## B. OAuth connection

```mermaid
stateDiagram-v2
    [*] --> Active: OAuth CompleteAsync thành công
    Active --> ReauthorizationRequired: credential invalid hoặc không refresh được
    ReauthorizationRequired --> Active: OAuth hoàn tất lại đúng account
    Active --> Active: token refresh hợp lệ
    Active --> Revoked: DisconnectAsync của chủ connection
    ReauthorizationRequired --> Revoked: DisconnectAsync
    Revoked --> Active: OAuth xác minh lại, upsert cùng pair
    note right of Revoked
        Không tự xóa project identity/history.
        Credential dùng để sync vẫn phải revalidate.
    end note
```

Đây là GitHubOAuthConnectionStatus, không phải trạng thái GitHub App installation/grant. Routine App installation token rotation không phải chuyển quyền sở hữu identity.

## C. Project Git Identity

```mermaid
stateDiagram-v2
    [*] --> Active: LinkAsync, verified connection của chính mình
    Active --> Active: link cùng actor/owner, idempotent
    Active --> Inactive: UnlinkAsync của owner hoặc membership lifecycle
    Inactive --> Inactive: unlink lặp
    Inactive --> Active: ReactivateAsync hoặc LinkAsync đúng numeric actor
    note left of Active
        Project Creator hoặc effective member
        chỉ liên kết cho chính mình.
        Một member được có N Active identities.
    end note
    note right of Inactive
        Không xóa ownership history.
        Reactivate phải xác minh account và
        không có active owner khác trong Project.
    end note
```

| Guard failure | Kết quả |
|---|---|
| OAuth connection thuộc UniNet account khác | Reject; không tạo identity |
| Numeric actor do GitHub trả khác connection đã lưu | GIT_OAUTH_ACCOUNT_MISMATCH |
| Actor đang Active dưới member khác cùng Project | GIT_IDENTITY_OWNERSHIP_CONFLICT |
| Người gọi unlink không phải owner | GIT_IDENTITY_NOT_OWNER |
| Serialization/concurrency conflict | Reject/reload; không chuyển owner ngầm |

## D. Hai identities độc lập của cùng Student

Đây là ví dụ composition trạng thái của **hai record**, không phải một enum MemberIdentity mới.

```mermaid
stateDiagram-v2
    state "Student A trong cùng Project" as Member {
        state "Identity actor A" as IdentityA {
            [*] --> ActiveA
            state "Active" as ActiveA
            state "Inactive" as InactiveA
            ActiveA --> InactiveA: unlink account A
            InactiveA --> ActiveA: reverify và reactivate A
        }
        --
        state "Identity actor B" as IdentityB {
            [*] --> ActiveB
            state "Active" as ActiveB
            ActiveB --> ActiveB: không thay đổi khi A unlink
        }
    }
```

## Important Business Rules

- Unique active-owner index theo ProjectId + Provider + ExternalAccountId, không theo member. Cùng actor được dùng trong các Projects khác nhau theo policy hiện tại.
- Link history ghi actor, owner, verified connection, action và OccurredAt; không backdate OAuth hoặc LinkedAt.
- Historical resolver dùng verified history trước hoặc bằng snapshot cutoff, latest active state và frozen roster. Policy cho phép activity trước LinkedAt khi actor có owner xác minh duy nhất.
- Nếu một actor có nhiều UniNet owners trong history được chọn, trả HistoricalOwnershipConflict. Không tự phân chia ownership theo khoảng ngày để bỏ conflict.
- Unlink ở hiện tại không viết lại Run cũ đã freeze ownership history. Calculation mới có thể không attribute actor không còn active tại cutoff mới.
- FE hiện đã render mọi active identity và có thêm-account/per-account unlink. Giữ helper cũ cho compatibility; không còn dùng một identity đại diện trong Members UI.

## Source References

- [OAuth flow enum](../../../UniNet.Domain/Enums/GitHubOAuthFlowStatus.cs)
- [Connection enum](../../../UniNet.Domain/Enums/GitHubOAuthConnectionStatus.cs)
- [Identity enum](../../../UniNet.Domain/Enums/ProjectGitMemberIdentityStatus.cs)
- [GitHubOAuthService: StartAsync, ProcessCallbackAsync, CompleteAsync, DisconnectAsync](../../../UniNet.Application/Services/GitHubOAuthService.cs)
- [GitHubCredentialService: refresh/reauthorization](../../../UniNet.Application/Services/GitHubCredentialService.cs)
- [ProjectGitIdentityService: LinkAsync, UnlinkAsync, ReactivateAsync, VerifyConnectionAsync](../../../UniNet.Application/Services/ProjectGitIdentityService.cs)
- [ProjectMemberService: membership lifecycle](../../../UniNet.Application/Services/ProjectMemberService.cs)
- [GitHistoricalAttributionService.Resolve](../../../UniNet.Application/Services/GitHistoricalAttributionService.cs)
- [Identity EF constraints](../../../UniNet.Infrastructure/Data/ProjectGitMemberIdentityConfiguration.cs)
- [FE Members UI](../../../../UniNet_FE/src/components/projects/github/ProjectGitMemberRows.tsx)
- [FE collection/numeric actor helpers](../../../../UniNet_FE/src/utils/project-github.ts)

## Assumptions / Gaps

- GitHub numeric actor là dữ liệu trong verified connection/history và frozen facts, không có entity account ownership toàn UniNet.
- Sơ đồ không khẳng định provider OAuth callback live đã được cấu hình đúng. Source hỗ trợ flow; task không thực hiện consent.
- Không có Project Identity status “Pending”, “Failed” hoặc “Conflict”; đó là lỗi/thao tác bị từ chối, không phải record state.
