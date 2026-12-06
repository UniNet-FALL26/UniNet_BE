# UniNet Azure — D1–D5 continuation, evidence và guarded deployment

**Preparation complete with explicit blockers; chưa có Azure resource/configuration write.** Bảo toàn Neon/JWT/Docker Hub credentials, existing revisions, local/E2E runtime và business history. Không sync, snapshot, Peer, calculation hoặc publication.

**Continuation:** User đã chốt FE chưa deploy, origin local http://localhost:8081. Các nhận định dưới đây về production FE domain là historical preparation context, không còn là yêu cầu cho local development. Xem [Local FE → Azure integration](./UNINET_LOCAL_FE_AZURE_INTEGRATION_20261125.md) để lấy cấu hình/runtime/test mới nhất và phân biệt loopback service contract với App deployment HTTPS guard.

Đọc cùng [Phase A–C audit](./UNINET_AZURE_PRODUCTION_AUDIT_20261125.md) và [operator guide](../../scripts/azure/README.md). Không lặp lại source audit ban đầu; bổ sung bằng chứng còn thiếu và scripts có thể dùng sau approval.

## 1. D1 — Compatibility đã điều tra được gì?

Database reference của Azure được resolve trong RAM từ existing secret reference. Management listSecrets là semantic read action qua POST; API có thể trả các secrets cấp app vào RAM, nhưng D1 chỉ dùng DB connection. Không ghi secret values ra output, files, args hoặc report.

Helper .NET chỉ tham chiếu Npgsql, **không tham chiếu ASP.NET Data Protection và không gọi Unprotect**. Mọi database query chạy sau SET TRANSACTION READ ONLY trong Repeatable Read transaction; SHOW transaction_read_only trả on. Transaction rollback sau inventory. Chỉ SELECT ciphertext prefix để đọc magic header/key ID, không xuất prefix hoặc plaintext.

### Kết quả

| Dataset / candidate | Bằng chứng |
|---|---|
| Azure production | Dùng Neon; cùng logical database với root .env local, không phải một Azure-local database riêng |
| GitHubOAuthConnections Access/RefreshTokenEncrypted | **0 non-empty values** |
| GitHubOAuthAuthorizationFlows pending token fields | **0** |
| GitHubAppUserCredentials Access/RefreshTokenEncrypted | **0** |
| GitHubAppWebhookDeliveries PayloadEncrypted | **0** |
| AssessorOnboardings SensitiveProfileCiphertext | **6**, tham chiếu **4 distinct key IDs** |
| Assessor email/OTP protected fields | **0** |
| Header classification | Không có unclassified non-empty headers trong inventory |
| Configured root GitHub ring | **0 keys** |
| Windows default ring | **4 keys, DPAPI encrypted**; không match required production key IDs |
| FE E2E clone | **20 protected values, 1 distinct key ID**; match configured E2E ring/protected E2E store |
| Original E2E database | Không kết nối |
| Writes / decryption / key transfer | **0 / không / không** |

Các candidate rings đều chỉ được đọc XML metadata, không khởi tạo decryptors. Key-ID match là bằng chứng liên hệ key repository, **không chứng minh ownership của cả folder, application discriminator/purpose hay khả năng giải mã**. Hai references E2E có thể trỏ tới cùng ring; không cộng thành hai distinct keys.

### Kết luận và quyết định cần duyệt

- Đã giải quyết câu hỏi GitHub production có old ciphertext phải migrate không: **không thấy non-empty GitHub protected values tại read point hiện tại**. Phải recheck trước first enable, không coi đây là bảo đảm vĩnh viễn.
- **Không được suy ra global provider có thể dùng empty ring**: 6 Assessor ciphertexts vẫn tồn tại, ngay cả khi Assessor đang disabled.
- Program hiện cấu hình GitHub persistence/certificate trên global IDataProtectionProvider; AssessorContractSecrets cũng dùng provider đó. Gắn ring mới hoặc restart container có thể ảnh hưởng dữ liệu legacy ngoài GitHub.
- Hai bounded attempts đọc Azure runtime UID qua console exec đều gặp ConnectionResetError trước khi có bằng chứng. Chưa xác minh current Azure default key files hoặc backup của chúng; không kết luận các ciphertext đã hỏng/không thể khôi phục.
- Root configured ring và Windows default keys không đủ chứng minh giữ được 4 production key IDs. Không copy keys E2E sang production hoặc tự reset records.

