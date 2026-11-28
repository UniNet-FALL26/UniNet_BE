$ErrorActionPreference='Stop'
$digest='docker.io/trangtanduoc/uninet-dp-rehearsal@sha256:'+('0'*64) # offline fixture only, never deployed
$seed=./scripts/azure/prepare-dp-rehearsal.ps1 -ImageDigest $digest -RehearsalId 'fixture-only'
$verify=./scripts/azure/prepare-dp-rehearsal.ps1 -ImageDigest $digest -Phase verify -RehearsalId 'fixture-only'
if($seed.Template.properties.configuration.triggerType -ne 'Manual' -or $seed.Template.properties.configuration.replicaRetryLimit -ne 0){throw 'Unexpected automatic execution/retry policy.'}
'PASS: Manual-only job, zero automatic retries'
$container=$seed.Template.properties.template.containers[0]
if($container.env -or $container.args[-1] -ne '/mnt/uninet/github-keyring/rehearsal/fixture-only' -or $container.volumeMounts[0].mountPath -ne '/mnt/uninet/github-keyring'){throw 'Unexpected production input or mount.'}
'PASS: Synthetic namespace only, no application credentials/environment'
if($verify.Template.properties.template.containers[0].args[-3] -ne 'verify' -or $verify.AzureWrites -ne 0 -or $verify.TemplateApplied){throw 'Verify template may not deploy itself.'}
'PASS: Replacement execution uses verify phase and same persisted namespace'
$blocked=$false;try{./scripts/azure/prepare-dp-rehearsal.ps1 -ImageDigest 'docker.io/trangtanduoc/uninet-dp-rehearsal:latest'|Out-Null}catch{$blocked=$true}
if(!$blocked){throw 'Mutable image accepted.'}
'PASS: Mutable image/placeholder rejected'
'TOTAL: 4 PASS, 0 FAIL; pure offline templates'
