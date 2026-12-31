param(
    [string]$Build=(Join-Path $PSScriptRoot '..\build'),
    [string]$Tests=''
)
$ErrorActionPreference='Stop'
$desktop=Join-Path $PSScriptRoot 'pc'
$res=Join-Path $PSScriptRoot 'android\res\drawable-nodpi'
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$qr="$desktop\vendor\QRCoder.dll"
if((Get-FileHash -LiteralPath $qr).Hash -ne 'EBE6FE6FAA6A639751EB4BF732CC1C2C625B84AFE7DFF30677225C45088A4FFE'){throw '请检查 QRCoder 1.10.0 文件'}
$bin="$Build\stage\声渡.exe"
$target=@('/target:winexe','/main:ShengDu.Program')
$code=@(Get-ChildItem -LiteralPath $desktop -File -Filter '*.cs' | Select-Object -ExpandProperty FullName)
if($Tests){
    $code+=$Tests
    $bin=Join-Path (Split-Path $Tests) 'ViewCheck.exe'
    $target=@('/target:exe','/main:ShengDu.ViewCheck')
}
& "$fx\csc.exe" /nologo /codepage:65001 /unsafe /optimize+ /platform:x64 /warn:4 "/out:$bin" @target "/win32manifest:$desktop\desktop.manifest" "/win32icon:$desktop\brand.ico" /r:System.Security.dll /r:System.Xaml.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll "/r:$fx\WPF\PresentationCore.dll" "/r:$fx\WPF\PresentationFramework.dll" "/r:$fx\WPF\WindowsBase.dll" "/r:$qr" "/resource:$desktop\Main.xaml,Main.xaml" "/resource:$res\devices.png,devices.png" "/resource:$res\brand.png,brand.png" "/resource:$desktop\brand.ico,brand.ico" "/resource:$qr,qr.dll" "/resource:$desktop\vendor\LICENSE.txt,qr-license.txt" "/resource:$Build\stage\声渡.apk,app.apk" $code
if($LASTEXITCODE){throw '接收端编译失败'}
Get-Item -LiteralPath $bin | Select-Object Name,Length,LastWriteTime | Format-Table
