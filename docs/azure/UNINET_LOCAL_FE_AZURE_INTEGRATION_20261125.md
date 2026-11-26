# UniNet — Local FE → Azure BE integration

Ngày 25/11/2026. **Frontend chưa deploy; origin chính thức cho task này là http://localhost:8081.** Không cần production Frontend domain để hoàn tất local configuration. Không có remote write hoặc Azure rollout trong task này.

## 1. Thay đổi local đã thực hiện

Frontend tại D:/uninet/UniNet_FE:

- [.env.development](../../../UniNet_FE/.env.development): default development API trỏ Azure, có hậu tố /api. Không chứa secret. Không sửa root .env (fallback cũ), production config hoặc Backend E2E .env.
- [package.json](../../../UniNet_FE/package.json): npm run web và npm run web:azure chạy Azure profile rõ ràng.
- [start-azure-frontend-dev.cjs](../../../UniNet_FE/scripts/start-azure-frontend-dev.cjs): pin API URL và hai web aliases trong child environment; không thay process/user environment hoặc Backend. Không log credentials.
- [start-github-frontend-e2e.cjs](../../../UniNet_FE/scripts/start-github-frontend-e2e.cjs): vẫn pin http://localhost:5239/api; thêm explicit OAuth expoWeb/App e2e để development profile không làm đổi E2E return behavior.
- [Local development guide](../../../UniNet_FE/docs/specs/local-azure-development.md).
- [Configuration/auth fixtures](../../../UniNet_FE/tests/azure-development.test.cjs), [real-bundle browser fixture](../../../UniNet_FE/tests/azure-development-browser-check.cjs).

Không sửa API client, AuthContext/store, refresh, persistence, GitHub OAuth flow code, scoring hoặc UI. API_URL trong config.ts là environment-driven; auth routes dùng /auth/login, GitHub services chỉ thêm /api nếu base chưa có. API base chọn **/api**, nên không có double /api. Hub services bỏ suffix /api trước khi nối /hubs.

Không còn Render/ngrok/local Backend trong requests của Azure profile được kiểm tra. URLs trong explicit E2E launcher và fixtures vẫn được giữ. Web aliases chỉ pin trong Web launcher, không ép native OAuth chuyển từ expoNative sang web.

## 2. Runtime thực tế

Trước thay đổi, listener 8081 là Metro PID **7644**, parent **9940**, command chính xác scripts/start-github-frontend-e2e.cjs. Đã xác minh identity trước khi dừng đúng hai processes này; không dừng Backend.

Sau thay đổi:

| Item | Kết quả |
|---|---|
| Azure FE launcher PID | 30636 |
| Expo/Metro listener PID | 20024 |
| Parent relationship | 20024 → 30636 |
| FE | http://localhost:8081 |
| API | https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/api |
| OAuth/App aliases | web / web |
| Logs | %LOCALAPPDATA%/UniNetAzureFrontendDevelopment/expo-azure.stdout.log và expo-azure.stderr.log |

PIDs là bằng chứng tại read point, không phải giá trị để kill mù sau này. Chạy lại: npm run web:azure từ FE repository. Khi dừng, kiểm tra lại listener/parent/command line trước khi stop. Muốn trở lại local Backend, dừng đúng Expo rồi npm run web:github-e2e; không tự bật Backend hoặc workers.

Browser verification dùng context sạch. Không đọc/copy sessionStorage credentials của browser đang chia sẻ, không dùng E2E session để login Azure. Existing E2E account/session không mặc nhiên hợp lệ trên Neon. User cần đăng nhập đúng account Azure sau khi CORS được rollout.

## 3. Azure fresh read-only verification

App uninet-backend-api, rg-uninet-student; fresh management read và HTTP calls:

| Item | Kết quả |
|---|---|
| Latest/healthy revision | uninet-backend-api--0000003, không đổi |
| /health | 200 |
| Existing secret metadata count | 3 |
| Environment count | 16 |
| Volumes | 0 |
| Worker-off guards | PASS |
| Azure writes/restarts/new revisions | 0 |