**Các hướng kỹ thuật cần phê duyệt:**

1. Tìm/capture **current authoritative global ring** qua kênh bảo vệ, bảo toàn keys/certificates/application name, rehearsal backup/restore trước replacement.
2. Nếu muốn ring mới riêng cho GitHub vì GitHub production chưa có ciphertext: cần source change nhỏ để inject dedicated GitHub Data Protection provider, giữ nguyên discriminator **UniNet.GitHubIntegration** và purpose **UniNet.GitHubOAuth.Token.v1**, không thay provider/global Assessor ngầm. Phải giữ legacy/E2E behavior và có focused regression.
3. Provider isolation **không tự giải quyết** việc container replacement làm mất ephemeral global keys; current global provider vẫn cần restart-safety evidence.

Chưa triển khai thay đổi provider/auth registration vì đây là quyết định liên quan encrypted legacy data. Không tự giải mã production OAuth hay Assessor records để lấy PASS.

## 2. D2 — Azure Files plan và chi phí

Read-only subscription inventory cho **0 Storage Accounts**. Microsoft.Storage đang **NotRegistered**. Name availability chưa xác minh thành công: endpoint trả HTTP 404 khi provider chưa registered; không tuyên bố tên đã được reserve.

| Resource | Đề xuất cụ thể |
|---|---|
| Subscription/RG | Existing Azure for Students / rg-uninet-student |
| Provider registration | Microsoft.Storage, cần approval; chưa register |
| Account | stuninetdp395259d2, kiểm tra tên lại sau approved registration |
| Region / kind / SKU | southeastasia / StorageV2 / Standard_LRS |
| Classic File Share | github-keyring, SMB, Hot HDD pay-as-you-go, quota đề xuất 1 GiB |
| Network/security | TLS1.2+, anonymous blob access off, shared-key SMB authenticated/encrypted; actual networking và mount permissions cần kiểm chứng |
| Requested ring path | /mnt/uninet/github-keyring |
| Mount/init/app changes | **Chưa thực hiện**; provisioning không tự mount ring rỗng |

Nếu phát hiện tài nguyên tương thích trước lúc apply thì phải review ownership/tag/SKU; không tự thay đổi account của workload khác. Script không tự fallback sang Premium/provisioned tier, tăng quota hoặc xóa tài nguyên sau lỗi.

### Retail estimate

Đã query Azure Retail Prices API ngày 25/11/2026: Storage / southeastasia / Files v2 / Hot LRS / Consumption / USD.

| Meter | Unit | USD |
|---|---|---:|
| Hot LRS Data Stored | billed GB-month | 0.0276 |
| LRS Metadata | billed GB-month | 0.0286 |
| Hot Read Operations | 10,000 operations | 0.0052 |
| Hot Other Operations | 10,000 operations | 0.0052 |
| Hot LRS Write Operations | 10,000 operations | 0.065 |
| Hot LRS List Operations | 10,000 operations | 0.065 |

Ví dụ **không phải usage thực**: 1 billed GB data + 0.01 GB metadata + 10K reads + 10K other + 1K writes + 1K lists ≈ **0.051286 USD/tháng**. Nếu dự phòng cả 1 billed GB metadata thì ≈ **0.0796 USD/tháng** với cùng operations. Đây không phải cap/invoice; không gồm tax, transfer, snapshots/backup, private networking, future init/compute hay ACA/Log Analytics hiện có. Student credits và quota không làm storage mặc nhiên miễn phí.

Giá/tiers/quota/network eligibility phải kiểm tra lại khi apply. Chưa tạo resource tính phí.

### Persistence rehearsal plan — chưa chạy

