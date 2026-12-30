# One self-signed developer certificate (CN=Eliel), created once, kept only in the VM.
$d = 'C:\meulab-lumia640\signing'
$p = Join-Path $d 'MeuLab_Dev.pfx'
if (!(Test-Path $p)) {
    New-Item -ItemType Directory -Force $d | Out-Null
    $c = New-SelfSignedCertificate -Type Custom -Subject 'CN=Eliel' -KeyUsage DigitalSignature `
        -FriendlyName 'MeuLab Dev' -CertStoreLocation Cert:\CurrentUser\My -NotAfter (Get-Date).AddYears(10) `
        -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
    [IO.File]::WriteAllBytes($p, $c.Export('Pfx'))
    [IO.File]::WriteAllBytes((Join-Path $d 'MeuLab_Dev.cer'), $c.Export('Cert'))
    Remove-Item (Join-Path Cert:\CurrentUser\My $c.Thumbprint)
    'certificate created'
}
