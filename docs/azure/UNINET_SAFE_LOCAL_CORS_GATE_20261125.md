# UniNet — Safe local CORS deployment gate

## Kết quả

**LOCAL PREPARATION COMPLETE; LIVE CORS ROLLOUT BLOCKED BY UNVERIFIED RUNTIME KEY RING / MANAGEMENT CONNECTIVITY.**

Không Azure configuration write, restart, new revision, key export, production decryption, database write hoặc migration. Không reset Assessor data. Không thay GitHub callbacks, Neon/JWT/registry hoặc workers. Không kết luận keys đã mất.

Đây là focused continuation của [Local FE integration](./UNINET_LOCAL_FE_AZURE_INTEGRATION_20261125.md) và [D1–D5](./UNINET_AZURE_D1_D5_PREPARATION_20261125.md), không lặp lại audit toàn bộ.

## 1. Direct runtime access — bằng chứng mới

Fresh ARM read thành công trước console attempts:

- Scope vẫn subscription 395259d2-88e2-44e1-8d0e-4d0c4973fde7 / rg-uninet-student / uninet-backend-api.
- Latest healthy revision: uninet-backend-api--0000003.
- Một ready replica: uninet-backend-api--0000003-66588fffd9-tfmsk; container uninet-backend-api.
- Official console/log-stream host trả từ ARM: southeastasia.azurecontainerapps.dev.
- Existing worker-off guard PASS tại read point đó.

Đã đọc implementation thực tế của installed Azure CLI 2.93.0 và containerapp extension 1.3.0b4. Core exec lấy app console token bằng ARM getAuthToken POST, lấy replica logStreamEndpoint, rồi mở WSS /exec với console bearer. Token không phải Azure app env secret, không thay đổi template. Không chạy CLI --debug/--verbose để tránh raw console frames trong log.

Transport findings:

1. getAuthToken POST không body gặp connection reset.
2. getAuthToken với JSON body **{}** thành công HTTP **200**, token-present boolean, token chỉ trong RAM.
3. ARM GET sau đó tiếp tục reset trong HttpClient và Invoke-WebRequest. Error chain: HttpRequestException/SecureConnectionError → IOException → SocketException **10054**.
4. Thử TLS 1.2 với default certificate validation cũng không khắc phục được. Không dùng TLS/certificate bypass.
5. Probe đầy đủ dừng tại **FRESH_PREFLIGHT**, trước WSS connect/remote metadata command. Vì vậy chưa xác minh actual runtime UID, filesystem keys hoặc key-ID matches.
6. Azure Portal open qua integrated browser tool thất bại; không có authenticated Portal Console session để agent tiếp tục.

Không đủ bằng chứng quy lỗi riêng cho extension, certificate trust hoặc Azure platform. POST có body thành công một lần không chứng minh body là nguyên nhân duy nhất; các GET cũng lỗi cho thấy transport chưa ổn định. Các proxy/CA override environment variables được kiểm tra không được set; không dump toàn bộ environment. Không nâng cấp CLI/extension, sửa firewall hoặc trust store trong task này.

## 2. Cách đọc metadata an toàn đã triển khai

- [probe-runtime-keyring.ps1](../../scripts/azure/probe-runtime-keyring.ps1): fresh scoped app/replica guards, exact regional WSS host, short-lived token in RAM, no custom TLS callback; bounded read, output cap, fixed command, no arbitrary remote command parameter.
- [inspect-runtime-keyring.sh](../../scripts/azure/inspect-runtime-keyring.sh): chỉ UID, selected path environment settings, candidate key IDs và encryption-presence boolean. Không cat XML/PEM/PFX, dump env, đọc plaintext records hoặc ghi file/container.
- Optional existing CryptoInventory nhận candidate IDs/DB connection qua stdin trong RAM, READ ONLY transaction để so sánh required key IDs. Không gọi Unprotect.
- Public output chỉ counts và paths; raw key IDs không được serialize bởi wrapper. Unexpected console output bị giữ lại, không echo trong error. Không tạo restart-safety proof tự động từ key-ID match.

