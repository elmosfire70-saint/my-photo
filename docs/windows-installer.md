# 내 사진함 0.10 · 개인용 Windows x64

1. 기존 사진함에서 DB를 별도 백업하고 앱을 닫는다. 0.9.1부터는 상단 DB 관리 → DB 백업을 사용한다.
2. dist의 MyPhoto-0.10.2-win-x64.msi를 열어 현재 사용자로 설치한다. 개인용 미서명 파일이다. 출처와 함께 제공된 SHA256을 확인한다.
3. 바탕화면이나 시작 메뉴에서 ‘내 사진함’을 연다. 이전 ‘내 사진함 실행.cmd’는 개발본이다. 같은 DB를 두 앱에서 동시에 사용하지 않는다.
4. 업데이트는 더 높은 버전의 MSI로 진행한다. 제거는 Windows 설정 → 앱 → 설치된 앱 → 내 사진함에서 한다.

프로그램은 %LOCALAPPDATA%\Programs\MyPhoto에 설치한다. 기존 %LOCALAPPDATA%\MyPhoto 아래 사진함 DB·복원 설정·지도 캐시와 별도 백업, 원본 파일은 설치·제거 대상이 아니다. 설치본에 .NET 10과 x64 영상 재생 모듈, 영상 정보용 ffprobe를 포함한다. 지도 배경은 기존처럼 인터넷 연결이 필요하다.

새 한국 행정구역 후보 분석만 별도 도구가 필요하다. 이미 구축한 이 PC의 신뢰하는 분석 환경을 연결하려면 Windows 사용자 환경 변수 MYPHOTO_SGIS_ROOT를 프로젝트 루트로 지정한 뒤 앱을 다시 연다. 해당 폴더의 runtime/geo-audit/Scripts/python.exe와 tools/probe_sgis_regions.py가 실행되며 .cache/korea-boundaries/sgis-20250630.zip을 읽는다. 다른 사람이 수정할 수 있는 경로는 지정하지 않는다. 미설정 시 기존 지역 검색과 GPS 지도는 계속 사용 가능하다.

## 개인용 구성 출처

- .NET/WPF, Microsoft.Data.Sqlite, SQLitePCLRaw, MetadataExtractor, XmpCore, Magick.NET, LibVLCSharp.WPF와 VideoLAN.LibVLC.Windows는 프로젝트 NuGet 고정 버전을 사용한다. https://www.nuget.org/ 및 https://www.videolan.org/vlc/libvlc.html 참고.
- ffprobe 8.1.2 essentials는 https://www.gyan.dev/ffmpeg/builds/ 빌드다. https://ffmpeg.org/download.html 및 동봉한 라이선스를 참고한다. 외부 재배포와 서명은 검토 대상이다.

## 빌드

PowerShell 7, .NET 10 SDK, docs/iphone-media.md의 고정 Gyan 빌드를 준비하고 프로젝트 루트에서 실행한다.

    dotnet tool install wix --version 5.0.2 --tool-path runtime/wix5
    ./tools/Build-Installer.ps1 -Version 0.10.2

SDK 경로는 -Dotnet으로 지정한다. 배포할 때마다 -Version으로 세 자리 버전을 올린다. 산출물은 dist, 중간 파일은 test-artifacts에만 둔다.
