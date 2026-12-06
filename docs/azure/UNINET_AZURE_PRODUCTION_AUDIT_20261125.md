# UniNet Azure production — Phase A/B/C audit và kế hoạch

Ngày kiểm tra: **2026-11-25**. Đây là audit/preparation; **chưa rollout**. Không thay đổi Azure resources, secrets, Neon, GitHub Settings, image đang chạy hoặc runtime local E2E. Không migrate, login production bằng account thử nghiệm E2E, sync, capture, calculate hoặc publish.

## 1. Kết quả thực tế

| Hạng mục | Bằng chứng |
|---|---|
| Azure CLI | 2.93.0, đã đăng nhập user identity, subscription Azure for Students Enabled |
| Resource group | rg-uninet-student, southeastasia |
| Container Apps Environment | uninet-env đã tồn tại; successful read cho ProvisioningState Succeeded |
| App | uninet-backend-api, ProvisioningState Succeeded, Running |
| Image | docker.io/trangtanduoc/uninet-api:1.0, Docker Hub credential reference tồn tại |
| Latest/healthy/current | **uninet-backend-api--0000003**, active Healthy, 1 replica |
| Revision history | ds7nadf, 0000001, 0000002 đang inactive/stopped; không xóa hoặc activate lại |
| Traffic | Single revision mode, latestRevision=true, weight 100 |
| Ingress | External HTTPS, allowInsecure=false, targetPort=10000 |
| Scale | minReplicas=1, maxReplicas=1; không đổi scale |
| Storage | App có 0 volumes/mounts; successful RG inventory chỉ thấy environment và app; successful environment-storage read thấy 0 registrations |
| Probes | Không thấy explicit custom probes trong template; không suy ra nền tảng không có default probes |
| IAM | Một successful effective permissions read cho Actions=*; không có DataActions. Đây không phải phê duyệt sử dụng write privilege |
| Existing secret references | Neon connection, JWT signing key và Docker Hub registry; giữ nguyên. Không gọi listSecrets hoặc đọc giá trị của chúng |

Baseline user nêu revision 0000001 đã lỗi thời: revision hiện tại là 0000003. Không triển khai lại từ đầu.

Azure CLI containerapp extension gặp SSL/network errors. Core Azure CLI az rest đã đọc được ARM metadata với TLS verification giữ nguyên. Các lần đọc sau còn có ConnectionResetError và optional metadata ReadGaps; script báo thiếu bằng chứng thay vì mặc định absent/healthy. Successful observations nêu trên không thay thế **fresh complete preflight trước bất kỳ write**. Snapshot audit cuối lúc 14:44 UTC còn gap ở revision-list read; app metadata vẫn chỉ latest-ready 0000003. Không coi đây là deployment preflight toàn phần PASS.

## 2. HTTP verification — chỉ GET/OPTIONS

| Check | Thực tế | Ý nghĩa |
|---|---:|---|
| GET /health | 200 | Liveness; không chứng minh database hoặc integrations |
| GET /health/github/readiness | 503 | Phù hợp App/Sync disabled; không sửa guard |
| GET /api/github/connections không JWT | 401 | Auth guard có hoạt động; chưa chứng minh login/token issuance thành công |
| GET Official workflow không JWT | 401 | Private Contribution route vẫn bảo vệ |
| GET /hubs/workspace không JWT | 401 | Hub yêu cầu authorization; chưa test authenticated WebSocket |
| OPTIONS login, Origin localhost:8081 | 204, không allow-origin/credentials | Expo Web origin này chưa được cho phép |
| OPTIONS login, Origin uninet-dashboard-nine.vercel.app | 204, không allow-origin/credentials | Domain này không được phép ở route đã thử |

Không gửi production login bằng E2E credentials. Chưa thực hiện authenticated database read, Cloudinary upload, PayOS checkout, email, GitHub consent/App API hay SignalR negotiate. Không tuyên bố các checks đó PASS.

## 3. Configuration binding — nguồn thật

- Program yêu cầu **ConnectionStrings:UniNet** và Jwt:Key tối thiểu 32 UTF-8 bytes. Không dùng ConnectionStrings:DefaultConnection hoặc DATABASE_URL như fallback.
- LocalEnvConfiguration đọc .env, bỏ quotes ngoài, last assignment wins; sau đó environment và command-line overrides ưu tiên cao hơn. UNINET_SKIP_LOCAL_ENV_FILE=true bỏ qua local file.
- Docker context không được chứa .env/key material. Đã bổ sung exclusions nested .env, PEM/PFX/P12/private-key files, Data Protection key XML/ring folders và Firebase service-account filenames. Không build/push image mới.
- .env local có duplicated BackgroundWorkers__Enabled. Không copy file hoặc lấy các flags cuối file làm policy Azure.
- Jwt:Issuer/Audience/AccessMinutes có source defaults trong appsettings.json; Azure không nhất thiết cần override. Không thay JWT key đang hoạt động vì sẽ ảnh hưởng sessions.
- Local ConnectionStrings__UniNet phân tích được, host có Neon suffix và TLS mode cấu hình rõ. **Không mở kết nối** và chưa so sánh với giá trị Azure secret; Azure database identity/migration history chưa được xác minh độc lập.
- SET cho Azure secretref chỉ xác nhận reference/metadata tồn tại. Không có chứng minh credential contents hợp lệ từ audit này.
- Image tag 1.0 không chứng minh deployed binary tương ứng working tree; phải xác minh digest/build provenance trước rollout.

