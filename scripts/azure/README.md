# Azure production — audit và deployment gates

PowerShell **7+**, Azure CLI đã đăng nhập bằng tài khoản của bạn. Không paste password, JWT hoặc Azure tokens vào chat. Baseline audit/verify/preview không đọc secret values hoặc kết nối database. Các tools D1/D5 mới có phạm vi khác được mô tả bên dưới; mọi apply mặc định tắt.

## D1–D5 continuation

### Local Frontend decision (25/11/2026)

Focused safety continuation: [Safe local CORS gate](../../docs/azure/UNINET_SAFE_LOCAL_CORS_GATE_20261125.md). `deploy-azure-env.ps1 -Group CorsLocalDevelopment` hiện chuẩn bị **chỉ** Cors__Origins__0=http://localhost:8081, không callbacks/return targets/secrets. Production HTTPS group không đổi; local group vẫn bị chặn nếu thiếu restart proof/approval. Preview chưa thành công live vì management transport reset trong continuation này.

[probe-runtime-keyring.ps1](./probe-runtime-keyring.ps1) dùng semantic getAuthToken và WSS để chạy [fixed metadata-only command](./inspect-runtime-keyring.sh), token/IDs trong RAM, không export keys hoặc decrypt. Không tự tạo restart-safety manifest từ metadata match. Portal fallback và bounded search limitations nằm trong báo cáo. Test: `./scripts/azure/test-local-cors-and-keyring.ps1`.

Frontend hiện chưa deploy; confirmed development origin là **http://localhost:8081**. Không yêu cầu production FE domain cho task local integration. FE profile/launcher Azure đã triển khai; xem [local FE integration report](../../docs/azure/UNINET_LOCAL_FE_AZURE_INTEGRATION_20261125.md) và [exact pending env proposal](../../docs/azure/LOCAL_FE_AZURE_PENDING_ENV_20261125.json). CORS hiện chưa cho origin này; không có Azure write. Production-only HTTPS planner không được bypass để apply localhost. OAuth/App service loopback allowances khác với HTTPS-only enabled App deployment guard; giữ nguyên cả hai contracts.

- [investigate-data-protection.ps1](./investigate-data-protection.ps1) và [CryptoInventory](./CryptoInventory/Program.cs): resolve Azure DB secret trong bộ nhớ, query production Neon/optional FE clone bằng transaction READ ONLY. Chỉ đọc prefix ciphertext để lấy key ID, không gọi Data Protection Unprotect hoặc xuất tokens. Semantic listSecrets POST có thể trả toàn bộ secrets cấp app vào RAM; chỉ DB connection được dùng trong D1, không persist giá trị.
- [check-independent-integrations.ps1](./check-independent-integrations.ps1): authenticated Cloudinary GET ping, optional GitHub GET /app bằng existing JWT helper. Không upload, consent hoặc tạo GitHub activity.
- [deploy-azure-env.ps1](./deploy-azure-env.ps1): preview/guarded apply từng group Cloudinary, Cors, ReturnTargets, Gemini, Payments, LiveKit. Không có group bật GitHub/worker. Secrets mới có tên versioned, existing values chỉ đọc/giữ trong RAM để merge và kiểm chứng không đổi.
- [provision-keyring-storage.ps1](./provision-keyring-storage.ps1): storage preview; chỉ provision sau Apply + ApproveStorageCost và ApproveProviderRegistration nếu provider chưa registered. Không mount/copy key material hoặc thay App template.
- [rollback-azure-env.ps1](./rollback-azure-env.ps1): preview mặc định. Single-mode rollback tạo replacement từ baseline revision và verified image digest; không giả định có thể activate một inactive revision như Multiple mode.
- [materialize-github-pfx.sh](./materialize-github-pfx.sh): base64 secret → binary PFX trong private runtime folder, mode 600/700. Refuse existing different certificate, symlinks hoặc invalid encoding. Chưa được thêm vào entrypoint/live revision.
- [azure-deployment-common.ps1](./azure-deployment-common.ps1), [pure plan helpers](./azure-deployment-plan.ps1): scoped transport, worker/ref guards, environment merge và sanitized metadata backup.

### Kết quả điều tra đã xác minh

Azure và root .env cùng Neon database. Các GitHub protected columns production hiện trống; **6 Assessor ciphertexts/4 key IDs** vẫn phải được giữ. Không key ID nào trong số đó khớp các local rings đã tìm. FE clone có 20 protected values khớp ring E2E riêng. Match header không chứng minh purpose hoặc decryption.

Vì provider global dùng chung, không được đặt một empty GitHub ring vào global provider chỉ vì GitHub tables trống. Không tạo restart-safety proof giả. Không discard Assessor records vì feature đang disabled.

Cloudinary provider GET ping và GitHub App JWT identity check đã PASS. Cloudinary có thể **stage secret names mới sau approval mà không restart**; bind env tạo revision vẫn cần chứng minh global key-ring restart safety. Domain Frontend production chưa được chốt.

