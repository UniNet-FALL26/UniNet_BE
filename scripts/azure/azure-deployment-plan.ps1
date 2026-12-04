# Pure plan/binding helpers. No network, files or secret values are returned.
function Assert-UniNetHttpsOrigin([string]$Value){
    $uri=$null
    if(![Uri]::TryCreate($Value,[UriKind]::Absolute,[ref]$uri) -or $uri.Scheme -ne 'https' -or $uri.IsLoopback -or
        $uri.UserInfo -or $uri.Query -or $uri.Fragment -or $uri.AbsolutePath -ne '/' -or $uri.Host.Contains('*')){
        throw 'An explicit production HTTPS origin is required.'
    }
    return $uri.GetLeftPart([UriPartial]::Authority)
}
function New-UniNetGroupPlan {
    param([ValidateSet('Cloudinary','Cors','CorsLocalDevelopment','ReturnTargets','Gemini','Payments','LiveKit')][string]$Group,
        $App,$LocalValues,[string]$SecretVersion='20261125',[string]$FrontendOrigin,[string]$OAuthReturnUrl,
        [string]$AppReturnUrl,[string]$PaymentReturnUrl,[string]$PaymentCancelUrl)
    if($SecretVersion -notmatch '^[a-z0-9-]{1,20}$'){throw 'Invalid deployment secret version.'}
    $secrets=@();$plain=[ordered]@{};$blockers=[Collections.Generic.List[string]]::new();$origin=$null
    $sources=switch($Group){
        Cloudinary {@('Cloudinary__CloudName','Cloudinary__ApiKey','Cloudinary__ApiSecret')}
        Gemini {@('Gemini__ApiKey')}
        Payments {@('PayOS__ClientId','PayOS__ApiKey','PayOS__ChecksumKey')}
        LiveKit {@('LiveKit__ApiKey','LiveKit__ApiSecret')}
        default {@()}
    }
    foreach($source in $sources){
        $fallback=switch($source){
            'PayOS__ClientId'{'PAYOS_CLIENT_ID'} 'PayOS__ApiKey'{'PAYOS_API_KEY'} 'PayOS__ChecksumKey'{'PAYOS_CHECKSUM_KEY'}
            'LiveKit__ApiKey'{'LIVEKIT_API_KEY'} 'LiveKit__ApiSecret'{'LIVEKIT_API_SECRET'} default{$source}
        }
        $resolved=if($LocalValues[$source]){$source}else{$fallback}
        if([string]::IsNullOrWhiteSpace([string]$LocalValues[$resolved])){$blockers.Add('Missing local setting: '+$source)}
        $name=('uninet-'+$source.Replace('__','-').ToLowerInvariant()+'-'+$SecretVersion)
        if($name.Length -gt 253){throw 'Secret name too long.'}
        $secrets += [pscustomobject]@{EnvironmentVariable=$source;SourceVariable=$resolved;SecretName=$name}
    }
    if($Group -in @('Cors','ReturnTargets')){
        if(!$FrontendOrigin){$blockers.Add('Production Frontend origin not confirmed.')}
        else{$origin=Assert-UniNetHttpsOrigin $FrontendOrigin}
    }
    if($Group -eq 'Cors' -and $origin){
        $origins=@($App.properties.template.containers[0].env|Where-Object name -Match '^Cors__Origins__\d+$')
        if(@($origins|Where-Object {$_.secretRef}).Count){$blockers.Add('CORS secret-backed array requires separate review.')}
        elseif(!@($origins|Where-Object {$_.value -eq $origin}).Count){
            $index=if($origins.Count){1+($origins|ForEach-Object {[int]($_.name.Split('__')[-1])}|Measure-Object -Maximum).Maximum}else{0}
            $plain['Cors__Origins__'+$index]=$origin
        }
    }
    if($Group -eq 'CorsLocalDevelopment'){
        # Explicit approved development use case; production HTTPS validation stays unchanged.
        if($FrontendOrigin -and $FrontendOrigin -cne 'http://localhost:8081'){
            throw 'Local development scope permits exactly http://localhost:8081.'
        }
        $entries=@($App.properties.template.containers[0].env|Where-Object name -eq 'Cors__Origins__0')
        if($entries.Count -gt 1 -or ($entries.Count -eq 1 -and ($entries[0].secretRef -or $entries[0].value -cne 'http://localhost:8081'))){
            $blockers.Add('Cors__Origins__0 already has another binding; do not overwrite.')
        }elseif(!$entries.Count){$plain['Cors__Origins__0']='http://localhost:8081'}
    }
    if($Group -eq 'ReturnTargets'){
        foreach($pair in @(@('GitHub__ReturnTargets__web',$OAuthReturnUrl),@('GitHubApp__ReturnTargets__web',$AppReturnUrl))){
            $uri=$null
            if(!$pair[1] -or ![Uri]::TryCreate($pair[1],[UriKind]::Absolute,[ref]$uri) -or $uri.Scheme -ne 'https' -or $uri.UserInfo -or $uri.Query -or $uri.Fragment -or !$origin -or $uri.GetLeftPart([UriPartial]::Authority) -ne $origin){
                $blockers.Add('Explicit same-origin HTTPS destination required: '+$pair[0])
            }else{$plain[$pair[0]]=$uri.AbsoluteUri}
        }
    }
    if($Group -eq 'Payments'){
        foreach($pair in @(@('Payments__ReturnUrl',$PaymentReturnUrl),@('Payments__CancelUrl',$PaymentCancelUrl))){
            $uri=$null
            if(!$pair[1] -or ![Uri]::TryCreate($pair[1],[UriKind]::Absolute,[ref]$uri) -or $uri.Scheme -ne 'https' -or $uri.IsLoopback -or $uri.UserInfo -or $uri.Query -or $uri.Fragment){
                $blockers.Add('Confirmed production HTTPS URL required: '+$pair[0])
            }else{$plain[$pair[0]]=$uri.AbsoluteUri}
        }
    }
    if($Group -eq 'Gemini'){
        foreach($name in @('Gemini__Model','Gemini__PortraitModel')){if($LocalValues[$name]){$plain[$name]=$LocalValues[$name]}}
    }
    if($Group -eq 'LiveKit'){
        $url=if($LocalValues['LiveKit__Url']){$LocalValues['LiveKit__Url']}else{$LocalValues['LIVEKIT_URL']}
        $uri=$null
        if(!$url -or ![Uri]::TryCreate($url,[UriKind]::Absolute,[ref]$uri) -or $uri.Scheme -notin @('wss','https') -or $uri.IsLoopback -or $uri.UserInfo){
            $blockers.Add('Verified production LiveKit URL required.')
        }else{$plain['LiveKit__Url']=$url}
    }
    $bindings=[ordered]@{}
    foreach($secret in $secrets){$bindings[$secret.EnvironmentVariable]=[pscustomobject]@{name=$secret.EnvironmentVariable;secretRef=$secret.SecretName}}
    foreach($name in $plain.Keys){
        $old=@($App.properties.template.containers[0].env|Where-Object name -eq $name)
        if($old.Count -ne 1 -or $old[0].secretRef -or $old[0].value -ne $plain[$name]){$bindings[$name]=[pscustomobject]@{name=$name;value=$plain[$name]}}
    }
    if(@($bindings.Keys|Where-Object {$_ -match '^(ConnectionStrings|Jwt|BackgroundWorkers|GitHubSync|AssessorOnboarding|VerificationWorker)__' -or $_ -in @('GitHubApp__Enabled','GitHubApp__ValidateDeployment')}).Count){
        throw 'Plan attempts to change a protected binding.'
    }
    return [pscustomobject]@{Group=$Group;Ready=($blockers.Count -eq 0);Blockers=@($blockers);Secrets=$secrets;Bindings=$bindings;
        CanStageSecretsWithoutRestart=($secrets.Count -gt 0);GitHubDataProtectionChanged=$false;WorkersChanged=$false}
}
function Merge-UniNetSecretValues($Existing,$Plan,$LocalValues){
    $merged=[Collections.Generic.List[object]]::new()
    foreach($secret in $Existing){$merged.Add($secret)}
    foreach($secret in $Plan.Secrets){
        $value=[string]$LocalValues[$secret.SourceVariable]
        if(!$value){throw 'Required approved secret source missing.'}
        $match=@($Existing|Where-Object name -eq $secret.SecretName)
        if($match.Count){
            if($match.Count -ne 1 -or $match[0].keyVaultUrl -or $match[0].value -cne $value){
                throw 'New-version secret name already exists with different content; choose a new approved version.'
            }
        }else{$merged.Add([pscustomobject]@{name=$secret.SecretName;value=$value})}
    }
    # PRIVATE return object, caller must never render or save it.
    return @($merged)
}
function Assert-UniNetRestartProof($Proof,[string]$Revision){
    if(!$Proof -or !$Proof.Verified -or $Proof.BaselineRevision -ne $Revision -or
        $Proof.Kind -notin @('VerifiedPersistentGlobalRing','VerifiedBackupAndRestoreRehearsal','NoExistingProtectedValues')){
        throw 'Binding rollout blocked: current global Data Protection restart safety has not been demonstrated.'
    }
}