Sau approval, dùng test directory riêng trong share, không trộn current ring. Một container tạo synthetic key/payload và metadata manifest, replacement container đọc lại với cùng settings/cert; chỉ báo boolean match, không xuất key/payload. Kiểm tra actual UID, directory/file permissions, read/write/create, persistence sau replacement và multi-reader behavior. Không dùng production OAuth records hoặc chạy UniNet workers.

Local non-root materializer tests không thay thế Azure Files persistence rehearsal.

## 3. D3 — PEM/PFX readiness

- Local PEM/ClientId đã được dùng qua existing GitHubAppJwt helper, GET GitHub /app **PASS**, numeric AppId khớp cấu hình. Permissions được provider trả: contents/read, metadata/read, issues/read, pull_requests/read.
- Điều đó chưa xác minh App client secret, webhook signing secret, installation/repository grants hoặc provider callback settings.
- PEM text phù hợp secret volume; PFX binary cần decode/materialize nếu secret source là base64. Không trỏ certificate loader vào base64 text.
- [materialize-github-pfx.sh](../../scripts/azure/materialize-github-pfx.sh) được chuẩn bị vì phương án secret-volume PFX thực sự cần adapter. Chưa wire vào entrypoint/revision và chưa build production image mới.
- Adapter dùng private directory 700/file 600, atomic temp, idempotent cùng bytes, từ chối overwrite certificate khác/invalid encoding/symlink ở destination hoặc parent trực tiếp. Secret-volume source symlinks vẫn được đọc như file mounts thông thường. Không đọc records hoặc sửa key ring. Startup certificate loader vẫn phải xác minh actual PFX/password/RSA/expiry.
- **5 Linux fixtures PASS** với synthetic certificate trên container --network none, UID/GID 1654:1654. Đây không phải bằng chứng actual Azure UID/mount đã đúng.
- Giữ discriminator/purpose/certificates cũ. Không sửa GitHub Developer Settings/E2E/local app config.

Nếu tích hợp adapter vào main image thì phải build source đã review, immutable tag/digest mới; không ghi đè 1.0. Hoặc dùng approved init container phù hợp mà không đổi business logic. Chưa chọn/tạo init resources vì global-provider safety/mount approvals chưa xong.

## 4. D4 — Các nhóm độc lập

| Group | Ready / remaining decision |
|---|---|
| Cloudinary | Local credentials **authenticated GET /ping PASS**; có thể stage 3 new secrets sau approval mà không restart |
| CORS | Script hoàn chỉnh; cần exact HTTPS production FE origin. Không dùng localhost/Figma/dashboard làm domain đoán |
| ReturnTargets | Cần confirmed FE origin + OAuth/App destination URLs; không bypass allowlist/HTTPS |
| Gemini | Source dùng feature, local API key SET; preview Ready để staging, chưa test/bật billed inference |
| PayOS | Credentials local có; cần production ReturnUrl/CancelUrl, không copy local redirect, không tạo checkout |
| LiveKit | Credentials local thiếu; không tự tạo/đoán. Jitsi default không đồng nghĩa LiveKit đã ready |
| GitHub OAuth/App | Credentials/PEM có phần đã verify; binding/enable vẫn bị chặn bởi provider/restart safety và destinations |

Frontend source có configurable aliases:

    EXPO_PUBLIC_API_URL=https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/api
    EXPO_PUBLIC_GITHUB_OAUTH_RETURN_TARGET=web
    EXPO_PUBLIC_GITHUB_APP_RETURN_TARGET=web

Đây là **đề xuất cấu hình production**, chưa sửa FE. Web OAuth default hiện là expoWeb và App default e2e, nên chỉ thêm Backend alias web không tự đổi request FE. App callback screen chỉ hướng dẫn mở lại Project Settings/revalidation; không tự giả định full return UX đã hoàn thiện. Route /github/callback tồn tại nhưng phải chốt HTTPS frontend URL thật.

CORS group append exact approved origin, không xóa unrelated config. Nó không tự loại các localhost/Figma defaults đang hardcode trong source Program. Nếu muốn production exclusive-origin allowlist, cần duyệt một source policy change riêng thay vì giả định env append đã làm policy chặt hơn.

Đã gửi câu hỏi cho user về production FE origin; chưa có câu trả lời ở thời điểm báo cáo.

