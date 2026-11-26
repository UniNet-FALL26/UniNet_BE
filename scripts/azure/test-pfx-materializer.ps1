$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$folder=Join-Path ([IO.Path]::GetTempPath()) ('uninet-pfx-fixture-'+[Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($folder)
$rsa=[Security.Cryptography.RSA]::Create(2048)
$request=[Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=UniNet Synthetic PFX Fixture',$rsa,
    [Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)
$cert=$request.CreateSelfSigned([DateTimeOffset]::UtcNow.AddMinutes(-1),[DateTimeOffset]::UtcNow.AddDays(1))
$password=[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
$pfx=$cert.Export([Security.Cryptography.X509Certificates.X509ContentType]::Pfx,$password)
$checks=@(
    'sh /tools/materialize-github-pfx.sh /fixture/input.b64 /tmp/private-test/cert.pfx && cmp -s /fixture/expected.pfx /tmp/private-test/cert.pfx && test "$(stat -c %a /tmp/private-test/cert.pfx)" = 600 && test "$(stat -c %a /tmp/private-test)" = 700',
    'sh /tools/materialize-github-pfx.sh /fixture/input.b64 /tmp/private-test/cert.pfx && sh /tools/materialize-github-pfx.sh /fixture/input.b64 /tmp/private-test/cert.pfx',
    'mkdir -m 700 /tmp/private-test; printf different > /tmp/private-test/cert.pfx; ! sh /tools/materialize-github-pfx.sh /fixture/input.b64 /tmp/private-test/cert.pfx 2>/dev/null && test "$(cat /tmp/private-test/cert.pfx)" = different',
    '! sh /tools/materialize-github-pfx.sh /fixture/bad.b64 /tmp/private-test/cert.pfx 2>/dev/null && test ! -e /tmp/private-test/cert.pfx',
    'mkdir -m 700 /tmp/private-test; ln -s /tmp/untouched /tmp/private-test/cert.pfx; ! sh /tools/materialize-github-pfx.sh /fixture/input.b64 /tmp/private-test/cert.pfx 2>/dev/null && test ! -e /tmp/untouched'
)
try{
    [IO.File]::WriteAllBytes((Join-Path $folder 'expected.pfx'),$pfx)
    [IO.File]::WriteAllText((Join-Path $folder 'input.b64'),[Convert]::ToBase64String($pfx))
    [IO.File]::WriteAllText((Join-Path $folder 'bad.b64'),'not valid base64!')
    $passed=0
    foreach($check in $checks){
        $output=(& docker run --rm --network none --user 1654:1654 --entrypoint /bin/sh --mount ("type=bind,source="+$PSScriptRoot+",target=/tools,readonly") --mount ("type=bind,source="+$folder+",target=/fixture,readonly") postgres:16 -c $check 2>&1|Out-String)
        if($LASTEXITCODE -ne 0){throw 'Linux materializer fixture failed; output omitted.'}
        $passed++;"PASS: Linux non-root materializer fixture $passed"
    }
    "TOTAL: $passed PASS, 0 FAIL; synthetic certificate only; no network or production key material"
}finally{
    $cert.Dispose();$rsa.Dispose();$password=$null
    foreach($name in @('expected.pfx','input.b64','bad.b64')){if(Test-Path -LiteralPath (Join-Path $folder $name)){Remove-Item -LiteralPath (Join-Path $folder $name)}}
    Remove-Item -LiteralPath $folder
}
