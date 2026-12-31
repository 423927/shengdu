param(
    [string]$Sdk = $env:ANDROID_HOME,
    [string]$Jdk = $env:JAVA_HOME,
    [string]$Signing = (Join-Path $PSScriptRoot '..\signing'),
    [string]$Build = (Join-Path $PSScriptRoot '..\build')
)
$ErrorActionPreference='Stop'
function Invoke-CheckedTool([string]$File,[string[]]$Params) {
    & $File @Params
    if($LASTEXITCODE -ne 0){throw "构建失败 $File ($LASTEXITCODE)"}
}
if(!$Sdk -or !$Jdk){throw '请设置 ANDROID_HOME 和 JAVA_HOME，或传入 -Sdk 和 -Jdk'}
$platform = @('platforms/android-35','platforms/android-35-ext15','android-35-ext15') |
    Where-Object {Test-Path -LiteralPath "$Sdk/$_/android.jar"} | Select-Object -First 1
$toolDir = @('build-tools/35.0.0','build-tools/35.0.1','android-15') |
    Where-Object {Test-Path -LiteralPath "$Sdk/$_/aapt2.exe"} | Select-Object -First 1
if(!$platform -or !$toolDir){throw '请安装 Android SDK Platform 35 和 Build Tools 35.0.0'}
Add-Type -AssemblyName System.Security
Add-Type -AssemblyName System.IO.Compression.FileSystem
$job=Join-Path $Build ('apk-'+[guid]::NewGuid().ToString('N').Substring(0,8))
$project=Join-Path $PSScriptRoot 'android'
New-Item -ItemType Directory -Force -Path $Signing,$job,"$job\classes","$job\dex","$Build\stage" | Out-Null
$ks=Join-Path $Signing 'shengdu.p12'
$wrapped=Join-Path $Signing 'local.bin'
$scope=[System.Security.Cryptography.DataProtectionScope]::CurrentUser
if(Test-Path -LiteralPath $wrapped) {
    $bytes=[Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($wrapped),$null,$scope)
} else {
    if(Test-Path -LiteralPath $ks){throw '缺少签名资料'}
    $bytes=[byte[]]::new(24)
    $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
    try{$rng.GetBytes($bytes)}finally{$rng.Dispose()}
    [IO.File]::WriteAllBytes($wrapped,[Security.Cryptography.ProtectedData]::Protect($bytes,$null,$scope))
}
$env:SHENGDU_SIGN=[Convert]::ToBase64String($bytes)
$drives=@()
try {
    foreach($pair in @(@('R:',$project),@('S:',$Sdk),@('T:',$job))){
        if(Test-Path ($pair[0]+'\')){throw "当前已占用临时盘符 $($pair[0])"}
        Invoke-CheckedTool subst.exe @($pair[0],(Resolve-Path -LiteralPath $pair[1]).Path)
        $drives+=$pair[0]
    }
    $android="S:/$platform/android.jar"
    $tools="S:/$toolDir"
    Invoke-CheckedTool "$tools/aapt2.exe" @('compile','--dir','R:/res','-o','T:/resources.zip')
    Invoke-CheckedTool "$tools/aapt2.exe" @('link','-I',$android,'--java','T:/gen','--manifest','R:/AndroidManifest.xml','-o','T:/unsigned.apk','T:/resources.zip')
    Invoke-CheckedTool "$Jdk/bin/javac.exe" @('--release','8','-Xlint:-options','-encoding','UTF-8','-classpath',$android,'-d','T:/classes','R:/src/cn/shengdu/audio/*.java','T:/gen/cn/shengdu/audio/R.java')
    [IO.Compression.ZipFile]::CreateFromDirectory('T:\classes','T:\classes.jar')
    Invoke-CheckedTool "$Jdk/bin/java.exe" @('-cp',"$tools/lib/d8.jar",'com.android.tools.r8.D8','--min-api','29','--lib',$android,'--output','T:/dex','T:/classes.jar')
    $zip=[IO.Compression.ZipFile]::Open('T:/unsigned.apk',[IO.Compression.ZipArchiveMode]::Update)
    try{[void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,'T:/dex/classes.dex','classes.dex')}finally{$zip.Dispose()}
    Invoke-CheckedTool "$tools/zipalign.exe" @('-f','4','T:/unsigned.apk','T:/aligned.apk')
    if(!(Test-Path -LiteralPath $ks)){
        Invoke-CheckedTool "$Jdk/bin/keytool.exe" @('-genkeypair','-storetype','PKCS12','-keystore',$ks,'-alias','shengdu','-keyalg','RSA','-keysize','3072','-validity','10000','-dname','CN=ShengDu','-storepass:env','SHENGDU_SIGN','-keypass:env','SHENGDU_SIGN')
    }
    Invoke-CheckedTool "$Jdk/bin/java.exe" @('-jar',"$tools/lib/apksigner.jar",'sign','--ks',$ks,'--ks-key-alias','shengdu','--ks-pass','env:SHENGDU_SIGN','--v4-signing-enabled','false','--out','T:/shengdu.apk','T:/aligned.apk')
    Invoke-CheckedTool "$Jdk/bin/java.exe" @('-jar',"$tools/lib/apksigner.jar",'verify','--verbose','T:/shengdu.apk')
    Copy-Item -LiteralPath "$job\shengdu.apk" -Destination "$Build\stage\声渡.apk" -Force
} finally {
    Remove-Item Env:SHENGDU_SIGN -ErrorAction SilentlyContinue
    foreach($drive in $drives){& subst.exe $drive /D}
}
