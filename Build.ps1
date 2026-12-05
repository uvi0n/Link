
param([switch]$Test,[string]$OutputDirectory = (Join-Path $PSScriptRoot 'out'))
$ErrorActionPreference='Stop'
$d=$PSScriptRoot
$out=[IO.Path]::GetFullPath($OutputDirectory)
[void][IO.Directory]::CreateDirectory($out)
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$ico=Join-Path $d 'Linc.ico'
$symbols=@()
if(Test-Path -LiteralPath $ico){$symbols+=('/win32icon:'+$ico)}
$themeArg='/resource:'+(Join-Path $d 'Themes.xaml')+',Linc.Themes.xaml'
& "$fx\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /out:"$out\Linc.exe" /win32manifest:"$d\Linc.manifest" $themeArg /reference:"$fx\WPF\PresentationFramework.dll" /reference:"$fx\WPF\PresentationCore.dll" /reference:"$fx\WPF\WindowsBase.dll" /reference:"$fx\System.Xaml.dll" /reference:"$fx\System.Drawing.dll" /reference:"$fx\System.Windows.Forms.dll" @symbols "$d\Linc.cs" "$d\Wire.cs" "$d\RemoteIo.cs" "$d\Tests.cs"
if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
if($Test){
 $f=Join-Path $out 'test.txt'
 $p=Start-Process -FilePath "$out\Linc.exe" -ArgumentList @('--self-test',('"'+$f+'"')) -WindowStyle Hidden -PassThru
 if(!$p.WaitForExit(45000)){Stop-Process -Id $p.Id;throw 'Linc self-test timed out'}
 if(Test-Path -LiteralPath $f){Get-Content -LiteralPath $f}
 exit $p.ExitCode
}