Không đọc/ghi business data trong task này. Không thay Neon/JWT/registry, không migrations, không login thật, không OAuth start/complete, webhook delivery, sync, snapshot, Peer, Run hoặc publication.

### CORS

OPTIONS /api/auth/login với Origin http://localhost:8081, requested method POST, headers content-type,authorization:

- HTTP **204**.
- Access-Control-Allow-Origin: **absent**.
- Access-Control-Allow-Methods/Headers: **absent**.
- **CORS BLOCKED**, không xem 204 là PASS.

Runtime không có explicit Cors__Origins__* bindings. Source lấy Cors:Origins cho policies; exact proposed new binding là **Cors__Origins__0=http://localhost:8081**. Không thêm wildcard hoặc origin khác. Fresh preflight phải kiểm tra index 0 vẫn chưa dùng, preserve mọi unrelated settings.

## 4. GitHub callbacks/webhooks

Azure env values đã đúng, không cần rewrite:

- GitHub__CallbackUrl = https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/api/github/oauth/callback
- GitHubApp__CallbackUrl = https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/api/github/app/authorization/callback

Source controller routes cho webhook:

- App: https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/api/webhooks/github/app
- Legacy: https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/api/webhooks/github

Webhook URL là provider destination, không phải return target hay callback. Không có explicit webhook URL setting cần sửa trong Azure env; đây là URL ghép public origin + source route. **Chưa xác minh cấu hình thực tế trong GitHub Developer Settings hoặc delivery.** Không POST webhook để thử và không tuyên bố provider settings đã đúng chỉ vì source route tồn tại. Mutable image/source parity vẫn là gate từ audit D1–D5.

## 5. Return-target contract — service và deployment guard khác nhau

Azure chưa có explicit GitHub__ReturnTargets__web / GitHubApp__ReturnTargets__web bindings. FE profile gửi web; hiện chưa thể hoàn tất OAuth/App flow.

- [GitHubOAuthService](../../UniNet.Application/Services/GitHubOAuthService.cs): ValidateReturnUri chấp nhận configured HTTPS, **HTTP loopback**, hoặc allowlisted mobile scheme. Không dựa vào environment Development để cho HTTP loopback. Source cho phép exact OAuth alias web → http://localhost:8081/github/callback.
- [GitHubAppAuthorizationService](../../UniNet.Application/Services/GitHubAppAuthorizationService.cs): ReturnTarget cũng chấp nhận HTTP loopback trong configured allowlist.
- [GitHubDeploymentReadiness](../../UniNet.API/Services/GitHubDeploymentReadiness.cs): khi GitHubApp Enabled hoặc ValidateDeployment=true, yêu cầu **mọi App return targets HTTPS**. Task này giữ hai flags OFF, không sửa guard hoặc dùng tắt guard để giả full readiness.

Source-compatible loopback env diff nằm trong [pending proposal](./LOCAL_FE_AZURE_PENDING_ENV_20261125.json), **không apply**. App HTTP alias không phải cấu hình full enabled deployment-ready.

Để full App deployment giữ nguyên contract: cần approved HTTPS tunnel tới Expo, start/browse FE từ HTTPS origin đó, allowlist exact HTTPS return target tương ứng. OAuth sessionStorage là origin/tab-scoped: bắt đầu từ localhost rồi chỉ redirect về tunnel sẽ không giữ session/flow. Không tự tạo tunnel, sửa GitHub Settings, bypass HTTPS, dùng wildcard hoặc dùng Azure Backend làm FE return target.

App callback FE hiện chỉ hướng dẫn quay lại Project Settings/revalidate; không giả automatic App completion POST. OAuth callback FE gọi complete bằng flowId account-bound hiện có.

## 6. Exact Azure changes còn cần phê duyệt

