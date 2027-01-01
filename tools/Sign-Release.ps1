#Requires -Version 7.2
# Only the public verification key belongs in the repository. The matching
# private key stays in the publisher's Windows key store.
param([switch]$Initialize,[switch]$WithNotes)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$publicFile=Join-Path $root 'SimpleFans\UpdateKey.txt'
$name='mitchellcirey.SimpleFans.Release.v1'
$provider=[Security.Cryptography.CngProvider]::MicrosoftSoftwareKeyStorageProvider
if (![Security.Cryptography.CngKey]::Exists($name,$provider)) {
    if(!$Initialize -or (Test-Path -LiteralPath $publicFile)){throw 'Use the original Windows account that signs Simple Fans updates.'}
    $options=[Security.Cryptography.CngKeyCreationParameters]::new()
    $options.Provider=$provider
    $options.KeyUsage=[Security.Cryptography.CngKeyUsages]::Signing
    $options.ExportPolicy=[Security.Cryptography.CngExportPolicies]::None
    $key=[Security.Cryptography.CngKey]::Create([Security.Cryptography.CngAlgorithm]::ECDsaP256,$name,$options)
} else {
    $key=[Security.Cryptography.CngKey]::Open($name,$provider)
}
$signer=[Security.Cryptography.ECDsaCng]::new($key)
try {
    $public=[Convert]::ToBase64String($signer.ExportSubjectPublicKeyInfo())
    if ($Initialize -and !(Test-Path -LiteralPath $publicFile)) {
        Set-Content -LiteralPath $publicFile -Value $public -Encoding ascii
    }
    if ((Get-Content -LiteralPath $publicFile -Raw).Trim() -cne $public) {throw 'Wrong release key.'}
    if ($Initialize) {Write-Output 'Windows signing key and public key are ready.';return}
    $exe=Get-Item -LiteralPath (Join-Path $root 'out\SimpleFans.exe')
    $setup=Get-Item -LiteralPath (Join-Path $root 'out\SetUpSimpleFans.exe')
    $v=$exe.VersionInfo.FileVersionRaw
    if($v -ne $setup.VersionInfo.FileVersionRaw -or $v.Revision -ne 0){throw 'Build matching versions of the app and setup first.'}
    $tag='v'+$v.ToString(3)
    $appHash=(Get-FileHash -LiteralPath $exe.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    $setupHash=(Get-FileHash -LiteralPath $setup.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    $payload=@('mitchellcirey/SimpleFans/1',$tag,"SimpleFans.exe $($exe.Length) $appHash","SetUpSimpleFans.exe $($setup.Length) $setupHash") -join [char]10
    $signature=$signer.SignData([Text.Encoding]::ASCII.GetBytes($payload),[Security.Cryptography.HashAlgorithmName]::SHA256,
      [Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)
    if($WithNotes) {
        $notes=Join-Path $root "docs/releases/$($v.ToString(3)).md"
        $body=(Get-Content -LiteralPath $notes -Raw -Encoding utf8).Trim()
        if(!$body.StartsWith('## ')){throw 'Expected release notes starting with a section heading.'}
        Write-Output ($body+[Environment]::NewLine)
    }
    Write-Output "<!-- SimpleFans-v1 $([Convert]::ToBase64String($signature)) -->"
}
finally {
    $signer.Dispose()
    $key.Dispose()
}
