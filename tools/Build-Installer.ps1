# .NET 자체 포함 게시물로 현재 사용자용 Windows x64 설치 파일을 만듭니다.
param([string]$Dotnet = 'dotnet', [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '0.9.0')
$ErrorActionPreference = 'Stop'
Push-Location "$PSScriptRoot\.."
try {
    $wix = 'runtime\wix5\wix.exe'
    $ffmpeg = 'runtime\ffmpeg-fixtures-8.1.2\ffmpeg-8.1.2-essentials_build'
    $probe = "$ffmpeg\bin\ffprobe.exe"
    if ((Get-FileHash $probe).Hash -ne 'B49CCC7C6547B141AD5A2F6EC69CC04323D7133D7704D70B331B904C63EECB07') {
        throw 'ffprobe SHA256 불일치'
    }
    if ((& $wix --version) -notlike '5.0.2+*') { throw 'WiX 5.0.2가 필요합니다.' }
    $work = (New-Item -ItemType Directory -Path "test-artifacts\msi-$([guid]::NewGuid().ToString('N').Substring(0,8))").FullName
    $app = "$work\app"
    $name = "MyPhoto-$Version-win-x64.msi"
    & $Dotnet publish src/PhotoLibrary.Desktop -c Release -r win-x64 --self-contained true -o $app "-p:Version=$Version" '-p:MyPhotoInstaller=true' '-p:NuGetLockFilePath=obj/packages.win.lock.json' '-p:VlcWindowsX86Enabled=false' '-p:VlcWindowsArm64Enabled=false' '-p:SatelliteResourceLanguages=ko' '-p:DebugType=None'
    if ($LASTEXITCODE) { throw '자체 포함 게시 실패' }
    $config = (Get-Content "$app\PhotoLibrary.Desktop.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions
    if (!$config.configProperties.'MyPhoto.Installed' -or !$config.includedFrameworks) { throw '설치용 런타임 설정 누락' }
    Copy-Item $probe $app
    $licenses = (New-Item -ItemType Directory "$app\licenses").FullName
    $assets = Get-Content src/PhotoLibrary.Desktop/obj/project.assets.json -Raw | ConvertFrom-Json -AsHashtable
    $packages = @($assets.packageFolders.Keys)[0]
    $runtime = $config.includedFrameworks[0].version
    Copy-Item "$ffmpeg\LICENSE" "$licenses\FFmpeg-GPL.txt"
    Copy-Item "$packages\magick.net-q8-x64\15.0.0\Notice.txt" "$licenses\Magick.NET.txt"
    Copy-Item "$packages\microsoft.netcore.app.runtime.win-x64\$runtime\LICENSE.TXT" "$licenses\dotnet.txt"
    Copy-Item "$packages\microsoft.netcore.app.runtime.win-x64\$runtime\THIRD-PARTY-NOTICES.TXT" $licenses
    Copy-Item "$packages\microsoft.windowsdesktop.app.runtime.win-x64\$runtime\LICENSE" "$licenses\WPF.txt"
    Copy-Item 'docs\windows-installer.md' "$licenses\MyPhoto.txt"

    # 사용자별 설치에서는 디렉터리마다 HKCU 키 경로를 두고 설치한 파일만 제거합니다.
    $files = Get-ChildItem -LiteralPath $app -File -Recurse |
        Where-Object { $_.Name -notmatch '^PhotoLibrary\.Index\.(exe|.*json)$|\.(pdb|lib)$' }
    foreach ($required in 'PhotoLibrary.Desktop.exe','PhotoLibrary.Index.dll','coreclr.dll','e_sqlite3.dll','Magick.Native-Q8-x64.dll','libvlc\win-x64\libvlc.dll','ffprobe.exe') {
        if ("$app\$required" -notin $files.FullName) { throw "필수 파일 누락 $required" }
    }
    $unexpected = $files.FullName -match '\\win-(x86|arm64)\\|\.(sqlite3?|db)(-.*)?$|\.(zip|heic|jpe?g|mov|mp4|avi|mkv|wmv)$'
    if ($unexpected) { throw "설치 범위 외 파일 발견 $unexpected" }
    $dirs = @{ $app = 'INSTALLFOLDER' }
    $xml = @(
        '<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs"><Fragment>'
        foreach ($dir in Get-ChildItem $app -Directory -Recurse | Sort-Object FullName) {
            $dirs[$dir.FullName] = 'Dir' + $dirs.Count
            '<DirectoryRef Id="' + $dirs[$dir.Parent.FullName] + '"><Directory Id="' + $dirs[$dir.FullName] + '" Name="' + $dir.Name + '" /></DirectoryRef>'
        }
        '<ComponentGroup Id="AppFiles">'
        foreach ($path in $dirs.Keys) {
            $relative = [IO.Path]::GetRelativePath($app, $path)
            $id = 'Files_' + ($relative -replace '[^a-zA-Z0-9]', '_')
            $digest = [Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes("MyPhoto/x64/$relative"))
            $guid = [guid]::new([byte[]]$digest[0..15])
            '<Component Id="' + $id + '" Guid="' + $guid + '" Directory="' + $dirs[$path] + '">'
            '<RegistryValue Root="HKCU" Key="Software\MyPhoto\Installer" Name="' + $id + '" Type="integer" Value="1" KeyPath="yes" />'
            '<RemoveFolder Id="' + $id + '" On="uninstall" />'
            foreach ($file in $files.Where({ $_.DirectoryName -eq $path })) {
                $language = if ($file.Name -eq 'e_sqlite3.dll') { ' DefaultLanguage="0"' }
                '<File Source="' + [Security.SecurityElement]::Escape($file.FullName) + '"' + $language + ' />'
            }
            '</Component>'
        }
        '</ComponentGroup></Fragment></Wix>'
    )
    $xml | Set-Content "$work\files.wxs" -Encoding utf8
    & $wix build tools\MyPhoto.wxs "$work\files.wxs" -arch x64 -d "Version=$Version" -d "Payload=$app" -pdbtype none -o "$work\$name"
    if ($LASTEXITCODE) { throw 'MSI 생성 실패' }
    # 전체 사용자 설치를 지원하지 않으므로 해당 안내(ICE91)만 제외합니다.
    & $wix msi validate "$work\$name" -sice ICE91
    if ($LASTEXITCODE) { throw 'MSI 검증 실패' }
    $hash = (Get-FileHash "$work\$name").Hash
    New-Item -ItemType Directory -Force dist | Out-Null
    Copy-Item "$work\$name" dist
    "$hash  $name" | Set-Content "dist\$name.sha256" -Encoding ascii
    Write-Output "dist\$name ($($files.Count) files) SHA256 $hash"
}
finally { Pop-Location }