Chạy lại sau khi management transport ổn định:

    ./scripts/azure/probe-runtime-keyring.ps1 -InventoryDll D:/uninet/artifacts/azure-d1-20261125/bin/CryptoInventory/debug/CryptoInventory.dll

Kết quả live lần này: BLOCKED / FRESH_PREFLIGHT / RestartSafetyVerified=false. Optional database matching không chạy. Baseline 6 Assessor ciphertexts/4 keys là bằng chứng D1 trước đó, chưa được re-inventory trong task này.

Filesystem search giới hạn candidate roots, depth 8 và 200 key files, có thể bỏ qua custom location/inaccessible paths. Dù đọc được candidate matching IDs, vẫn phải xác định effective provider/configuration và mọi required certificates/revocations. Không gọi một candidate folder là authoritative chỉ vì tên giống hoặc IDs khớp.

### Portal fallback không tạo tài nguyên

Microsoft hỗ trợ **Container App → Monitoring → Console**, chọn current revision, replica, container rồi shell sh. Dùng đúng existing container, **không chọn debug container**, không tạo Cloud Shell/storage, không restart.

Agent không mở được Portal trong phiên này. User có thể mở Portal bằng session Azure của mình, kiểm tra tên app/revision/replica mới nhất, rồi chạy nguyên nội dung [metadata-only shell script](../../scripts/azure/inspect-runtime-keyring.sh) trong Console. Không paste secret values, key XML hoặc toàn bộ environment vào chat. Các metadata path/key-ID outputs có thể đối chiếu qua kênh bảo vệ; ưu tiên wrapper trả counts khi WSS hoạt động.

Nếu Console không khả dụng, dùng CLI trên máy/network hợp lệ khác, cùng exact scope/revision/replica/container và metadata-only command; giữ certificate validation bật. Không lấy việc health endpoint truy cập được làm bằng chứng control-plane/WSS truy cập được.

## 3. Restart-safety decision sau khi đọc được ring

### Nếu tìm được required keys

1. Xác định effective global provider, application discriminator, purpose, runtime paths và certificate/decryptor dependencies. Giữ nguyên UniNet.GitHubIntegration / Assessor purpose hiện có theo source đã audit; không tự đổi tên hoặc keys.
2. So sánh metadata của đủ **4 required IDs** (và mọi IDs mới tại fresh DB read); giữ cả revoked/expired keys và certificate cũ liên quan. Key match chưa chứng minh decryptability.
3. Đề xuất riêng việc export/backup **key material thực** vào encrypted protected store, ACL và checksum; không stdout/console logs, không Git. Task này chưa export hoặc copy key material.
4. Rehearse restore trên môi trường cô lập với đúng discriminator/purpose/certificates. Có thể dùng synthetic protected payload được phép; không tự giải mã production records. Nếu cần production decryptability check, phải duyệt riêng boolean-only method, không persist plaintext.
5. Chuẩn bị durable mount/backup và phương án container replacement giữ key ring. Storage/provider registration, key transfer/mount và replacement là scopes cần approval.
6. Chỉ sau evidence thực, mới tạo restart-safety manifest gắn đúng current revision và duyệt CORS rollout. Không điền Verified=true chỉ từ kết quả filesystem scan.

### Nếu không đọc được hoặc thiếu keys

- Tiếp tục giữ container hiện tại; tìm backups, prior deployment machine/ring/certificate hoặc Portal session hợp lệ. Không coi network failure là missing keys.
- Ring mới riêng cho GitHub không bảo toàn 6 Assessor ciphertexts của shared global provider và không tự làm restart an toàn.
- Nếu sau investigation xác nhận không thể khôi phục đủ dependencies, cần quyết định data recovery riêng của owner. Không tự reset/xóa/re-encrypt records hoặc giả định feature OFF cho phép bỏ dữ liệu.
- Proxy/dev-server rewrite local không chứng minh CORS Azure đã fix và không được dùng để bypass security contract trong task này.

## 4. Minimal scoped CORS rollout đã sẵn sàng trong code