### Commands preparation

    dotnet build scripts/azure/CryptoInventory/CryptoInventory.csproj --artifacts-path "$env:LOCALAPPDATA/UniNetAzureTools"
    ./scripts/azure/investigate-data-protection.ps1 -InventoryDll "<isolated CryptoInventory.dll path>" -IncludeFeE2E -OutputPath "$env:LOCALAPPDATA/UniNetAzureAudit/compatibility.json"
    ./scripts/azure/deploy-azure-env.ps1 -Group Cloudinary -StageSecretsOnly
    ./scripts/azure/deploy-azure-env.ps1 -Group Cors -FrontendOrigin "<confirmed HTTPS origin>"
    ./scripts/azure/provision-keyring-storage.ps1
    ./scripts/azure/test-azure-deployment.ps1
    ./scripts/azure/test-azure-deployment-workflow.ps1
    ./scripts/azure/test-pfx-materializer.ps1

Các placeholder paths/origins trong hướng dẫn phải được thay bằng dữ liệu thật; scripts không tự chọn domain. Không dùng production account/password làm CLI arguments.

### Apply contract — chỉ sau explicit approval

1. Chạy fresh preview, lấy HealthyRevision thực tế. Apply yêu cầu ExpectedHealthyRevision khớp; không hardcode revision 0000003.
2. Stage secrets chỉ cần approval riêng cho group/names, exclusive deployment window và ShouldProcess confirmation. Không bind env nên không bật feature hoặc tạo revision.
3. Bindings cần thêm RestartSafetyEvidencePath thực sự được tạo từ quá trình bảo toàn/rehearsal đã duyệt, verified candidate/baseline image digests và explicit Single-mode replacement acceptance. **Không tự tạo JSON Verified=true để qua guard.**
4. Chưa có production restart-safety evidence. Six existing Assessor ciphertexts chặn việc tuyên bố global ring có thể bỏ đi. Azure exec metadata read đang gặp connection reset; chưa kiểm tra được runtime ring/UID.
5. Read comparisons không phải atomic resource CAS khi ARM không cung cấp ETag; yêu cầu exclusive deployment window. Nếu có ETag, script gửi If-Match. Unknown write outcome không retry mù hoặc tự restore.
6. Backup chỉ lưu revision/image/reference metadata, không full env values, credentials, certificate hoặc secret hashes. Rollback lấy baseline template qua ARM trong RAM, không phục hồi database hoặc rewrite secrets.
7. Kiểm tra health/revision và preserved refs sau write; healthy không đồng nghĩa full feature E2E. Live apply/rollback chưa được chạy trong preparation này.

Storage registration và provision tạo chi phí/tài nguyên mới nên chưa thực hiện. Mount registration, key transfer, provider isolation và production feature enablement vẫn là các scopes approval riêng.

## Đã có

- [audit-azure-env.ps1](./audit-azure-env.ps1): source/local example/Azure metadata comparison; chỉ xuất SET/MISSING/INVALID cho giá trị cấu hình. Local PEM/PFX/ring chỉ được kiểm tra trong bộ nhớ. Kiểm tra app, revisions, environment, storage registration và quyền control plane.
- [verify-azure-deployment.ps1](./verify-azure-deployment.ps1): GET health/auth guards và OPTIONS CORS; không login, không negotiate authenticated WebSocket, không POST webhook/sync.
- [preview-azure-env.ps1](./preview-azure-env.ps1): tạo kế hoạch từ sanitized audit. Không có Apply; đây là Phase A–C preparation, chưa phải script rollout đã được phê duyệt.
- [test-azure-audit.ps1](./test-azure-audit.ps1): 6 offline fixture checks cho dotenv, metadata/redaction và validation; không gọi Azure/database.

Chạy từ repository root:

    ./scripts/azure/audit-azure-env.ps1 -OutputPath "$env:LOCALAPPDATA/UniNetAzureAudit/audit.json"
    ./scripts/azure/verify-azure-deployment.ps1 -OutputPath "$env:LOCALAPPDATA/UniNetAzureAudit/verification.json"
    ./scripts/azure/preview-azure-env.ps1 -AuditPath "$env:LOCALAPPDATA/UniNetAzureAudit/audit.json"
    ./scripts/azure/test-azure-audit.ps1

Chỉ truyền -Origins cho những frontend origins muốn kiểm tra; OPTIONS không thay CORS policy. Không truyền credentials qua command line.

## Giới hạn audit

- SET cho Azure secretref có nghĩa reference và secret metadata tồn tại, không khẳng định giá trị đúng hoặc giống local.
- Local là nội dung file .env sau parsing theo LocalEnvConfiguration, không phải giá trị effective của process Azure. Azure environment và CLI overrides ưu tiên hơn local; application defaults có thể đáp ứng một số biến MISSING.
- Audit không tự chọn ConnectionStrings__DefaultConnection/DATABASE_URL. Source dùng ConnectionStrings__UniNet.
- Không bypass TLS khi CLI extension/network lỗi. Read retries có giới hạn, errors không echo raw payload; ReadGaps phải được giải quyết trước deploy.
- Snapshot chỉ là bằng chứng tại CapturedAt; re-run trước mọi write. Không dùng JSON audit để khôi phục secrets hay full ARM template.
- Metadata image tag không chứng minh image digest/source parity, filesystem UID, mount permissions, OAuth decryption hoặc successful login.