## 5. D5 — Apply/rollback đã chuẩn bị

### Hai bước tách riêng

**A. Stage secrets không restart**

Đối với Cloudinary, exact names đề xuất:

    uninet-cloudinary-cloudname-20261125
    uninet-cloudinary-apikey-20261125
    uninet-cloudinary-apisecret-20261125

Stage không bind environment, không bật uploads/feature, không đổi revision. Existing secret values chỉ giữ/compare trong RAM để merge; không ghi đè tên hiện có có content khác. Có fresh preflight, expected-current healthy revision, ShouldProcess, exclusive-deployment confirmation và sanitized backup metadata.

**B. Bind env / replacement revision**

Yêu cầu scoped approval, restart-safety evidence thật khớp current baseline, approved immutable candidate và baseline image digests, explicit Single replacement acceptance. Không hứa zero downtime, không tự chuyển Multiple mode. Không tạo proof JSON Verified=true để bypass 6 existing protected records.

### Guards và limits

- Default preview, không auto apply. Không bật worker, App, deployment validation hoặc adjustment execution.
- Exact subscription/RG/app scope; protected Neon/JWT/registry refs và old values được kiểm chứng không đổi.
- Merge chỉ group vars, giữ unrelated env/containers/template fields; topology không đúng một main container thì fail closed.
- New versioned secret collision khác value bị từ chối; reapply cùng value/bindings là no-op với fresh valid context.
- Backup chỉ revision/image/reference metadata, không raw env values, secret hashes hay certificates.
- If-Match dùng nếu ARM trả ETag; nếu không có ETag, comparison không phải atomic CAS. Script yêu cầu exclusive deployment window.
- Unknown write outcome không retry mù, không tự restore. Refresh state rồi quyết định tiếp.
- Post-write checks dựa trên durable new healthy revision và HTTP health; không coi enqueue/accepted là thành công.
- Rollback Single mode tạo replacement từ old revision template + approved immutable baseline digest. Không giả định activate inactive revision như Multiple mode; không rewrite secrets hoặc rollback database.
- Mounts/key transfer/source provider isolation không nằm trong generic env apply; GitHub không có một Apply group có thể bypass compatibility.

### Scripts

- [Deployment entrypoint](../../scripts/azure/deploy-azure-env.ps1)
- [Plan helpers](../../scripts/azure/azure-deployment-plan.ps1)
- [Scoped ARM/common guards](../../scripts/azure/azure-deployment-common.ps1)
- [Storage preview/provision](../../scripts/azure/provision-keyring-storage.ps1)
- [Rollback](../../scripts/azure/rollback-azure-env.ps1)
- [Crypto read-only inventory wrapper](../../scripts/azure/investigate-data-protection.ps1)
- [Crypto inventory source](../../scripts/azure/CryptoInventory/Program.cs)
- [Independent provider checks](../../scripts/azure/check-independent-integrations.ps1)
- [PFX adapter](../../scripts/azure/materialize-github-pfx.sh)

Fresh live previews: Cloudinary stage **Ready**, Gemini stage **Ready**, CORS **Blocked: origin missing**, Storage **approval required / provider NotRegistered**. No Apply invocation was made against Azure.

## 6. Test results — unique fixtures, không cộng reruns

| Nhóm | PASS | FAIL |
|---|---:|---:|
| Existing audit offline fixtures | 6 | 0 |
| Group plan/merge/credential/scope/restart guards | 19 | 0 |
| Real deploy script with isolated fake ARM transport | 6 | 0 |
| Linux non-root PFX materializer | 5 | 0 |
| Ciphertext-header parser fixtures | 2 | 0 |

**38 unique fixture checks PASS.** CryptoInventory build 0 warnings/0 errors. PowerShell AST parsing và diff whitespace được kiểm tra. Không build Backend production hoặc push image vì application source không đổi.

Workflow fixtures chạy bản copy của real deploy script với in-memory ARM transport, synthetic .env và fake HTTP health: secret staging/no revision, no-op reapply, stale revision block, missing restart proof block, unknown write no retry, unexpected old-secret mutation fail closed. Không gọi Azure hoặc tạo records.