## 4. Data Protection — compatibility gate

Source hiện gọi:

- AddDataProtection + SetApplicationName **UniNet.GitHubIntegration**.
- PersistKeysToFileSystem khi GitHub:KeyRingPath được cấu hình.
- ProtectKeysWithCertificate khi GitHub:KeyRingCertificatePath có giá trị.
- GitHub token purpose **UniNet.GitHubOAuth.Token.v1**.
- Previous certificates có thể được giữ qua GitHub:KeyRingPreviousCertificates indexed configuration.

Local crypto checks trong bộ nhớ:

| Check | Kết quả |
|---|---|
| PFX đọc với password từ local configuration | SET |
| Private key / RSA / thời hạn certificate | Có / RSA / còn hạn |
| PEM được cấu hình | Import hợp lệ, RSA private key tối thiểu 2048 bits |
| Key XML trong configured GitHub ring | **0** |
| Assessor key-ring override được cấu hình local | Không |

**Blocker:** PFX không phải Data Protection key ring. Không thể khẳng định giải mã các OAuth ciphertext cũ chỉ từ một certificate hợp lệ khi configured ring không có keys. Chưa đọc ciphertext inventory hoặc current Azure filesystem. Phải xác định authoritative old ring/certificates và giải mã thử được phép trước khi chuyển storage; không reset OAuth hoặc thay credentials để che lỗi.

Đã tìm thêm metadata ở Windows default DataProtection directory: có 4 key XML, nhưng chưa chứng minh thuộc UniNet hoặc ciphertext production. Không tự copy ring của ứng dụng khác vào Azure và không coi chúng là authoritative old ring.

Azure không có explicit key-ring path/volume/certificate trong app metadata. Với source hiện tại, chưa đáp ứng yêu cầu durable ring. Không coi filesystem container hoặc EmptyDir là persistent ring.

### Phương án ít thay đổi nhất — đề xuất, chưa tạo

1. Ưu tiên existing verified compatible Azure Files share; chưa thấy storage trong RG này. Nếu không có nơi phù hợp: xin phép tạo **một regional Storage Account + một classic Azure Files SMB share**, cấu hình theo workload/giá đã duyệt.
2. Mount shared durable ring tại Linux path, ví dụ /mnt/uninet/github-keyring. Giữ keys/certificates/discriminator/purpose cũ; không tự tạo empty replacement ring.
3. PEM text dùng app secret volume và GitHubApp__PrivateKeyPath, ví dụ /run/uninet-github/app.pem. Explicit PrivateKeyPem đang có sẽ được loader ưu tiên, không ghi đè.
4. PFX binary không được giả định tự decode từ một secret string. Nếu secret chứa base64 PFX, cần init/startup adapter decode vào protected EmptyDir rồi trỏ GitHub__KeyRingCertificatePath vào **binary PFX**. EmptyDir này chỉ chứa bản materialized certificate; source bền vững là secret store, không phải nơi giữ ring.
5. Password là secretref riêng. Không nhúng PEM/PFX/ring vào image. Kiểm tra secret size/platform limits trước upload.
6. Xác minh image UID thực tế, Azure Files ownership/mountOptions và quyền read/write/create ring; quyền đọc PEM/PFX. Dockerfile source dùng USER $APP_UID nhưng chưa kiểm chứng deployed UID. Không chạy main app root để bypass permissions.
7. Xác minh key decryptors cũ: Windows DPAPI-protected XML không tự chuyển thành Linux/certificate-encrypted keys bằng cách copy. Giữ old encrypted key material và certificates cho tới khi dependency ciphertext đã được giải quyết.

Azure Files là phương án env/storage tương thích PersistKeysToFileSystem. Blob alternative cần provider package và registration code mới; không chọn nếu chưa có lý do. Chi phí Storage gồm capacity/transactions/data transfer theo tier/region; không hứa miễn phí bằng Azure for Students và chưa tạo tài nguyên để “thử”.

### Source risk với Assessor

Program có một đăng ký Data Protection tiếp theo. Nếu AssessorOnboarding:KeyRingPath được set, nó gọi PersistKeysToFileSystem và SetApplicationName("UniNet") trên cùng DI provider. Điều này có thể đổi global repository/application discriminator của GitHub. Hiện field đó không được set trong local/Azure audit; chưa thay code. **Không bật/mount Assessor ring độc lập mà không giải quyết provider isolation và old ciphertext compatibility.**