## Những việc cần phê duyệt trước triển khai

1. Chốt Storage Account/share có phát sinh chi phí; ưu tiên tái sử dụng tài nguyên đã xác minh phù hợp.
2. Xác định authoritative Data Protection key ring và certificates bảo vệ ciphertext hiện có. Không đưa một empty ring lên Azure rồi tuyên bố tương thích.
3. Cho phép thêm secret mới/mount PEM/PFX; không ghi đè Neon/JWT/registry secrets đang có.
4. Chốt production frontend origin và payment return/cancel destinations trước CORS/redirect changes.
5. Chốt rollout/revision/rollback vì hiện Azure app ở Single mode. Không cập nhật template để thử vận may.
6. GitHub App, validation và mọi business workers vẫn OFF; enable là một approval khác sau gates.

## Phương án Data Protection ưu tiên

- Azure Files classic SMB share làm durable key ring, mount cùng đường dẫn Linux trên mọi replica. Source đã có PersistKeysToFileSystem nên không cần đổi business logic.
- PEM là text nên có thể mount secret trực tiếp tại đường dẫn được PrivateKeyPath loader đọc.
- PFX là binary: secret volume chứa đúng secret value, không tự biến base64 text thành PKCS#12 binary. Nếu dùng base64 PFX secret, init/container startup phải decode vào protected EmptyDir; main non-root user cần quyền đọc. Chưa có loader base64 PFX trong source. Không đặt GitHub__KeyRingCertificatePath trỏ thẳng vào base64 text.
- PFX password dùng secretref. Không bake certificate/ring vào image.
- Xác minh actual image UID và mountOptions phù hợp trước rollout; không ép main container chạy root để khắc phục permissions.
- Giữ application discriminator và purpose hiện có. Không xóa keys/cert cũ; certificates chỉ encrypt new keys, không tái mã hóa mọi key XML cũ.
- AssessorOnboarding:KeyRingPath hiện có thể override global provider path/application name trong Program.cs. Không bật cấu hình này chung với GitHub ring mà chưa quyết định compatibility và regression.

Azure Blob Storage là lựa chọn thay thế nếu Files không khả thi, nhưng cần thêm provider package, đăng ký PersistKeysToAzureBlobStorage và quyền truy cập; không phải một env-only switch hiện tại.

## Rollout/rollback sau khi gates được phê duyệt

- Re-audit healthy revision, image digest, registry refs, traffic và workers. Lưu baseline metadata không chứa secret values.
- Tạo/mount/copy key material theo kênh bảo vệ đã duyệt; chỉ test decryption với payload hợp lệ được phép, không ghi lại OAuth records.
- Chuẩn bị candidate immutable image/digest nếu cần startup adapter PFX, không đẩy đè tag 1.0 đang phục vụ rollback.
- Nếu phê duyệt Multiple revision mode: giữ old revision nhận traffic, candidate chưa nhận production traffic tới khi health/config/decryption checks đạt. Không tự đổi mode trong Phase A–C.
- Nếu giữ Single mode: xác nhận replacement/cold-start và disruption window; không hứa zero downtime khi chưa kiểm chứng.
- Thay đổi secrets cấp app có thể ảnh hưởng nhiều revisions: dùng **secret names mới** cho candidate, giữ old names cho rollback. Không xóa reference/ring/certificate cũ.
- Rollback ưu tiên route/activate known-good revision và restore các non-secret references đã lưu theo approval. Không chạy Down migration, không restore đè Neon, không tái tạo secrets bằng giá trị đoán.
- Xác minh health, authorized database read/auth, CORS/SignalR, integrations đã bật và worker gates. Không tự sync/calculate/publish.

## Tài liệu nền tảng

- [ACA storage mounts](https://learn.microsoft.com/en-us/azure/container-apps/storage-mounts)
- [ACA secrets/volumes](https://learn.microsoft.com/en-us/azure/container-apps/manage-secrets)
- [ASP.NET Core 8 Data Protection](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-8.0)
- [Azure Files pricing](https://azure.microsoft.com/en-us/pricing/details/storage/files/)

Trong lần preparation này chưa tạo/cập nhật tài nguyên Azure. Các scripts apply đã được chuẩn bị ở phần D1–D5, mặc định preview và chưa thực thi remote writes. Chỉ chạy sau scoped approval và gates tương ứng; không có blanket migration/deploy command.

[Báo cáo D1–D5, bằng chứng read-only và chi phí](../../docs/azure/UNINET_AZURE_D1_D5_PREPARATION_20261125.md).
