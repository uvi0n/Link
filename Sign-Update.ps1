param([Parameter(Mandatory=$true)][string]$Executable, [Parameter(Mandatory=$true)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$exe=(Get-Item -LiteralPath $Executable).FullName
if((Split-Path -Leaf $exe) -cne 'Link.exe'){throw 'Only Link.exe is supported'}
$ve=[Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
if($ve.ProductName -cne 'Link'){throw 'Executable product is not Link'}
$out=[IO.Path]::GetFullPath($OutputDirectory)
[void][IO.Directory]::CreateDirectory($out)
$version=[Version]::new($ve.FileMajorPart,$ve.FileMinorPart,$ve.FileBuildPart,$ve.FilePrivatePart)
$hash=(Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
$manifest=[Text.Encoding]::ASCII.GetBytes("link-update-v1"+[char]10+$version.ToString()+[char]10+$hash+[char]10)
$key=[Security.Cryptography.CngKey]::Open('uvi0n.Link.ReleaseSigning.v1',[Security.Cryptography.CngProvider]::MicrosoftSoftwareKeyStorageProvider)
try{
 $rsa=[Security.Cryptography.RSACng]::new($key)
 if($key.KeySize -ne 3072 -or $key.ExportPolicy -ne [Security.Cryptography.CngExportPolicies]::None -or [Convert]::ToBase64String($rsa.ExportParameters($false).Modulus) -cne 'yaBnxBU1/ghPt3q0GWrUa7lsM+2MF5l99mfPLkLL5c3qdSImM3kgK2r6PEs7vaQVca+iPCGBds6LqtxDX1jTVgbZ74OCaUBnT5AMwDzW7LB0I7qNfIFlTd/uXBgpOqWOgnT2RYA6Z1Q7JS6r5djTwHUX9TzsMsoSJ7fi1aJ5503SkRyDCcpHLyib46ATFet76d70LYH9Y5HWJIkrBPGFVHZKNTAlWutqkUQwTO6db9IcZebcuBcRnbNTo2U6sZ7YXUu+rvFQx8hMH+t1aC0Uu8ozNqMffVaftVUcq062DxKeomvpVTEFmXPOdUAh4JrNuPGHj0clZLo6TSRXynB5k310RFDbSDhFjAj/W/DBP0fMT1Yw9TwEn7NDEO/rVRhfSR85wzcIPPPYJYhGeqI9es6lyUxdZeeIr3IpJ6wrUR6XJ2KEpwlQNxYi9G+6N8HC/dkMbEnvipaTqxJDzA5FrKSTMMJmgdNhkc65uwd72FZOPkA0zLf7C/HvOUhdyWll'){throw 'Wrong release signing key'}
 $signature=$rsa.SignData($manifest,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)
 if($signature.Length -ne 384){throw 'Wrong signing key length'}
 [IO.File]::WriteAllBytes((Join-Path $out 'link-update.txt'),$manifest)
 [IO.File]::WriteAllBytes((Join-Path $out 'link-update.sig'),$signature)
 [IO.File]::Copy($exe,(Join-Path $out 'Link-update.exe'),$true)
}finally{if($rsa){$rsa.Dispose()};$key.Dispose()}