PrivateKeyPath loader và certificate loading chạy khi path được cấu hình, kể cả GitHub App chưa enable. Vì vậy đặt một path Linux chưa mount/không đọc được có thể làm startup fail; không thêm placeholder paths vào healthy app.

## 5. GitHub contracts và URLs

Các route được xác minh trong Controllers:

- OAuth callback: https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/api/github/oauth/callback
- GitHub App authorization callback: https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/api/github/app/authorization/callback
- **GitHub App webhook:** https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/api/webhooks/github/app
- **Legacy OAuth webhook:** https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/api/webhooks/github

Không nhầm App webhook với legacy endpoint. Callback env variables Azure là SET và đã so sánh bằng nhau với các callback URLs nêu trên trong bộ nhớ; GitHub provider-side settings, repository/org permissions và decryption chưa được xác minh. Không bật App từ việc PEM local import được.

Giữ OAuth App và GitHub App credentials riêng. ReturnTargets là FE destinations có allowlist, không phải backend callback. Production FE origin/return routes chưa được chốt; không copy local/ngrok targets. App deployment validation yêu cầu HTTPS return targets, existing absolute ring directory và certificate hợp lệ.

Settings chỉ để người quản trị chọn **existing** app: [OAuth Apps](https://github.com/settings/developers), [GitHub Apps](https://github.com/settings/apps). Chưa xác minh app slug/provider permissions, không đoán deep link, không thay App ID hoặc provider configuration.

## 6. Workers và request-side writes

Explicit Azure values đã đọc:

    UNINET_SKIP_LOCAL_ENV_FILE=true
    BackgroundWorkers__Enabled=false
    GitHubApp__Enabled=false
    GitHubApp__ValidateDeployment=false
    GitHubSync__Enabled=false
    GitHubSync__ManualEnqueueEnabled=false
    GitHubSync__ScopedManual__Enabled=false
    AssessorOnboarding__Enabled=false
    VerificationWorker__Enabled=false

GitHubSync__AdjustmentExecutionEnabled không được set; source default false. Giữ false/default, không kích hoạt coordinator.

- BackgroundWorkers master false ngăn đăng ký business workers, cleanup, sync và adjustment worker theo RuntimeWorkerRegistration. Mặc định source của master lại là true, vì vậy phải giữ explicit false.
- AccountSessionConnections là ngoại lệ intentional: vẫn là hosted service ngoài E2E unrelated-worker isolation để giám sát quyền các SignalR sessions; source chỉ đọc account/session status và abort sockets, không tự chạy Git/Contribution.
- Tắt workers không khóa mọi HTTP mutation. Login/refresh ghi sessions; webhook endpoint hợp lệ có thể persist deliveries; snapshot/Peer/Contribution APIs vẫn cần role/project guards. Không suy ra worker-off là database read-only.
- GitHubApp off chặn App HTTP routes theo middleware; OAuth flow riêng không được coi là cùng lifecycle. Source startup không gọi automatic Database.Migrate.
- Không dùng GitHubE2E__DisableUnrelatedWorkers=true làm production safety flag vì nó chỉ có hiệu lực trong E2E branch.

## 7. Integrations khác

- Cloudinary: CloudName/ApiKey/ApiSecret local SET, Azure MISSING. Upload image/chat/portrait paths cần credentials thật; không test upload để tạo dữ liệu.
- PayOS: source ưu tiên PayOS section, fallback PAYOS_CLIENT_ID/PAYOS_API_KEY/PAYOS_CHECKSUM_KEY. Local legacy aliases SET, Azure MISSING. ReturnUrl/CancelUrl phải trỏ FE đã chốt; không tự tạo checkout.
- Gemini: ApiKey local SET, Azure MISSING. Model/PortraitModel có source defaults khác nhau theo service; không suy ra mọi AI flow hoạt động từ một model key. Không gửi production content để thử.
- Email/Assessor: SMTP hoặc Brevo theo MailProvider, templates/font/private contract storage và key ring cần khi bật. Hiện disabled, không tạo credentials hoặc gửi email.
- Jitsi: source default HTTPS public base; không chứng minh meeting flow/live access đã test. LiveKit cần URL/API key/API secret, aliases LIVEKIT_* cũng được source đọc; hiện thiếu.
- Firebase: optional push needs service-account JSON/path. Worker-off không cho phép packaging service-account JSON vào image.
- Google sign-in: AuthService đọc Google:ClientIds allowlist; đây là request-side auth feature khác với password/JWT login, hiện không được Azure/local overrides cấu hình trong inventory. Không tạo client IDs hoặc bật identity provider trong audit.
- SignalR: /hubs/workspace, /hubs/notifications, /hubs/messaging dùng JWT/session validation và query bearer handling. Chưa chứng minh authenticated cross-instance delivery; không tăng replicas hoặc thay scaling/affinity trong audit này.
- CORS: native mobile không dùng browser CORS; Expo Web cần exact origin. Source còn có default localhost/Figma origins và separate dashboard policy; runtime login preflight cho hai origins đã thử không cho phép. Cần xác nhận FE production domain trước thay security policy.
- Upload limits, project verification time-zone/scheduling, portrait local fallback, logging/AllowedHosts có source/defaults được đưa vào inventory khi truy được consumer. Legacy local image reads và in-memory portrait sessions không tự được chuyển thành shared durable storage.

## 8. SAFE đã làm / APPROVAL REQUIRED

**SAFE đã hoàn thành:** source audit, sanitized read-only ARM/HTTP probes, local memory-only crypto validation, offline script fixtures, scripts audit/verify/preview và Docker context exclusions. Không có SAFE remote config delta cần apply: các approved-off flags hiện đã off.

**Cần xử lý/phê duyệt trước remote write:**

1. Tìm ring/certificates thực sự bảo vệ OAuth hiện có; nếu không có old ciphertext dependency, phải chứng minh bằng read-only inventory trước khi quyết định ring mới.
2. Duyệt chi phí/scope một Storage Account/share hoặc chỉ định existing compatible resource. Chưa create storage.
3. Duyệt thêm secrets và PEM/PFX mounting/materialization; giữ existing Neon/JWT/registry references và old certificates.
4. Xác nhận FE production origin, OAuth/App return routes, payment return/cancel URLs. CORS change cần phê duyệt riêng.
5. Duyệt candidate revision rollout/rollback; hiện Single mode, nên không hứa canary/zero downtime. Muốn Multiple mode + zero-traffic candidate cần phê duyệt thay resource configuration.
6. Recheck fresh ARM reads không có ReadGaps, runtime UID/provenance, registry access và health. Existing current tag 1.0 không được push đè.

Sau đó mới chuẩn bị exact apply diff/script: merge env theo tên, thêm secretref mới, không xóa unrelated variables, guard expected healthy revision, smoke checks và rollback reference. Chưa tạo fake deploy command có khả năng bỏ gates.

### Phạm vi đề xuất cụ thể để duyệt, chưa apply

| Đối tượng | Đề xuất |
|---|---|
| Existing resources | Giữ rg-uninet-student, uninet-env, uninet-backend-api; không thay Neon/JWT/registry secrets |
| New Storage Account nếu không tái sử dụng được | Tên dự kiến stuninetdp395259d2, kiểm tra availability trước create; southeastasia, StorageV2 Standard_LRS |
| New classic File Share | github-keyring, SMB, HDD pay-as-you-go/Hot nếu subscription hỗ trợ; quota 1 GiB đề xuất như giới hạn, không coi quota là báo giá |
| Storage security | TLS minimum 1.2, public blob access disabled, encrypted SMB, account/network permissions được kiểm tra trước mount; không mở anonymous files |
| Environment storage registration | uninet-github-ring, chỉ ứng dụng cần thiết được read/write; account key không đưa vào output |
| Ring mount | /mnt/uninet/github-keyring; actual UID/gid/mode phải được xác minh, không mount ring rỗng thay ring cũ |
| PEM secret mới | uninet-github-app-pem → /run/uninet-github/app.pem |
| PFX secret mới | uninet-dp-pfx-b64, materialize binary vào /run/uninet-crypto/github-keyring.pfx qua init/startup adapter được duyệt |
| PFX password mới | uninet-dp-pfx-password, bind secretref; không đổi certificates đang được dùng trước khi có compatibility proof |
| Additional feature secrets | Cloudinary/PayOS/Gemini/GitHub client credentials là các nhóm duyệt riêng; không áp dụng đồng thời |
| Rollout | Baseline expected healthy revision 0000003; ưu tiên approved Multiple-mode zero-traffic candidate, hoặc explicit Single-mode replacement window |

Chưa xác minh name availability, SMB connectivity, limits/quota/tier availability và runtime mount options; đây là proposal có gates, không phải ARM deployment đã rehearsal. Chi phí phải được kiểm tra theo Southeast Asia và subscription tại thời điểm tạo; Storage Account/share không được giả định miễn phí. Không tạo tài nguyên trước approval.

## 9. Rollback và compatibility

Không sửa Neon/schema nên không có database rollback trong scope này. Old published data không bị đụng tới.

Trước rollout cần lưu non-secret baseline revision/template references/traffic, giữ old healthy revision và immutable image digest. New app-level secret names phải độc lập với old references vì sửa shared secret value có thể ảnh hưởng old revisions. Giữ old ring/certificates và deployment paths. Sau candidate fail, route/activate known-good revision theo mode đã duyệt; không delete app, không Down migrations, không restore đè database.

Thay đổi source .dockerignore chỉ ảnh hưởng build tương lai, không sửa image/revision đang chạy. Không có application/EF model change hoặc migration mới.

## 10. Verification summary

- Offline script fixtures: **6 PASS / 0 FAIL** (dotenv duplicate/quotes, Neon metadata parsing, no credential output, local-vs-Neon, Linux path and JWT-length checks).
- PowerShell AST parse: tất cả scripts mới không có parse errors; live/offline scripts được chạy trên PowerShell 7.6.10.
- GET/OPTIONS checks: kết quả thực tế ở bảng trên; readiness 503 và auth guards 401 không bị đổi thành PASS tích hợp.
- Audit/verify/preview đã chạy chỉ đọc. Native network reads có retries giới hạn; TLS không bị disable. Source snapshot chưa được chứng minh bằng deployed image digest.
- Không build/redeploy Backend trong scope Phase A–C; không chạy toàn bộ unit/E2E suite vì không sửa application logic.

## 11. Deployment status

    DEPLOYMENT_STATUS:
      API: RUNNING_HEALTH_200
      DATABASE: SECRET_REFERENCE_SET_TARGET_AND_AUTHENTICATED_READ_NOT_VERIFIED
      AUTH: UNAUTHENTICATED_GUARDS_401_SUCCESSFUL_LOGIN_NOT_RETESTED
      CORS: TESTED_ORIGINS_NOT_ALLOWED_PRODUCTION_ORIGIN_REQUIRED
      CLOUDINARY: AZURE_CONFIGURATION_MISSING
      GITHUB_OAUTH: AZURE_CREDENTIALS_KEYRING_RETURN_TARGETS_MISSING
      GITHUB_APP: DISABLED_AZURE_CRYPTO_CONFIGURATION_MISSING
      WEBHOOK: ROUTES_VERIFIED_SIGNATURE_CREDENTIALS_MISSING_DISABLED_APP
      DATA_PROTECTION: PERSISTENCE_AND_OLD_RING_COMPATIBILITY_BLOCKED
      GIT_SYNC: DISABLED
      SIGNALR: AUTH_GUARD_VERIFIED_AUTHENTICATED_WEBSOCKET_NOT_TESTED
      PAYMENTS: AZURE_CONFIGURATION_MISSING
      OTHER_INTEGRATIONS: CONDITIONAL_DISABLED_OR_UNVERIFIED
    AZURE_RESOURCES:
      Existing: rg-uninet-student / uninet-env / uninet-backend-api
      Created: NONE
      Updated: NONE
    CONFIGURATION:
      Applied: LOCAL_AUDIT_SCRIPTS_AND_DOCKER_EXCLUSIONS_ONLY
      Missing: FEATURE_CREDENTIALS_DURABLE_RING_CERT_MOUNTS_FRONTEND_ORIGIN
      Blocked: OLD_RING_COMPATIBILITY_AND_APPROVAL_GATES
    SECURITY:
      SecretsProtected: NO_SECRET_VALUES_PRINTED_OR_EXPORTED
      KeyRingPersistent: NOT_CONFIGURED_IN_AZURE_METADATA
      WorkersState: BUSINESS_WORKERS_OFF
    VERIFICATION:
      Health: HTTP_200
      Authentication: GUARD_ONLY
      DatabaseRead: NOT_PERFORMED
      RevisionHealth: OBSERVED_HEALTHY_0000003
    NEXT_ACTIONS:
      - Resolve authoritative ring and remaining read-only preflight gaps
      - Approve storage and scoped secret/mount rollout
      - Confirm production Frontend destinations
      - Prepare guarded apply plan, then separately enable only approved features

## 12. Source References

- [Program: required settings, Data Protection, CORS, JWT, hubs](../../UniNet.API/Program.cs)
- [LocalEnvConfiguration](../../UniNet.API/Services/LocalEnvConfiguration.cs), [GitHubPrivateKeyConfiguration](../../UniNet.API/Services/GitHubPrivateKeyConfiguration.cs)
- [GitHubDeploymentReadiness](../../UniNet.API/Services/GitHubDeploymentReadiness.cs), [TokenProtector purpose](../../UniNet.API/Services/GitHubTokenProtector.cs)
- [RuntimeWorkerRegistration](../../UniNet.API/Services/RuntimeWorkerRegistration.cs), [AccountSessionConnections](../../UniNet.API/Services/AccountSessionConnections.cs)
- [GitHub options](../../UniNet.Application/Services/GitHubIntegrationOptions.cs), [App options](../../UniNet.Application/Services/GitHubAppOptions.cs), [Sync options](../../UniNet.Application/Services/GitSyncOptions.cs)
- [GitHub OAuth routes](../../UniNet.API/Controllers/GitHubOAuthController.cs), [App routes](../../UniNet.API/Controllers/GitHubAppAuthorizationController.cs), [App webhook](../../UniNet.API/Controllers/GitHubAppWebhookController.cs), [legacy webhook](../../UniNet.API/Controllers/GitHubWebhookController.cs)
- [PayOS setting aliases](../../UniNet.Application/Services/PayOSPaymentProvider.cs), [payment options](../../UniNet.Application/Services/PaymentOptions.cs)
- [LiveKit](../../UniNet.Application/Services/LiveKitTokenService.cs), [Jitsi](../../UniNet.Application/Services/MeetingService.cs)
- [Assessor option/secrets](../../UniNet.Application/Services/AssessorContractContracts.cs), [SMTP](../../UniNet.API/Services/AssessorContractWorker.cs), [Brevo](../../UniNet.API/Services/AssessorBrevoSender.cs)
- [Cloudinary](../../UniNet.API/Services/CloudinaryImageStorage.cs), [FCM](../../UniNet.API/Services/FcmChatPushSender.cs)
- [Dockerfile](../../Dockerfile), [Docker context exclusions](../../.dockerignore), [example variable names](../../.env.example)
- [Read-only scripts và approval/rollback guide](../../scripts/azure/README.md)
- [Existing GitHub deployment documentation](../GITHUB_APP_DEPLOYMENT_CONFIGURATION.md)
- [Official ACA storage documentation](https://learn.microsoft.com/en-us/azure/container-apps/storage-mounts)
- [Official ACA secret volumes](https://learn.microsoft.com/en-us/azure/container-apps/manage-secrets)
- [Official ASP.NET Core Data Protection](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-8.0)
- [Official Azure Files pricing](https://azure.microsoft.com/en-us/pricing/details/storage/files/)

## 13. Configuration inventory

Local/Azure chỉ SET, MISSING, INVALID hoặc NOT_APPLICABLE, không chứa values. Các settings có source defaults vẫn có thể MISSING trong env. Inventory là các direct consumers/option bindings đã truy được cộng với keys trong local/example/Azure; không tuyên bố suy diễn được mọi dynamic configuration key.

| Environment variable | Có trong source? | Local | Azure | Required? | Action |
|---|---|---|---|---|---|
| AllowedHosts | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| ASPNETCORE_ENVIRONMENT | YES | MISSING | SET | Optional/default or runtime control | Preserve; secret contents not fetched |
| ASPNETCORE_URLS | YES | MISSING | SET | Optional/default or runtime control | Preserve; secret contents not fetched |
| AssessorOnboarding__Brevo__ApiKey | YES | MISSING | MISSING | Conditional worker/integration | Secret-store onboarding if feature approved |
| AssessorOnboarding__Brevo__From | YES | MISSING | MISSING | Conditional worker/integration | Review source default or approved feature plan |
| AssessorOnboarding__Enabled | YES | SET | SET | Conditional worker/integration | Preserve; secret contents not fetched |
| AssessorOnboarding__FontPath | YES | MISSING | MISSING | Conditional worker/integration | Review source default or approved feature plan |
| AssessorOnboarding__KeyRingPath | YES | MISSING | MISSING | Conditional worker/integration | Approval required: persistence/mount/compatibility |
| AssessorOnboarding__MailProvider | YES | MISSING | MISSING | Conditional worker/integration | Review source default or approved feature plan |
| AssessorOnboarding__PublicBaseUrl | YES | MISSING | MISSING | Conditional worker/integration | Review source default or approved feature plan |
| AssessorOnboarding__SignatureStatement | YES | MISSING | MISSING | Conditional worker/integration | Review source default or approved feature plan |
| AssessorOnboarding__Smtp__From | YES | MISSING | MISSING | Conditional worker/integration | Review source default or approved feature plan |
| AssessorOnboarding__Smtp__Host | YES | MISSING | MISSING | Conditional worker/integration | Review source default or approved feature plan |
| AssessorOnboarding__Smtp__Password | YES | MISSING | MISSING | Conditional worker/integration | Review source default or approved feature plan |
| AssessorOnboarding__Smtp__PickupDirectory | YES | MISSING | MISSING | Conditional worker/integration | Review source default or approved feature plan |
| AssessorOnboarding__Smtp__Port | YES | MISSING | MISSING | Conditional worker/integration | Review source default or approved feature plan |
| AssessorOnboarding__Smtp__Username | YES | MISSING | MISSING | Conditional worker/integration | Review source default or approved feature plan |
| AssessorOnboarding__StoragePath | YES | MISSING | MISSING | Conditional worker/integration | Review source default or approved feature plan |
| AssessorOnboarding__TemplatePath | YES | MISSING | MISSING | Conditional worker/integration | Review source default or approved feature plan |
| AssessorOnboarding__TemplateVersion | YES | MISSING | MISSING | Conditional worker/integration | Review source default or approved feature plan |
| BackgroundWorkers__Enabled | YES | SET | SET | Optional/default or runtime control | Preserve; secret contents not fetched |
| Cloudinary__ApiKey | YES | SET | MISSING | Conditional request feature | Secret-store onboarding if feature approved |
| Cloudinary__ApiSecret | YES | SET | MISSING | Conditional request feature | Secret-store onboarding if feature approved |
| Cloudinary__CloudName | YES | SET | MISSING | Conditional request feature | Secret-store onboarding if feature approved |
| ConnectionStrings__UniNet | YES | SET | SET | Startup | Preserve; secret contents not fetched |
| Cors__Origins__0 | YES | SET | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| DOTNET_ENVIRONMENT | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| Firebase__ServiceAccountJson | YES | MISSING | MISSING | Conditional request feature | Review source default or approved feature plan |
| Firebase__ServiceAccountPath | YES | MISSING | MISSING | Conditional request feature | Review source default or approved feature plan |
| Gemini__ApiKey | YES | SET | MISSING | Conditional request feature | Secret-store onboarding if feature approved |
| Gemini__Model | YES | MISSING | MISSING | Conditional request feature | Review source default or approved feature plan |
| Gemini__PortraitModel | YES | SET | MISSING | Conditional request feature | Review source default or approved feature plan |
| GitHub__ApiBaseUrl | YES | MISSING | MISSING | Conditional GitHub feature | Review source default or approved feature plan |
| GitHub__AuthorizationEndpoint | YES | MISSING | MISSING | Conditional GitHub feature | Review source default or approved feature plan |
| GitHub__CallbackUrl | YES | SET | SET | Conditional GitHub feature | Preserve; secret contents not fetched |
| GitHub__ClientId | YES | SET | MISSING | Conditional GitHub feature | Review source default or approved feature plan |
| GitHub__ClientSecret | YES | SET | MISSING | Conditional GitHub feature | Secret-store onboarding if feature approved |
| GitHub__FlowLifetimeMinutes | YES | MISSING | MISSING | Conditional GitHub feature | Review source default or approved feature plan |
| GitHub__KeyRingCertificatePassword | YES | SET | MISSING | Conditional GitHub feature | Approval required: persistence/mount/compatibility |
| GitHub__KeyRingCertificatePath | YES | SET | MISSING | Conditional GitHub feature | Approval required: persistence/mount/compatibility |
| GitHub__KeyRingPath | YES | SET | MISSING | Conditional GitHub feature | Approval required: persistence/mount/compatibility |
| GitHub__ReturnTargets__web | YES | SET | MISSING | Conditional GitHub feature | Review source default or approved feature plan |
| GitHub__Scopes__0 | YES | SET | SET | Conditional GitHub feature | Preserve; secret contents not fetched |
| GitHub__Scopes__1 | YES | SET | MISSING | Conditional GitHub feature | Review source default or approved feature plan |
| GitHub__TokenEndpoint | YES | MISSING | MISSING | Conditional GitHub feature | Review source default or approved feature plan |
| GitHubApp__AppId | YES | SET | MISSING | Conditional GitHub feature | Review source default or approved feature plan |
| GitHubApp__CallbackUrl | YES | SET | SET | Conditional GitHub feature | Preserve; secret contents not fetched |
| GitHubApp__ClientId | YES | SET | MISSING | Conditional GitHub feature | Review source default or approved feature plan |
| GitHubApp__ClientSecret | YES | SET | MISSING | Conditional GitHub feature | Secret-store onboarding if feature approved |
| GitHubApp__Enabled | YES | SET | SET | Conditional GitHub feature | Preserve; secret contents not fetched |
| GitHubApp__FlowLifetimeMinutes | YES | MISSING | MISSING | Conditional GitHub feature | Review source default or approved feature plan |
| GitHubApp__MaximumWebhookPayloadBytes | YES | MISSING | MISSING | Conditional GitHub feature | Review source default or approved feature plan |
| GitHubApp__PrivateKeyPath | YES | SET | MISSING | Conditional GitHub feature | Approval required: persistence/mount/compatibility |
| GitHubApp__PrivateKeyPem | YES | MISSING | MISSING | Conditional GitHub feature | Approval required: persistence/mount/compatibility |
| GitHubApp__QueueHealth__CriticalMinutes | YES | MISSING | MISSING | Conditional GitHub feature | Review source default or approved feature plan |
| GitHubApp__QueueHealth__WarningMinutes | YES | MISSING | MISSING | Conditional GitHub feature | Review source default or approved feature plan |
| GitHubApp__ReturnTargets__web | YES | SET | MISSING | Conditional GitHub feature | Review source default or approved feature plan |
| GitHubApp__ValidateDeployment | YES | SET | SET | Conditional GitHub feature | Preserve; secret contents not fetched |
| GitHubApp__WebhookSecret | YES | SET | MISSING | Conditional GitHub feature | Secret-store onboarding if feature approved |
| GitHubE2E__DisableUnrelatedWorkers | YES | MISSING | MISSING | Optional/default or runtime control | E2E only; do not deploy |
| GitHubSync__AdjustmentExecutionEnabled | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| GitHubSync__BatchSize | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| GitHubSync__DefaultIntervalHours | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| GitHubSync__Enabled | YES | SET | SET | Optional/default or runtime control | Preserve; secret contents not fetched |
| GitHubSync__JobLeaseDurationSeconds | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| GitHubSync__ManualEnqueueEnabled | YES | SET | SET | Optional/default or runtime control | Preserve; secret contents not fetched |
| GitHubSync__MaxRetryAttempts | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| GitHubSync__PollSeconds | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| GitHubSync__ReconciliationBatchSize | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| GitHubSync__ReconciliationIntervalMinutes | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| GitHubSync__ReconciliationPollSeconds | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| GitHubSync__ReconciliationTimeoutSeconds | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| GitHubSync__RetryBaseDelaySeconds | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| GitHubSync__ScopedManual__AssociationId | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| GitHubSync__ScopedManual__Enabled | YES | SET | SET | Optional/default or runtime control | Preserve; secret contents not fetched |
| GitHubSync__ScopedManual__ExecutionTimeoutSeconds | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| GitHubSync__ScopedManual__JobId | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| GitHubSync__ScopedManual__ProjectId | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| GitHubSync__WebhookLeaseSeconds | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| GitHubSync__WebhookMaxAttempts | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| GitHubSync__WorkerConcurrency | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| GitHubWebhook__MaximumPayloadBytes | YES | MISSING | MISSING | Conditional GitHub feature | Review source default or approved feature plan |
| GitHubWebhook__Secret | YES | MISSING | MISSING | Conditional GitHub feature | Review source default or approved feature plan |
| Google__ClientIds__0 | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| Jitsi__BaseUrl | YES | MISSING | MISSING | Conditional request feature | Review source default or approved feature plan |
| Jwt__AccessMinutes | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| Jwt__Audience | YES | MISSING | MISSING | Auth; source default exists | Review source default or approved feature plan |
| Jwt__Issuer | YES | MISSING | MISSING | Auth; source default exists | Review source default or approved feature plan |
| Jwt__Key | YES | SET | SET | Startup | Preserve; secret contents not fetched |
| LiveKit__ApiKey | YES | MISSING | MISSING | Conditional request feature | Secret-store onboarding if feature approved |
| LiveKit__ApiSecret | YES | MISSING | MISSING | Conditional request feature | Secret-store onboarding if feature approved |
| LiveKit__Url | YES | MISSING | MISSING | Conditional request feature | Review source default or approved feature plan |
| LIVEKIT_API_KEY | YES | MISSING | MISSING | Conditional request feature | Review source default or approved feature plan |
| LIVEKIT_API_SECRET | YES | MISSING | MISSING | Conditional request feature | Review source default or approved feature plan |
| LIVEKIT_URL | YES | MISSING | MISSING | Conditional request feature | Review source default or approved feature plan |
| Payments__AllowUserReconciliation | YES | MISSING | MISSING | Conditional request feature | Review source default or approved feature plan |
| Payments__CancelUrl | YES | SET | MISSING | Conditional request feature | Review source default or approved feature plan |
| Payments__LinkExpirationMinutes | YES | MISSING | MISSING | Conditional request feature | Review source default or approved feature plan |
| Payments__ReturnUrl | YES | SET | MISSING | Conditional request feature | Review source default or approved feature plan |
| PayOS__ApiKey | YES | MISSING | MISSING | Conditional request feature | Secret-store onboarding if feature approved |
| PayOS__ChecksumKey | YES | MISSING | MISSING | Conditional request feature | Secret-store onboarding if feature approved |
| PayOS__ClientId | YES | MISSING | MISSING | Conditional request feature | Secret-store onboarding if feature approved |
| PAYOS_API_KEY | YES | SET | MISSING | Conditional request feature | Secret-store onboarding if feature approved |
| PAYOS_CHECKSUM_KEY | YES | SET | MISSING | Conditional request feature | Secret-store onboarding if feature approved |
| PAYOS_CLIENT_ID | YES | SET | MISSING | Conditional request feature | Secret-store onboarding if feature approved |
| PORT | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| Portrait__LocalFallbackEnabled | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| ProjectModeration__AutoApproveConfidence | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| Projects__MaxOngoingProjectsPerStudent | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| ProjectVerification__Capacity | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| ProjectVerification__MaxAdvanceDays | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| ProjectVerification__MinimumNoticeMinutes | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| ProjectVerification__ReservationMinutes | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| ProjectVerification__SlotMinutes | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| ProjectVerification__TimeZoneId | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| ProjectVerification__WorkdayEnd | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| ProjectVerification__WorkdayStart | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| ProjectVerification__WorkingDays | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| UNINET_SKIP_LOCAL_ENV_FILE | YES | MISSING | SET | Optional/default or runtime control | Preserve; secret contents not fetched |
| Uploads__MaxVideoBytes | YES | MISSING | MISSING | Optional/default or runtime control | Review source default or approved feature plan |
| VerificationWorker__Enabled | YES | SET | SET | Conditional worker/integration | Preserve; secret contents not fetched |
| VerificationWorker__PollSeconds | YES | MISSING | MISSING | Conditional worker/integration | Review source default or approved feature plan |