[JSON proposal](./LOCAL_FE_AZURE_PENDING_ENV_20261125.json) chứa ba proposed environment bindings, hai callback settings đã đúng và các gates; không chứa credentials hoặc execute logic.

1. CORS local development origin: Cors__Origins__0=http://localhost:8081.
2. OAuth return alias web → http://localhost:8081/github/callback.
3. App loopback alias chỉ phản ánh service contract, không đủ enabled deployment readiness; ưu tiên approved HTTPS tunnel khi triển khai App đầy đủ.

Generic production env planner hiện yêu cầu HTTPS production origin. Không truyền localhost để bypass, không đổi validator production trong task này. Cần review scoped local-development rollout riêng, fresh preflight, global key-ring restart safety và explicit approval trước revision replacement. Local FE work đã hoàn tất độc lập; các gates này chỉ chặn remote feature enablement.

Giữ nguyên blocker [D1–D5](./UNINET_AZURE_D1_D5_PREPARATION_20261125.md): 6 Assessor ciphertexts/4 key IDs dùng global provider; chưa chứng minh container replacement bảo toàn keys. Không reset/giải mã records, không gắn empty ring.

## 7. Tests và giới hạn kết quả

| Nhóm | PASS | FAIL | SKIP | Ghi chú |
|---|---:|---:|---:|---|
| New configuration + actual API-client auth fixtures | 7 | 0 | 0 | Synthetic only |
| Existing GitHub provider auth + project GitHub fixtures | 13 | 0 | 0 | API prefix, identity, ownership, OAuth/session behavior |
| Existing auth route guards, extended check | 4 | 3 | 0 | CompanyShell dependency missing in old VM fixture |
| Existing refresh-token suite, extended check | 0 | 25 | 0 | Old loader attempts src/react-native.ts; mock missing before assertions |
| Real Expo browser checks | 2 | 0 | 0 | Fresh isolated context, all remote writes intercepted |

Node unit fixtures tổng **52 unique cases: 24 PASS / 28 FAIL / 0 SKIP**. Focused changed-path subset: **20 PASS / 0 FAIL / 0 SKIP**, không cộng reruns vào tổng. Hai browser checks tính riêng.

28 failures là baseline fixture incompatibilities: source API/auth/session, Company layout và hai old test files không thay đổi so với git HEAD (git diff --exit-code verified). Không sửa production auth/session để ép fixtures PASS. New tests sử dụng actual unchanged api.ts với explicit mocks: login URL/body/no bearer, failed login không refresh, 401 thật refresh một lần và retry rotated bearer; provider auth regression cũng PASS.

TypeScript **FAIL: 13 existing errors**, cùng locations như trước edits: 12 errors Opportunities screen (icon type/missing styles) và 1 AssessorProfilePosts/CommentModal props. Không sửa TS production source trong task này. JS launchers syntax/load và focused tests PASS. git diff --check cả FE/BE PASS.

Browser dùng actual bundle tại localhost:8081, nhập synthetic credentials, intercept đúng Azure login POST và trả 401 fixture trước network. Xác nhận safe error UI, zero page errors, không có Render/ngrok/local Backend requests. **Không chứng minh live Azure login/token issuance thành công**. Real login/token integration bị CORS chặn, chưa chạy. Không dùng account production hoặc tạo auth sessions trên Neon.

## 8. Kết luận

**LOCAL FE AZURE PROFILE IMPLEMENTED AND RUNNING. LIVE INTEGRATION BLOCKED BY CORS/SAFE ROLLOUT; GITHUB FLOWS NOT ENABLED.**

Không còn chờ production Frontend domain trong giai đoạn local development. Bước tiếp theo là duyệt kế hoạch bảo toàn global Data Protection keys rồi scoped CORS rollout. OAuth/App còn cần credentials, persistence và explicit return-target configuration; callbacks hiện tại không cần sửa.
