# 04 — Sequence liên kết nhiều GitHub accounts

FE hiện tại đã hỗ trợ collection identities, thêm account khi đã có account khác và unlink riêng. Hai lần OAuth là hai phiên xác minh độc lập của cùng UniNet account; không lấy login để suy ra ownership.

## A. Xác minh và liên kết Account A, rồi Account B

```mermaid
sequenceDiagram
    actor Student
    participant FE as UniNet FE
    participant API as GitHubOAuthController
    participant OAuth as GitHubOAuthService
    participant GH as GitHub OAuth API
    participant IdentityAPI as ProjectGitController
    participant Identity as ProjectGitIdentityService
    participant DB as PostgreSQL

    loop Account A rồi Account B
        Student->>FE: Liên kết tài khoản GitHub khác
        FE->>API: GET /api/github/connections
        API->>OAuth: GetConnectionsAsync(accountId)
        OAuth->>DB: Connections của UniNet account đang đăng nhập
        DB-->>FE: Danh sách không chứa tokens
        alt Account chưa OAuth verified
            Student->>FE: Chọn xác minh GitHub account
            FE->>API: POST /api/github/oauth/start, returnTarget
            API->>OAuth: StartAsync(accountId, request)
            OAuth->>DB: Lưu flow account-bound, state hash, expiry
            OAuth-->>FE: flowId, authorizationUrl, expiresAt
            FE->>GH: Điều hướng authorizationUrl
            Student->>GH: Đăng nhập đúng account và consent
            GH->>API: GET /api/github/oauth/callback, code và state
            API->>OAuth: ProcessCallbackAsync(code, state, error)
            OAuth->>DB: Kiểm tra state, expiry, concurrency, Processing
            alt GitHub từ chối hoặc code/provider lỗi
                OAuth->>DB: Denied hoặc Failed
                OAuth-->>FE: Redirect configured return target với status lỗi
            else Provider thành công
                OAuth->>GH: ExchangeCodeAsync và GetAuthenticatedUserAsync
                GH-->>OAuth: Numeric actor ID và credentials cho Backend
                OAuth->>DB: Pending credentials được bảo vệ, AwaitingCompletion
                OAuth-->>FE: Redirect /github/callback với githubFlowId, githubStatus
                FE->>API: POST /api/github/oauth/complete, flowId
                API->>OAuth: CompleteAsync(accountId, request)
                OAuth->>GH: Xác nhận authenticated actor của flow
                OAuth->>DB: Upsert connection theo AccountId và ProviderAccountId
                Note over OAuth,DB: Complete chỉ nhận đúng UniNet account, flow và actor.<br/>Sai binding/replay/expired thì reject, không tạo identity.
                OAuth-->>FE: Verified connection DTO
            end
        end
        Student->>FE: Chọn account đã verified để liên kết vào Project
        FE->>IdentityAPI: POST /api/projects/{projectId}/git/identities, connectionId
        IdentityAPI->>Identity: LinkAsync(accountId, projectId, request)
        Identity->>DB: Kiểm tra effective project participant và connection owner
        Identity->>GH: GetAuthenticatedUserAsync bằng credential phía Backend
        GH-->>Identity: Numeric actor phải khớp connection
        Identity->>DB: BEGIN Serializable, recheck membership và active actor owner
        alt Actor có active owner khác trong Project
            Identity-->>FE: 409 GIT_IDENTITY_OWNERSHIP_CONFLICT
        else Cùng actor đã Active của chính mình
            Identity->>DB: Idempotent, cập nhật username/history nếu đổi
            Identity-->>FE: Identity hiện có
        else Chưa có active owner
            Identity->>DB: Tạo identity hoặc restore own inactive identity, append history
            Note over Identity,DB: Unique active (ProjectId, Provider, ExternalAccountId).<br/>Không unique theo UserProfileId, Account A không bị thay thế.
            Identity->>DB: COMMIT
            Identity-->>FE: Identity DTO, status Active
        end
        FE->>IdentityAPI: GET /api/projects/{projectId}/git/identities, phân trang
        IdentityAPI->>Identity: GetAsync, project read authorization
        Identity-->>FE: Toàn bộ identities được phép xem
        FE-->>Student: Mọi active usernames, sắp xếp ổn định
    end
```