Live evidence tách khỏi fixtures: 2 READ ONLY database inventories; Cloudinary ping PASS; GitHub App identity PASS; ARM previews/read metadata; health 200. **Live apply, full authenticated feature E2E, Azure Files persistence và live rollback chưa chạy** — cần approval và các gates tương ứng. Không báo các mục này PASS.

## 7. State preservation

Fresh ARM metadata sau preparation vẫn:

- Healthy/latest revision **uninet-backend-api--0000003**.
- **3 existing secret names**, không có Cloudinary/GitHub secret mới.
- **16 env entries**, **0 volumes**.
- Business workers, GitHub App, sync/manual/scoped đều off; adjustment execution default off.
- Microsoft.Storage vẫn NotRegistered; 0 Storage Accounts lúc successful inventory.

Không thay file .env, source Program/Data Protection registration, entity/EF/migration, permissions, JWT/registry/DB credentials. Không copy key material, không production OAuth/Assessor decryption. Local synthetic PFX fixtures đã được xóa; không có production secrets trong artifacts/reports.

## 8. Next approval/action scopes

1. **Có thể duyệt riêng ngay:** stage đúng 3 Cloudinary secrets mới, không bind env/restart, giữ app ở trạng thái hiện tại.
2. Cung cấp production FE origin và confirmed return destinations; CORS/ReturnTargets apply là approval khác, không tự đoán.
3. Duyệt Microsoft.Storage registration + 1 account/share theo cost plan nếu muốn chuẩn bị durable storage. Không tự mount empty ring.
4. Chốt kế hoạch bảo toàn current global keys / giải quyết 6 legacy Assessor ciphertexts và dedicated GitHub provider nếu cần. Không bỏ qua legacy data.
5. Sau restart-safety/provenance proof, mới duyệt bindings/candidate revision/feature verification. GitHub App/Sync/workers vẫn không tự bật.

**Final status: PREPARATION READY — NO REMOTE WRITE; GLOBAL CRYPTO/FRONTEND DECISIONS STILL GATED.**

## Source / platform references

- [Global Data Protection registrations, JWT/CORS/runtime](../../UniNet.API/Program.cs)
- [GitHub protection purpose](../../UniNet.API/Services/GitHubTokenProtector.cs), [Assessor shared provider](../../UniNet.Application/Services/AssessorContractContracts.cs)
- [Certificate validator](../../UniNet.API/Services/GitHubDeploymentReadiness.cs), [PEM loader](../../UniNet.API/Services/GitHubPrivateKeyConfiguration.cs)
- [Existing GitHubAppJwt helper](../../UniNet.Application/Services/GitHubAppJwt.cs)
- [Cloudinary source](../../UniNet.API/Services/CloudinaryImageStorage.cs)
- [FE OAuth aliases](../../../UniNet_FE/src/utils/github-oauth.ts), [App alias](../../../UniNet_FE/src/services/project-github.service.ts), [callback UI](../../../UniNet_FE/src/components/projects/github/GitHubCallbackScreen.tsx)
- [Microsoft protected payload format](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/authenticated-encryption-details?view=aspnetcore-8.0)
- [ACA secret behavior](https://learn.microsoft.com/en-us/azure/container-apps/manage-secrets)
- [ACA env/revisions](https://learn.microsoft.com/en-us/azure/container-apps/environment-variables)
- [ACA storage](https://learn.microsoft.com/en-us/azure/container-apps/storage-mounts)
- [Cloudinary GET ping](https://cloudinary.com/documentation/admin_api#ping)
- [Azure Files prices](https://azure.microsoft.com/en-us/pricing/details/storage/files/)
- [Retail API, exact Hot LRS regional filter](https://prices.azure.com/api/retail/prices?$filter=serviceName%20eq%20%27Storage%27%20and%20armRegionName%20eq%20%27southeastasia%27%20and%20productName%20eq%20%27Files%20v2%27%20and%20skuName%20eq%20%27Hot%20LRS%27%20and%20type%20eq%20%27Consumption%27)