Nhóm mới **CorsLocalDevelopment** trong [planner](../../scripts/azure/azure-deployment-plan.ps1) và [apply entrypoint](../../scripts/azure/deploy-azure-env.ps1):

    Cors__Origins__0=http://localhost:8081

Không chứa ReturnTargets, callbacks, App enable flags, new secrets hoặc worker changes. Nếu index 0 có binding khác/secretref/duplicate, fail closed, không overwrite. Reapply cùng binding là no-op. Chỉ chấp nhận exact localhost:8081; production Cors group vẫn HTTPS-only. CORS planning không đọc root .env.

Preview command:

    ./scripts/azure/deploy-azure-env.ps1 -Group CorsLocalDevelopment

Live preview lần này dừng ở fresh ARM read do transport reset; **không tuyên bố live preflight Ready**. Pure plan/guard fixtures PASS.

Apply vẫn yêu cầu: explicit scoped approval, current healthy revision từ fresh preflight, real restart-safety evidence, immutable candidate/baseline digest đã xác minh, exclusive deployment window và Single-mode replacement acceptance. Không hardcode revision cũ làm approval guard. Không cần đổi application business code hoặc build image mới chỉ vì CORS env binding; không dùng mutable tag làm rollback proof.

Trước write lưu sanitized metadata baseline, compare template/config/protected refs, If-Match khi có ETag; không xóa unrelated env. Unknown outcome không retry mù. Rollback theo [existing guarded script](../../scripts/azure/rollback-azure-env.ps1), không database restore/Down migration. Rollback chưa live-rehearsed và không bảo vệ keys nếu chưa có real key backup.

## 5. Verification thực tế và sau rollout

Read-only HTTP trong task này:

| Path/method | Status | Allow-Origin localhost:8081 |
|---|---:|---|
| GET /health | 200 | N/A |
| OPTIONS /api/auth/login | 204 | Absent — BLOCKED |
| OPTIONS /hubs/messaging/negotiate | 204 | Absent — BLOCKED |
| OPTIONS /hubs/notifications/negotiate | 204 | Absent — BLOCKED |

Sau approved rollout, kiểm tra health, exact origin, requested headers/methods và credentials policy. Kiểm tra preflight SignalR và authorized handshake bằng session được phép; không log bearer query strings. OPTIONS pass không chứng minh authenticated SignalR handshake pass.

Live FE login và refresh **chưa chạy**, vì CORS chưa apply. Sau khi CORS PASS, chỉ dùng account Azure được phép và official Auth API; không copy E2E tokens. Nếu chưa có credential/session được phép, không đoán mật khẩu hoặc log secrets. Giữ workers OFF, protected refs và revision verification trước/sau; không sync/scoring/publication.

## 6. Tests / files / next action

- New local CORS + metadata parser/Linux non-root fixture: **11 PASS**.
- Existing deploy plan/security guards regression: **19 PASS**.
- Actual deploy script with isolated fake ARM: **7 PASS**, bao gồm local CORS thiếu proof không có write.
- Tổng lượt focused này **37 unique cases PASS / 0 FAIL / 0 SKIP**, không cộng reruns. Linux fixture network none, read-only mounts, synthetic key metadata, không crypto material production.
- AST parsing và git diff --check kiểm tra cuối. Không Backend business-source/EF/FE changes trong task này.

Files: shared ARM helper (semantic console token action), planner/apply local CORS group, runtime probe/shell, focused tests, deployment documentation.

**Hành động cần thiết kế tiếp:** truy cập metadata từ current container qua Portal Console hoặc network hỗ trợ ARM/WSS. Đây là bước read-only, không cần duyệt restart. Sau khi xác định ring/dependencies, mới trình scoped key backup/persistence và CORS replacement để duyệt. Không xin approval rollout khi chưa có bằng chứng đủ an toàn.

Nguồn chính thức: [Microsoft Container Console](https://learn.microsoft.com/en-us/azure/container-apps/container-console), [Azure CLI console implementation](https://github.com/Azure/azure-cli/blob/dev/src/azure-cli/azure/cli/command_modules/containerapp/_ssh_utils.py).