Các response đi qua Controller ở chiều về được rút gọn để dễ đọc. API luôn gắn AccountId từ JWT; body link không nhận một owner UserProfileId tùy ý. Guard failure trước transaction không có write; lỗi trong transaction không commit identity/history.

## B. Unlink và reactivate riêng một account

```mermaid
sequenceDiagram
    actor Student
    participant FE as ProjectGitMemberRows
    participant API as ProjectGitController
    participant Identity as ProjectGitIdentityService
    participant DB as PostgreSQL
    Student->>FE: Quản lý GitHub của tôi, chọn unlink Account A
    FE-->>Student: Xác nhận đúng username, giữ lịch sử
    Student->>FE: Xác nhận
    FE->>API: DELETE /api/projects/{projectId}/git/identities/{identityAId}
    API->>Identity: UnlinkAsync(accountId, projectId, identityAId)
    Identity->>DB: Check own identity, project và concurrency
    alt Sai owner hoặc concurrency conflict
        Identity-->>FE: Safe error, không thông báo thành công
    else Đúng owner
        Identity->>DB: A Inactive, UnlinkedAt, append history, commit
        Note over Identity,DB: Identity B vẫn Active.<br/>Không disconnect OAuth hoặc rewrite evidence/Run.
        Identity-->>FE: Updated identity DTO
        FE->>API: GET identities, refresh collection
        FE-->>Student: Account B còn hiển thị
    end
    Student->>FE: Chọn lại verified Account A
    Note over FE: Tìm inactive identity bằng project, own profile và numeric actor.<br/>Không chọn một inactive record bất kỳ.
    FE->>API: POST /api/projects/{projectId}/git/identities/{identityAId}/reactivate
    API->>Identity: ReactivateAsync với connectionId của A
    Identity->>DB: Revalidate own record và active-owner conflict
    Note over Identity: OAuth credential được xác minh lại qua provider như flow A.
    alt Verification hoặc ownership không hợp lệ
        Identity-->>FE: Reject, B không thay đổi
    else Hợp lệ
        Identity->>DB: A Active và history mới, commit
        Identity-->>FE: Cùng identity ID được restore
        FE-->>Student: A và B cùng Active
    end
```

## Source References

- [GitHubOAuthController: routes, callback AllowAnonymous và protected completion](../../../UniNet.API/Controllers/GitHubOAuthController.cs)
- [GitHubOAuthService: flow binding và upsert](../../../UniNet.Application/Services/GitHubOAuthService.cs)
- [ProjectGitController: identities/list/link/unlink/reactivate](../../../UniNet.API/Controllers/ProjectGitController.cs)
- [ProjectGitIdentityService: verification, ownership, transaction/history](../../../UniNet.Application/Services/ProjectGitIdentityService.cs)
- [Identity partial unique index](../../../UniNet.Infrastructure/Data/ProjectGitMemberIdentityConfiguration.cs)
- [GitHubAccountPicker](../../../../UniNet_FE/src/components/projects/github/GitHubAccountPicker.tsx)
- [ProjectGitMemberRows](../../../../UniNet_FE/src/components/projects/github/ProjectGitMemberRows.tsx)
- [FE OAuth metadata và return handling](../../../../UniNet_FE/src/utils/github-oauth.ts)
- [FE callback route](../../../../UniNet_FE/src/app/github/callback.tsx)
- [FE API contracts](../../../../UniNet_FE/src/services/project-github.service.ts)

## Important Business Rules

- OAuth chứng minh quyền kiểm soát numeric account, không tự cho quyền repository GitHub App.
- Repository link dùng App authorization/installation/grant flow riêng. Không cần gắn Identity A cố định vào Repo A.
- Chỉ chính Student quản lý identity của mình. Project Creator/Leader không được link thay người khác.
- FE lỗi/timeout không giả lập success; focus/foreground revalidation có giới hạn và loại response cũ theo scope.
- Link/unlink không tính lại Published score. Muốn cập nhật điểm phải dùng adjustment với snapshot/Run mới.

## Assumptions / Gaps

- Tên Student/Account A/Account B là ví dụ nghiệp vụ, không phải enum hoặc entity mới.
- Redirect đích phụ thuộc allowlist cấu hình đã đăng ký. Không giả định GitHub App return target giống OAuth return target; App callback không có completion POST giống OAuth.
- Không có live OAuth/identity mutation trong task tài liệu này. Source/test fixture hỗ trợ flow; không chứng minh GitHub Settings của một deployment cụ thể.
