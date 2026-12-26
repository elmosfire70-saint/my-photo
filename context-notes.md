# 결정 기록

## VLC 연속 재생

0.10.2에서 VLC 통계 손실과 탐색·종료·변환기 로그는 별개다. 로그를 차단하거나 통계를 초기화하여 통과시키지 않는다.

--playback-test test-artifacts/probe-soak103 avc-long103.mp4 통과. RTX 3060 D3D11VA, 605초 합성 H.264/AAC(MP4) 3840×2160, 1초 예열 후 600초 재생. 35,906장 표시, 59.84fps, VLC 누적 손실 0장, CPU 누적 120.31초, 30초 간격 전용 메모리 367~380MiB, 오디오 버퍼 누적 28,243개. 탐색 없이 종료하면 썸네일 오류만 1회 기록됐다. 시험용 대용량 합성본과 복사본은 검증 후 정리했다.

gl,any 및 glwin32 지정 시 여전히 direct3d11의 썸네일 오류가 났다. --iphone-test에서 작은 HEVC 변환기 실패 3회가 계속 기록됐다. GPU 영상 뒤로 이동 시 Stop/Play로 재시작하면 시간 변환 오류 대신 기존 누적 통계 기준 탐색 검사가 시간 초과하고 썸네일 오류도 증가했다. 해당 실험은 제외했다. 실제 재생 경로는 0.10.2 그대로이며 3가지 로그 모두 미해결이다.

## 4K H.264와 VLC 잔여 오류

0.10.1의 H.264는 소프트웨어로만 디코딩했다. 기존 통과 조건인 2% 손실을 허용하지 않고, 표시량·오디오와 GPU 사용 여부도 따로 확인한다.

RTX 3060에서 기존 30fps 재검사 두 번은 손실 0장이었으나 GPU 미사용이었다. H.264 가속 시 30fps CPU 누적 시간은 9.05·7.83초에서 3.80·4.02초로 감소했다. 60fps 시험에서 가속만 켜면 3장 손실, 파일별 no-drop-late-frames는 2·3장 손실, VLC 엔진 설정은 두 번 모두 0장이었다. nvidia-smi dmon과 VLC D3D11VA 로그를 함께 확인했다. avformat 강제 지정은 탐색 시 기준 시계 오류가 발생해 사용하지 않는다.

최종 Release --playback-test test-artifacts/probe-f102a avc60.mp4, probe-f102b uhd30.mp4, probe-f102c uhd60.mov 모두 통과. 순서대로 9초 표시율 59.94·30.06·59.93fps, 시작부터 측정 종료까지 VLC 누적 손실 0장, 프로세스 CPU 3.16·3.17·4.02초였다. 드래그 중간 위치로 이동하던 검사는 수정 전 실패하고 수정 후 통과했다. 드래그 종료 후 한 번만 탐색한다. 개별 탐색 시 Timestamp conversion failed, 종료 시 SetThumbNailClip, 작은 HEVC에서 변환기 탐색 로그는 남는다. 출력 지연이나 장시간 실사용 무손실을 보증하지 않는다.

--slideshow-test test-artifacts/mix-slideshow-v102 및 게시 실행 파일의 --iphone-test test-artifacts/mix-iphone-v102pub test-artifacts/iphone-media-final 통과. 0.10.2 MSI WiX 검증 성공, e_sqlite3.dll의 기존 WIX1101 경고, SHA256 대조 일치. 설치는 실행하지 않았다.

## VLC 오류 및 4K

정상 영상과 의도적으로 손상시킨 입력의 로그를 분리한다. 기존 WPF 소프트웨어 렌더링은 유지한다. 실측 표시는 VLC 통계 기준으로 모니터 실측과 구분한다.

기존 전체 화면에서 합성 UHD HEVC Main10 60fps와 H.264 30fps를 1초 예열 후 9초씩 측정했다. 각각 540·270장, 손실 0장, CPU 누적 23.11·8.06초였다. 소프트웨어 재생도 이 조건에서 끊김은 재현하지 못했다. RTX 3060 D3D11VA 사용 시 첫 비교에서 CPU 4.41·3.39초, 손실 0장이었다. 저해상도 HEVC까지 일괄 가속하면 탐색 시 프레임 할당 실패가 재현돼 제외한다. AVI(MPEG-4)·WMV2의 정지 직후 버퍼 오류는 단일 스레드 지정으로 해결되지 않았으나 소프트웨어 직접 렌더링을 끄면 사라졌다.

VLC Win32의 CommonChangeThumbnailClip은 창 정리 시 SetThumbnailClip에 NULL을 보낸다. 0x800706F4는 이때도 발생하며 WPF Closed 대신 Closing에서 해제해도 같았다. 효과 없는 종료 순서 변경은 제외한다. https://github.com/videolan/vlc/blob/3.0.x/modules/video_output/win32/common.c

H.264 가속은 300ms 캐시에서 13장, 기본 캐시에서도 5장 손실이 발생해 제외했다. 기본 캐시·UHD HEVC만 가속하는 최종 Release에서 probe-final60은 526장 표시·0장 손실·CPU 3.36초, probe-final30은 267장 표시·3장 손실·CPU 7.73초였다. VLC 통계 갱신 사이 최대 529·530ms이며 개별 프레임이 실제 모니터에 표시된 시각은 아니다. HEVC 뒤로 탐색 시 타임스탬프 오류는 캐시·스레드·위치 지정 방식 변경으로 해결되지 않았으나 재생·오디오가 계속 진행됐다. 작은 HEVC Main10의 초기 변환기 탐색 실패 후 다른 변환기가 선택되고 영상이 정상 출력됐다. 해당 로그는 숨기지 않는다.

Release 빌드와 --playback-test (probe-final60, probe-final30), --smoke-test test-artifacts/mix-smoke-v101, --slideshow-test test-artifacts/mix-slideshow-v101, 게시 실행 파일의 --iphone-test test-artifacts/mix-iphone-v101pub test-artifacts/iphone-media-final 모두 exit 0. WiX 빌드·검증 성공(기존 e_sqlite3.dll WIX1101), MSI SHA256 FB0A55A962315B1571FD918CD4C796A158C3EF7EE61AAD6BA049510854329D42 일치. 설치·장시간 재생·실제 사용자 영상은 시험하지 않았다.

## 동영상 전체 화면과 혼합 슬라이드쇼

기존 폴더는 다시 수집한다. DB 구조를 바꾸지 않고 ffprobe의 파일 전용 제한을 유지한다. Live Photo 식별자는 기존 MOV·MP4로 제한한다. 사진 선읽기에서 영상은 경로만 준비하고 재생할 때 VLC로 연다. 원본은 변환하지 않는다.

F11은 한 편만 재생하고 슬라이드쇼는 영상 종료 후 전환한다. 미리보기 소리를 멈추고 가능한 경우 시간 위치를 넘긴다. 기존 VLC 설정에서 프레임 할당 및 WASAPI 협상 오류가 발생해 소프트웨어 해독과 DirectSound 우선을 적용했다. 음소거 검사에서 실제 표시 프레임·오디오 버퍼를 확인했다. 스피커 음질과 장시간 4K는 미검증이다.

Release 빌드와 `--self-test`, `--slideshow-test`, 0.10.0 게시본의 `--iphone-test`, `--smoke-test`, `--map-test` 통과. AVI·MKV·WMV·MOV·MP4의 재생과 시험 원본 해시를 확인했다. VLC 버퍼·변환기 및 SetThumbNailClip 오류 로그가 일부 남는다. MSI는 WiX 검증 및 SHA256 대조를 통과했고 실제 설치는 하지 않았다.

## 폴더 선택·크기 변경 시 검은 화면

제보 화면에는 기본 창 및 Windows 폴더 대화상자 본문이 함께 검어지고 제목 표시줄과 일부 입력창은 남는다. 미리보기 이미지 자체와 창 표시 문제를 구분하기 위해 실제 창을 사용하고 시험 데이터만 사용한다.

RTX 3060 PC의 시스템 로그에 nvlddmkm 13(ILLEGAL_OPCODE)·153 및 Windows LiveKernelEvent 141이 존재한다. 기존 WPF 기본 모드(tier 2)에서도 두 차례의 완전한 시험에서 검은 화면은 재현되지 않았다. GPU 장애를 강제하지 않는다. 드라이버 오류와 제보의 인과관계는 미확정이며, 소프트웨어 모드 검사는 설정 회귀를 확인할 뿐 실제 깜빡임 재현을 대신하지 않는다.

앱 시작 전 WPF에만 SoftwareOnly를 적용했다. 임시 화면 표본 검사에서 합성 사진으로 창 크기 12회 변경, 최대화 후 실제 폴더 선택·취소 2회 동안 창별 32점에서 검정 0점이었다. 순간적인 깜빡임은 놓칠 수 있다. 임시 코드는 제거했다. Release 빌드와 0.9.3 게시본의 `--smoke-test`, `--map-test`, `--slideshow-test` 통과. 시스템 설정과 Windows 기본 대화상자 자체의 렌더링은 변경하지 않았다.

## 미리보기 90° 회전

PreviewLoader에서 이미 EXIF 방향을 보정한다. 사용자가 지정한 회전은 재해독이나 저장 없이 WPF 미리보기 변환으로만 적용한다. 각도에 맞춰 화면 맞춤과 스크롤 영역을 계산하고 영상이나 오류 상태에서는 회전할 수 없도록 한다.

기존 개발본이 실행 중이어서 별도 Release 경로에서 `--smoke-test`와 `--slideshow-test`를 통과했다. 0.9.2 설치용 게시본에서도 `--smoke-test`(합성 입력 205개, 좌우 회전·800% 스크롤·선택 전환·원본 해시)와 `--map-test`(창 너비 1020·1280·1470·1600, 모의 HTTP)를 통과했다. 사용 중인 앱을 종료하거나 설치하지 않았다.

0.9.2 MSI 생성·검증 및 배포 파일 SHA256 대조를 마쳤다. WiX의 기존 e_sqlite3.dll 언어 경고(WIX1101)는 남아 있다.

## 촬영 위치 배치

기존 상단 지도는 높이 170에 좌우 여백 650/100을 고정했다. 이전 1280×650 합성 화면에서 사진 영역 높이는 약 72였다. 상단 영역을 줄이고 미리보기와 한 묶음으로 지도를 옮긴다. 동일한 MapPane을 재배치하여 핀·확대·온라인 설정을 유지하며, 사진·DB·지도 제공자와 전체 화면 동작은 바꾸지 않는다.

사진 영역이 960 이상이면 사진 오른쪽에 지도와 촬영 정보를 세로로 두고, 나머지는 사진 아래에 나란히 둔다. 1020×650 최소 창에서 세로 2400px 사진을 끝까지 보려면 10%보다 작아야 해 화면 맞춤일 때 필요한 만큼만 최솟값을 내린다. 수동 배율은 창 크기 변경에 맞춰 초기화하지 않는다. DB 관련 명령은 상단 메뉴로 모으고 자동 백업 상태는 계속 노출한다. 1280×650에서 사진 영역은 약 217로 늘었다. 앨범과 타임라인을 함께 펼칠 공간이 생겨 기존 작은 창 검사의 자동 접기 조건을 별도 높이 350에서 재현했다.

아래 명령은 모두 종료 코드 0이다. 1020×650, 1280×900, 1470×650, 1600×960 배치, 촬영 위치 핀·지도 확대·수동 확대 유지, 오프라인 요청 0건과 사진 맞춤을 확인했다. 실제 지도 검사는 개인 사진·좌표 없이 기본 한 화면만 확인했다. VLC에 기존 오디오 형식 및 썸네일 로그가 남아 있다.

    E:/tools/dotnet10/dotnet.exe build src/PhotoLibrary.Desktop -c Release --no-restore
    E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --map-test test-artifacts/location-map-03
    E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --map-live-test test-artifacts/location-map-live-03
    E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --smoke-test test-artifacts/location-smoke-03
    E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --slideshow-test test-artifacts/location-slideshow-03
    E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --raw-test test-artifacts/location-raw-03 test-artifacts/phase8-samples
    E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --iphone-test test-artifacts/location-iphone-03 test-artifacts/iphone-media-final

0.9.1 개인용 MSI를 생성했다. WiX ICE91 제외 검사, SHA256 및 ProductVersion 대조, 아래 게시본 검사와 개발 빌드를 통과했다. SQLite 언어 리소스 경고는 기존과 같다. 실제 계정에 설치·업데이트하지 않았으며 다른 DPI와 마우스 드래그는 수동 확인이 남아 있다.

    ./tools/Build-Installer.ps1 -Dotnet E:/tools/dotnet10/dotnet.exe -Version 0.9.1
    $env:MYPHOTO_SGIS_ROOT = (Get-Location).Path
    & './test-artifacts/msi-4b297e5e/app/PhotoLibrary.Desktop.exe' --map-test test-artifacts/location-installed-01
    E:/tools/dotnet10/dotnet.exe build src/PhotoLibrary.Desktop -c Release -p:RestoreLockedMode=true

## 9단계 Windows 설치본

현재 사용자용 x64 패키지를 만들고 설치 대상에서 개인 DB·캐시·원본·시험 자료를 제외한다. 영상 태그에는 해시를 고정한 ffprobe만 필요하다. SGIS 원본과 개발용 Python 환경은 기존 결정대로 번들에 넣지 않는다.

WiX 5.0.2의 사용자 전용 MSI로 구성했다. 설치본의 런타임 설정으로 개발용 상대 경로 탐색을 차단한다. MYPHOTO_SGIS_ROOT가 지정된 경우에만 별도 지역 분석 환경을 쓴다. 사용자별 HKCU 키를 디렉터리 단위로 관리하고, ICE64에서 발견된 중복 부모 경로와 빈 중간 폴더 문제는 디렉터리 트리를 한 번만 선언하고 비어 있을 때만 제거하도록 처리했다. 공용 설치 관련 ICE91 안내는 개인용 빌드 검증에서 제외했다.

검증 명령은 프로젝트 루트에서 아래와 같다. 재실행 시 새로운 시험 경로를 사용한다.

    ./tools/Build-Installer.ps1 -Dotnet E:/tools/dotnet10/dotnet.exe
    E:/tools/dotnet10/dotnet.exe build src/PhotoLibrary.Desktop -c Release -p:RestoreLockedMode=true
    msiexec.exe /a E:\Codex\photo-library\dist\MyPhoto-0.9.0-win-x64.msi /qn /norestart TARGETDIR=E:\Codex\photo-library\test-artifacts\phase9-extract02 /L*v E:\Codex\photo-library\test-artifacts\phase9-extract02.log
    $exe = './test-artifacts/phase9-extract02/LocalApp/Programs/MyPhoto/PhotoLibrary.Desktop.exe'
    & $exe --smoke-test test-artifacts/phase9-smoke-02
    & $exe --slideshow-test test-artifacts/phase9-slideshow-02
    & $exe --raw-test test-artifacts/phase9-raw-02 test-artifacts/phase8-samples
    & $exe --iphone-test test-artifacts/phase9-iphone-02 test-artifacts/iphone-media-final
    $env:MYPHOTO_SGIS_ROOT = (Get-Location).Path
    & $exe --map-test test-artifacts/phase9-map-02

빌드·MSI 검증·추출과 WPF 5종 모두 통과. 관리자 이미지 추출본 695개 파일의 SHA256이 게시물과 일치했다. MSI 테이블에서 바로가기 2개, 설치 위치와 업그레이드·제거 규칙을 확인했다. e_sqlite3.dll 언어 리소스 부재로 WiX가 기본값 0을 사용했고 VLC에서 오디오 형식 협상 및 GPU 관련 로그가 있었다. 실제 음질·장시간 재생, 사용자 계정의 설치·업데이트·제거와 코드 서명은 검증하지 않았다.

## 8단계 RAW

기존 Magick.NET Q8 x64 15.0.0의 Notice에서 LibRaw 0.22.2를 확인했다. 기존 미검증 RAW 행은 오류 행이라 재수집 대상이며 별도 DB 변경은 필요 없다. 원본 적용·현상 편집·설치는 범위 밖이다.

공개 RAW 5종에서 LibRaw가 생성한 dng:create.date 값은 원본 EXIF보다 9시간 이르고 GPS가 없어도 0도 좌표가 생겼다. 사진별 Perl 실행 비용과 잘못된 시각·위치 추정을 피하려고 촬영 정보는 MetadataExtractor 2.10.0(Apache-2.0)으로 원본 EXIF에서 읽고, RAW 영상은 기존 LibRaw로 처리한다.

공개 사진 6개와 회전·가상 GPS를 넣은 CR2 사본 한 개를 읽기 전용으로 검사했다. ARW·NEF·DNG는 첫 SubIFD에 촬영 정보가 없어 DateTimeOriginal이 들어 있는 디렉터리를 먼저 찾는다. 원본 EXIF 시각, 노출·기종, 좌표 유무, 세로 회전, 2400px 이하 표시, F11과 다음 전환, 재수집 재사용, 파일 해시 불변을 확인했다. [공개 자료 및 제한](docs/raw.md). 개인 사진과 기존 DB는 검사하지 않았다.

최종 Release 빌드 경고·오류 0건, 아래 6가지 검사 모두 exit 0이다. 첫 줄은 시험 사본이 없을 때만 사용한다. 재검사 때는 출력 폴더를 새 이름으로 지정한다.

```powershell
& 'C:/Program Files/Git/usr/bin/perl.exe' runtime/exiftool-source-13.60/exiftool -o test-artifacts/phase8-samples/rotated.CR2 '-IFD0:Orientation#=6' '-GPSLatitude=37.5' '-GPSLatitudeRef=N' '-GPSLongitude=126.25' '-GPSLongitudeRef=E' '-GPSMapDatum=WGS-84' test-artifacts/phase8-samples/RAW_CANON_40D_SRAW_V103.CR2
E:/tools/dotnet10/dotnet.exe build src/PhotoLibrary.Desktop -c Release --no-restore
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Index/bin/Release/net10.0/PhotoLibrary.Index.dll --self-test test-artifacts/phase8-catalog-03
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --raw-test test-artifacts/phase8-raw-03 test-artifacts/phase8-samples
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --smoke-test test-artifacts/phase8-smoke-03
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --slideshow-test test-artifacts/phase8-slideshow-03
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --iphone-test test-artifacts/phase8-iphone-03 test-artifacts/iphone-media-final
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --map-test test-artifacts/phase8-map-03
```

## 7단계 Live Photo

Apple WWDC16 세션 501과 로컬 ExifTool 13.60 Apple.pm·MakerNotes.pm·QuickTime.pm에서 사진 MakerNote 0x0011과 영상 content.identifier를 대조했다. 파일명·촬영 시각은 근거로 사용하지 않는다. 등록 폴더를 넘어 같은 UUID의 유일한 사진·영상 쌍을 조회한다. 두 행을 병합하거나 이동하지 않으며 재생은 사용자 클릭으로만 시작한다.

합성 JPEG·MOV의 식별자는 로컬 ExifTool로 독립 확인했다. 공개 HEIC 시험 사본에 합성 EXIF를 복사하고 ExifTool Validate OK를 확인했다. 격리 환경에서 MagickImage.Ping이 Permission denied로 실패했으나 동일 명령을 일반 PC 환경에서 재실행해 오류 0건과 MakerNote를 확인했다. 진단용 예외 출력은 제거했다.

최종 Release 빌드 경고·오류 0건. 아래 검사는 모두 exit 0이다. 새 출력 폴더 이름으로 재실행한다. 첫 iPhone 시험은 합성 JPEG, 두 번째는 기존 공개 시험 세트에 합성 Apple MakerNote를 담은 live.heic를 추가해 실행했다. 두 경우 모두 합성 MOV를 사용했다. HEIC 쌍에서 프레임 해독, 수동·자동 복귀와 전체 화면 전환도 확인했다. VLC 가속 및 WASAPI 경고가 있었고 실제 스피커 출력, 실제 기기에서 가져온 Live Photo와 100만 건 성능은 이번에 검증하지 않았다. 개인 원본·DB는 변경하지 않았다.

```powershell
E:/tools/dotnet10/dotnet.exe build src/PhotoLibrary.Desktop -c Release --no-restore
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Index/bin/Release/net10.0/PhotoLibrary.Index.dll --self-test test-artifacts/phase7-catalog-03
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --iphone-test test-artifacts/phase7-iphone-01 test-artifacts/iphone-media-final
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --iphone-test test-artifacts/phase7-iphone-02 test-artifacts/phase7-heic-fixture
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --smoke-test test-artifacts/phase7-smoke-02
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --slideshow-test test-artifacts/phase7-slideshow-02
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --map-test test-artifacts/phase7-map-02
```

## 6단계 사진함 정리

원본과 분리한 DB의 등록 폴더·상대 경로를 정리 단위로 쓴다. 한 항목에 여러 앨범과 태그를 연결하고 이름은 앞뒤 공백 제거, 대소문자 무시, 정확히 일치로 조회한다. 전체 폴더 보기는 날짜 내림차순과 폴더·경로 오름차순을 사용한다. 백업 전에는 기존 DB를 변경하지 않는다.

DB v1·v2는 검색 최적화에서 새 백업을 검증한 뒤 v3로 전환한다. 항목별로 편집하며 같은 경로에 다른 파일을 덮어써도 연결은 유지된다. 원본에 기록하거나 경로 변경을 추적하지 않는다. 작은 창에서 목록이 가려져 필터와 타임라인을 번갈아 펼치도록 하고 최소 높이 650에서 재검사했다.

아래 명령은 모두 통과했다. 재검사 시 출력 폴더는 새 이름으로 바꾼다. 100만 건 합성 DB 일반 목록 200개 단위 p95는 정방향 11.06ms, 역방향 9.61ms였다. 앨범 필터 대량 성능이나 사진 디코딩 수치는 아니다. 대용량 실험용 DB 4개는 정리했다. 미디어 검사에서 VLC의 WASAPI 형식 협상·D3D11 가속 오류 로그가 있었으며 음소거 디코딩과 탐색은 통과했지만 실제 스피커 출력은 미검증이다. 개인 DB와 원본은 사용하지 않았다.

```powershell
E:/tools/dotnet10/dotnet.exe build src/PhotoLibrary.Desktop -c Release --no-restore
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Index/bin/Release/net10.0/PhotoLibrary.Index.dll --self-test test-artifacts/phase6-catalog-04
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Index/bin/Release/net10.0/PhotoLibrary.Index.dll --scale-test test-artifacts/phase6-scale-01
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --smoke-test test-artifacts/phase6-smoke-03
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --slideshow-test test-artifacts/phase6-slideshow-01
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --map-test test-artifacts/phase6-map-01
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --iphone-test test-artifacts/phase6-iphone-01 test-artifacts/iphone-media-final
```

## 5단계 날짜·장소

사진함은 원본 읽기 전용이다. 날짜 보정은 DB에만 보존한다. 영상은 PC에 이미 있는 고정 ffprobe를 사용하고, 시간대 없는 값을 시스템 시간대로 바꾸지 않는다. 지역은 고정 SGIS 2025-06-30 ZIP과 기존 분류기만 로컬에서 사용한다. 위상/코드 불일치 때문에 확정하지 않고 사용자 요청으로만 분석하며 자료를 번들에 싣지 않는다.

기존 DB v1은 조회와 수집을 유지하고, 검색 최적화에서 별도 백업·무결성/스키마 검사 후 v2로 전환한다. 새 앱에서 변경 전 백업을 복원하면 다시 v1로 열린다. v2에서 날짜 보정은 원래 시각을 유지하고 달력 날짜만 바꾼다. 원본 날짜·출처를 별도 컬럼에 두며, 파일 정보 재추출 시 보정을 보존하고 해당 행의 지역 후보를 무효화한다. 분류는 폴더 단위 단일 트랜잭션이며 취소 시 롤백한다. 검색은 시도/시군구 한글 이름 일부로 조회한다. 사용자가 켜기 전에는 타일을 요청하지 않는다.

Release 빌드 경고·오류 0건. 대규모 검사 중 DLL 잠금으로 중간 빌드가 한 번 실패했고 종료 후 재실행했다. 아래 검사는 모두 exit 0이다. 재실행 시 새로운 출력 폴더 이름을 쓴다.

```powershell
E:/tools/dotnet10/dotnet.exe build src/PhotoLibrary.Desktop -c Release --no-restore
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Index/bin/Release/net10.0/PhotoLibrary.Index.dll --self-test test-artifacts/phase5-catalog-03
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Index/bin/Release/net10.0/PhotoLibrary.Index.dll --scale-test test-artifacts/phase5-scale-01
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --smoke-test test-artifacts/phase5-smoke-02
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --map-test test-artifacts/phase5-map-02
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --slideshow-test test-artifacts/phase5-slideshow-01
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --iphone-test test-artifacts/phase5-iphone-01 test-artifacts/iphone-media-final
runtime/geo-audit/Scripts/python.exe -B tools/probe_sgis_regions.py --self-test .cache/korea-boundaries/sgis-20250630.zip
```

합성 100만 건 200행 페이지 조회 정방향/역방향 p95 11.01/9.27ms. 기간 필터 포함 순서 대조 통과. 시험용 대형 DB 4개는 제거했다. 이 시간은 대량 지역 검색, 실물 미디어, 이미지 해독 또는 화면 표시 성능이 아니다. 오프라인 설정 재로드와 캐시 누락 시 모의 HTTP 0건, 지역 분석 취소·서울 후보·기간 결합·슬라이드 시작, 보정/해제와 잘못된 보정 백업 거부, 합성 MOV 자정/시차·좌표를 확인했다. VLC 하드웨어·오디오 경고가 있으며 실제 소리와 사용자 아이폰 파일은 미검증이다.

## 대용량 목록

기존 DB는 자동으로 변경하지 않는다. 일일 백업은 당일 변경을 놓칠 수 있으므로 검색 최적화 시 별도 백업을 검증한다. 테이블과 기존 CLI 상세 조회 계약은 유지한다. 개인 DB 대신 디스크에 합성한 DB만 사용한다.

검색 최적화는 자동 백업 설정과 무관하게 새 경로를 선택한다. SQLite 쓰기 예약 중 백업·무결성·구조 검사를 마친 뒤 인덱스를 커밋한다. 목록 페이지는 적용된 필터와 DB 순서의 경계 키를 사용하고 전체 화면은 선택된 페이지를 재사용한다. 수집 중 새로 고침과 비인접 이동에는 순번 조회가 남아 있다.

Release 검사 명령은 저장소 루트 기준이다. 모두 exit 0, 빌드 경고·오류 0건이다.

```powershell
E:/tools/dotnet10/dotnet.exe build src/PhotoLibrary.Desktop -c Release --no-restore
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Index/bin/Release/net10.0/PhotoLibrary.Index.dll --self-test test-artifacts/scale-catalog-01
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Index/bin/Release/net10.0/PhotoLibrary.Index.dll --scale-test test-artifacts/scale-db-01
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --smoke-test test-artifacts/scale-smoke-01
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --slideshow-test test-artifacts/scale-slideshow-01
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --map-test test-artifacts/scale-map-01
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --iphone-test test-artifacts/scale-iphone-01 test-artifacts/iphone-media-final
```

재실행은 새 출력 폴더명으로 한다. 합성 10만/100만 건과 다른 폴더 한 행, 동일 시각 2,500건씩, 한글·대소문자 혼합 경로. 디스크 DB의 준비된 200건 전체 페이지 정방향/역방향 p95는 10만 건 9.37/8.75ms, 100만 건 10.50/14.02ms였다. 기간 지정 포함 양방향 누락·중복 없음. 100만 건 합성 삽입 8.66초, 백업과 인덱스 추가 29.49초, DB 325,292,032 → 453,296,128바이트. 실제 수집·시작 검사·타임라인·화면 렌더링·외장 장치 지연은 측정에 포함하지 않았다. VLC의 하드웨어 가속·오디오 장치 경고가 있었으며 무음 디코딩 검사는 통과했다. 실제 소리 출력은 미검증이다.

## DB 복원

Release 빌드 0경고·0오류. Index --self-test test-artifacts/restore-catalog-02, Desktop --smoke-test test-artifacts/fast-smoke-restore-02, --slideshow-test test-artifacts/fast-slideshow-restore-02 모두 exit 0. WAL 스냅샷, 스키마 거부, 205건 승인/취소, 경합 잠금, 설정 교체 실패, 시작 경로 재읽기, 파일 분리·손상과 복귀, 원본·DB·백업 해시를 확인했다. 승인 응답은 시험에서 주입했다. 실제 시스템 종료·디스크 고갈과 별도 프로세스 동시 실행은 미검증이다.

활성 파일을 교체하지 않는다. 기존 SQLite 백업 경로로 별도 스냅샷을 만들고 새 파일을 읽어본 뒤 승인 시 로컬 시작 설정만 교체한다. 손상된 현재 DB의 백업 성공을 복원 조건으로 삼지 않는다.

## 전체 화면 선택 진단

합성 폴더의 두 번째 페이지에서 선택과 전체 화면의 상대 경로가 일치해야 한다. 실제 사용자 자료는 사용하지 않는다.

--slideshow-test의 선택 200.png가 정렬 후 199.png, 파일 분리 시 201.png, 역전 기간 조회 실패 후 003.png로 재현됐다. 표시 행 순번 대신 성공한 조회의 원본 페이지와 선택 행을 사용하고 첫 파일 경로가 다르거나 읽지 못하면 중단한다. Release 빌드 경고 0건, test-artifacts/fast-slideshow-selection-green에서 각각 200.png, 대체 표시 없음, 200.png 및 이전/다음·자동 재생·원본 불변 통과.

## 고속화 구현

기존 2400px 상한과 5천만 픽셀 입력 제한은 유지한다. 다음 사진 준비 중에는 표시 위치를 바꾸지 않고 한 창에서 작업을 직렬화한다. 시험 복사본이 아닌 제품 소스로 다시 측정한다.

제품 소스를 링크한 로컬 test-artifacts/upgrade-probe/Product.csproj의 auto, auto five 검사에서 첫 장 이후 4회씩 Photo.Source 간격 평균 1063.0ms, 5012.2ms였다. 합성 4032×3024 JPEG 기준이며 실제 모니터 출력은 아니다. verify에서 JPEG 기존 2110.9→1119.1ms, 공개 HEIC 448.2→149.2ms 각 1회, BGRA 픽셀 일치. Release 빌드 및 --slideshow-test test-artifacts/fast-slideshow-02, --smoke-test test-artifacts/fast-smoke-02 통과. 장시간·실물 USB·다양한 프로필은 미검증이다.

## 업그레이드 분석 착수

앱 개선 계획과 슬라이드쇼 지연 조사가 요청 범위다. 이전 검토 기준 178a853과 현재 ade2a84를 사용한다. 사용자 사진/DB에는 접근하지 않고 기존 시험 자산과 별도 합성 자료를 사용한다. 제품 변경·설치·원격 게시 없이 분석 문서만 남긴다.

별도 test-artifacts/upgrade-probe에서 실제 창 XAML·타이머·로더·카탈로그를 링크했다. 최초 시험은 Dispatcher 실행 전 Loaded를 발생시켜 진행되지 않아 폐기했다. Dispatcher 안에서 Loaded를 발생시킨 뒤 1초 설정에서 첫 장 제외 4회 평균이 3199.6ms와 2990.8ms로 기준 1100ms를 초과했다. 이는 모니터 출력이 아닌 Photo.Source 변경 기준이다. 샌드박스 HEIC 임시 파일 접근 거부는 일반 환경에서 공개 샘플로 재검증했다. 출력 픽셀은 JPEG·HEIC 두 입력 모두 각 4쌍 일치했다.

기존 5초 설정 평균 7081.8ms, 한 장 선행 준비와 PNG 왕복을 제거한 결합 실험은 4998.6ms였다. 첫 배포는 DB 변경 없이 추진할 수 있다. 별도 메모리 DB 100만 건 시험의 전체 스캔과 깊은 OFFSET은 매 사진 지연과 다른 문제다. 같은 구간·동시각 정렬까지 대조했으며 실제 DB 변경은 복원 검증 이후로 둔다. [측정 조건과 구현안](docs/upgrade-plan.md), [공식 기술 자료](docs/research-slideshow.md), [코드 검토](docs/upgrade-review.md)를 참조한다.

기존 Release 빌드 0경고/0오류, Index --self-test test-artifacts/upgrade-audit-catalog-01, Desktop --slideshow-test test-artifacts/upgrade-audit-slides-01 모두 exit 0이었다. 기존 앱이 실험 속도를 달성했다는 뜻은 아니다.

마지막 교차 검증에서 1초 설정 비교본의 기존 경로 2902.0ms, 결합안 1225.9ms였다. 최초 1020.8ms보다 느려 1100ms 목표는 반복 충족하지 못했다. 5초 결과를 1초 정시 보장으로 해석하지 않는다.

## 일일 DB 백업 착수

Release 빌드 0경고/0오류, Index `--self-test test-artifacts/daily-backup-catalog-final`, Desktop `--smoke-test test-artifacts/daily-backup-ui-verified`, `--map-test test-artifacts/daily-backup-map-final`, `--slideshow-test test-artifacts/daily-backup-slideshow-final`은 exit 0이었다. 설정 미지정 무쓰기·재읽기·해제·윤일 다음 날·DB 분리·기존 해시 보존·손상/연결 해제·반복 재시도 방지·재설정·닫기 대기를 확인했고 마지막 화면을 시각 검사했다. 실제 사용자 설정은 변경하지 않았다.

최초 카탈로그 회귀에서 CHECK 위반 시험이 실패했다. 진단 스킬로 동일 파일을 Python SQLite 3.53.1의 RO와 RW/query_only 연결로 비교해 RO에서만 integrity_check가 ok를 반환함을 재현했다. 검증 대상 백업에 RW 핸들+query_only=ON을 사용해 기존 CHECK 위반/임시 정리 시험을 다시 통과했다. 원본 DB 조회는 계속 RO이고 원본 사진을 쓰지 않는다. 전원 차단·24시간 실제 경과·동시 앱·실물 디스크 가득 참은 미검증이다.

사용자 선택 폴더를 로컬 JSON에 원자적으로 저장한다. 기존 수동 백업/무결성 검증을 재사용하고 정규화 DB 경로 해시와 로컬 날짜로 일일 파일을 구분한다. 같은 날 백업은 재검증 후 유지하며 손상이면 실패로 알린다. 앱 실행 중 1분 확인은 하되 같은 DB/날짜 실패를 반복하지 않고 재시작/재설정 시 재시도한다. 폴더 미지정은 아무 파일도 만들지 않는다. 사용자 설정/사진 대신 격리된 합성 검사를 사용한다.

## 수동 DB 백업 착수

Release 빌드 0경고/0오류, Index `--self-test test-artifacts/backup-catalog-final`과 Desktop `--smoke-test test-artifacts/backup-ui-final` exit 0이다. 백업 재열기/행 동일성·원본 DB 해시·WAL 커밋·기존 대상 보존·손상/무결성 실패 시 미공개 및 임시 정리를 확인했다. UI 비동기 실행·충돌 버튼 비활성화·실패 후 복귀·합성 원본 불변을 검사하고 캡처에서 새 버튼 배치를 확인했다. 지도 합성 회귀 `--map-test test-artifacts/backup-map-regression`도 exit 0이었다. Microsoft 공식 BackupDatabase 문서의 쓰기 연결 차단/단계별 취소 미지원 한계를 docs/database-backup.md에 기록했다. 일일 자동 백업과 활성 DB 복원은 아직 구현하지 않았다.

행정구역 분류는 미해결 검증 조건을 유지한다. 독립적으로 진행할 안전 기능으로 수동 DB 백업을 선택했다. 원본 DB 파일 복사 대신 기존 Microsoft.Data.Sqlite의 BackupDatabase를 사용하고 임시 백업의 integrity_check 후 새 대상 파일로 이동한다. 기존 대상은 덮지 않는다. 일일 자동 백업과 활성 DB 복원은 별도 단계다. 실제 사용자 DB 대신 합성 자료만 검증한다. `--slideshow-test test-artifacts/backup-slideshow-regression`도 exit 0으로 기존 전체 화면·시간 전환·종료·원본 불변 검사를 통과했다.

## 상단 오른쪽 지도 착수

구현과 검증을 마쳤다. Release 빌드 0경고/0오류, `--map-test test-artifacts/map-ui-final` exit 0이다. 합성 GPS 핀·확대·선택 해제·영상/오류/측지기준·늦은 응답·캐시/304/no-store·잘못된 응답·원본 해시를 검사했다. `--map-live-test test-artifacts/map-live-01`은 사용자 좌표 없이 공개 기본 화면을 표시했고 실제 지도 캡처와 상단 배치를 확인했다. `--smoke-test test-artifacts/map-regression-ui`, `--slideshow-test test-artifacts/map-regression-slideshow`, Index `--self-test test-artifacts/map-regression-catalog`, `--iphone-test test-artifacts/map-regression-iphone test-artifacts/iphone-media-final`도 exit 0이었다. 마지막 드래그 상태 초기화 변경 후 빌드와 합성 지도 검사를 다시 통과했다. 아이폰 검사에는 기존 D3D11 할당/converter/thumbnail 경고가 남으며 GPU/HDR 해결로 간주하지 않는다. 실제 마우스·DPI·장시간 확인은 남겼고 docs/map.md에 사용법과 개인정보/캐시 한계를 기록했다.

사용자가 지정한 빨간 박스에 실제 선택 사진 지도를 구현한다. WebView2 도입 대신 기본 WPF 이미지/Canvas와 HttpClient를 사용해 추가 브라우저 런타임 설치를 피한다. OSM 공식 정책을 확인했고 현재 뷰포트만 요청하며 앱 식별·출처·HTTP 캐시/조건부 검증을 적용한다. 사진 선택 시 타일 영역이 제공자에 드러날 수 있음을 UI에 알리고 온라인 토글을 제공한다. 합성 검사는 외부 요청 없이 가짜 HTTP와 별도 시험 캐시를 사용하고 실제 확인은 공개 기본 지도 한 화면만 요청한다. 사용자 스크린샷의 실제 GPS는 외부 시험에 사용하지 않는다. 측지기준 누락은 참고 위치 경고, 명시적 비-WGS84는 미확정으로 표시하며 행정구역 분류 완료로 간주하지 않는다.

## 사진 전체 화면·슬라이드쇼 착수

사용자가 지도 전체 화면이 아니라 사진 전체 화면과 자동 전환/간격 설정으로 요청을 정정했다. 이번에는 지도 UI를 바꾸지 않는다. 기본 5초/1~300초, 마지막 사진에서 정지, 다시 재생하면 처음부터, 사진은 화면 맞춤(미리보기 긴 변 2400px 제한 유지)으로 구현한다. 모달 전체 화면에서 DB/폴더/기간을 고정하고 별도 창에서 조회하므로 원래 선택과 확대 상태는 유지한다. 간격은 실행 중 원래 창에도 돌아오지만 앱 재시작 후 기본값으로 시작한다. 수집 중에는 실행을 막아 내부 DB 갱신과 OFFSET 탐색 충돌을 피한다. 별도 앱/코덱/프레임워크를 추가하지 않는다.

WPF SlideshowWindow에서 기존 Catalog.List/PreviewLoader와 DispatcherTimer를 재사용했다. 표시 완료 후 간격을 대기하고 로딩 중 중복 진입을 막으며 닫힌 창에 늦은 결과를 반영하지 않는다. 메인 목록에 실제 적용된 날짜 조건을 별도로 보관해 아직 적용하지 않은 입력값 때문에 선택 사진/기간이 바뀌지 않게 했다. 파일명은 하단 조작부에 배치해 사진을 덮지 않는다.

최종 Release 빌드 0경고/0오류, --slideshow-test test-artifacts/slideshow-ui-final, --smoke-test test-artifacts/slideshow-regression-ui, Index --self-test test-artifacts/slideshow-regression-catalog, --iphone-test test-artifacts/slideshow-regression-iphone test-artifacts/iphone-media-final은 모두 exit 0이었다. 타이머 1초/2초, 300초 설정/오류 입력, 200건 페이지 전후, 영상/RAW/손상/없는 파일 건너뛰기, 폴더/적용 기간 격리, Esc/늦은 완료/빈 기간, 원본 해시와 원래 선택/확대/기간 입력 보존을 검사했다. 시험 창의 ShowActivated=false와 Maximized 조합이 WPF에서 거부되어 시험 설정을 실제 전체 화면 진입 방식으로 수정했다. 아이폰 검사는 기존 D3D11 할당/converter/thumbnail 로그가 유지되어 GPU/HDR 문제가 해결됐다고 표시하지 않는다. 실제 마우스/다중 모니터/장시간은 미검증이며 docs/slideshow.md를 따른다.

파일 단위 건너뛰기는 IO/권한/디코더 오류로 한정하고 예상하지 못한 오류는 전체 재생을 정지시켜 알린다. 이 최종 수정 후 Release 빌드와 --slideshow-test test-artifacts/slideshow-ui-verified도 exit 0으로 재검증했다. 기존 미리보기 긴 변 제한은 유지했으며 사진을 가리지 않는 최종 전체 화면 및 메인 화면 캡처를 확인했다.

## 코드집 대조와 지역 판정 착수

같은 ZIP의 adm_grid_mapping.xlsx는 시도 17개가 경계 DBF와 일치했다. 시군구 격자표는 250개로, 경계의 부천시 원미/소사/오정구(31051~31053) 대신 부천시(31050)가 있다. statistics_code.xlsx는 통계항목 코드표여서 행정구역 명칭표로 쓰지 않는다. 격자 매핑표의 집계 범위와 경계가 다를 수 있으므로 문서 오류라고 단정하거나 경계를 표에 맞춰 변경하지 않는다. 분류 레지스트리는 검증된 동일 기준일 DBF로 삼는다.

시군구 안쪽의 유일한 판정에서 상위 코드를 파생하는 시험 분류기를 구현한다. 좌표/오차 수치 검증, WGS84 확인, 오차 불명확/경계/겹침 비확정, 바다/해외 최근접 강제 배정 금지를 검사한다. 원본 경계 자체의 완전 면적 일치 실패는 그대로 유지하며 앱 자동 분류는 아직 켜지 않는다.

`check_sgis_codebook.py`는 번들 Python/openpyxl 3.1.5에서 exit 0으로 예상 불일치와 오류 감지를 재현했다. `runtime/geo-audit/Scripts/python.exe -B tools/probe_sgis_regions.py --self-test .cache/korea-boundaries/sgis-20250630.zip`도 exit 0이었다. 합성 경계/구멍/겹침/순서 변경 19건, 대표 지역 5곳, 바다/해외, 부천 3구, 측지기준/측위 오차 누락과 잘못된 수치를 검사했다. 후보는 코드순이고 검토 폭은 입력 오차+PROJ 변환 정확도이며 정확도 보증이 아니다.

공통 경계 로더를 추출해 두 검사에서 재사용하고 시도 17/시군구 252개의 코드·링 해석·유효 도형과 기존 엄격 점 판정 회귀 검사를 통과했다. 전국 합집합/차집합은 반복하지 않아 이전 exit 2를 새 성공으로 바꾸지 않았다. 앱 코드는 변경하지 않아 WPF 검사를 실행하지 않았다. 상세 규칙과 재현은 docs/sgis-region-probe.md에 기록했다. 다음은 C# 앱 계층에서 명시적 데이터 출처/기준일, EXIF 측지기준/오차와 후보/확정·지역 필터 연결이다.

## 공간 검증 착수

기존 고정 ZIP 속성 검사를 통과한 자료만 검사한다. GIS 연산을 직접 구현하지 않고 별도 runtime 환경에 Shapely/pyproj/pyshp를 고정해 사용한다. 도형을 make_valid/buffer로 조용히 바꾸지 않으며, 유효성/겹침/상위 경계 차이를 실제 측정한다. 위상 불일치가 있으면 앱 기본 분류기 채택을 보류한다. 사용자 미디어나 좌표는 시험에 사용하지 않는다.

전체 공간 검사는 exit 2였다. 무효 도형 0, 같은 계층의 양의 면적 겹침 0, 대표 지점 7개·투영 원점·왕복·합성 경계/구멍/겹침 검사는 통과했다. 강원/전남/경북/경남의 두 계층 차집합에서 각각 최대 0.004㎡ 미만의 면적 차이가 검출됐다. 수치 오차 가능성과 실제 경계 결함을 단정하지 않고 원수치·변환 정확도 1m 표기·ESRI:102080을 docs/sgis-geometry-validation.md에 기록했다. 완전 일치 기준을 조용히 완화하지 않았다. 다음은 코드집 대조와 시군구 우선/상위 코드·경계 불확실성 정책이다.

첫 장시간 실행은 자체 검사만 중단하고 진행/스택 로그를 켜 재실행했다. 합집합/차집합이 병목임을 확인한 뒤 최종 도구에서는 스택 타이머를 제거했다. 추가한 링 오류 거부 조건은 같은 원본의 전체 269개를 별도 읽어 통과했다. 앱 소스·원본 미디어·DB 변경이 없어 WPF 회귀 검사는 실행하지 않았다. 별도 GIS 환경 생성은 샌드박스 TEMP PermissionError가 있어 일반 실행 환경에서 프로젝트 runtime 안에만 설치했다.

## 공식 패키지 공개 다운로드 확인

SGIS downloadList는 HTTP 200이어도 로그인 안내 스크립트만 반환한다. 반면 공공데이터포털 15129688의 공개 버튼은 selectFileDataDownload.do 응답에서 status=true와 공식 ZIP 파일 정보를 반환했다. 로그인 경로를 우회하지 않고 포털 공개 배포를 확인한다. Insane Search의 샌드박스 DNS 실패 및 cp949 출력 오류를 자료 부재로 해석하지 않는다. 일반 실행 환경의 공식 HTTPS 요청으로 공개 페이지를 확인했다.

공식 check-limit.json의 needCaptcha=false 확인 후 ZIP 269,032,521바이트를 확보했다. 같은 20250630 기준 시도 17/시군구 252개의 한글명·상위 코드와 UTF-8/동일 투영 좌표계를 확인했다. 표준 라이브러리 검사 도구 tools/audit_sgis_package.py를 추가했고 전체 CRC·고정 SHA256·DBF/SHX/SHP 헤더를 검사한다. GPS는 도 단위지만 배포 경계는 미터 단위이므로 직접 비교하지 않는다. 코드집 파일은 확보했지만 셀 대조, 공간 위상/변환 및 재배포 조건 후속 확인 전 자동 지역 분류는 유지 보류한다.

검증은 번들 Python으로 `tools/audit_sgis_package.py .cache/korea-boundaries/sgis-20250630.zip` exit 0, 같은 도구에 plan.md를 넣었을 때 고정 해시 불일치로 거부, `git diff --check` 통과였다. 앱 소스·DB·원본 미디어는 이번에 수정하지 않았으며 WPF 회귀 검사는 실행하지 않았다.

## 한국 경계 후보와 GPS 기반 검증

공식 geoBoundaries API는 ADM1 2021/17개, ADM2 2020/229개를 표기하지만 고정 커밋 원파일은 ADM2 228개였다. 이름은 영문이고 시군구의 한글/상위 코드 증거가 부족하다. Matt Pocock research 스킬에 따라 독립 조사 문서를 docs/research-korea-boundaries.md에 작성했다. SGIS 공식 2025 경계·코드집 패키지를 다음 우선 후보로 두되 원본 ZIP·이용안내·같은 시점/위상 검증 전에는 앱에 번들하지 않는다. 이번에는 임의 지역명 분류 대신 원본 GPS 파서와 로컬 표시를 먼저 구현한다. 영상 GPS는 미추출 상태로 유지하고 위치를 외부로 보내지 않는다.

GPS의 남위/서경 부호, 유리수/분수, 0도·극점·날짜변경선, 잘못된 분모/범위/형식/방향 누락을 합성 검사했다. UI에서 원본 수치와 누락·오류·읽기 실패·영상 미추출을 구분한다. 원본 EXIF JSON만 읽고 DB 스키마/원본 파일/좌표계는 바꾸지 않는다. 표시 숫자의 자릿수는 실제 측위 정확도 보장이 아니며 datum 변환과 지리적 사실 확인도 아직 없다.

## 연월 타임라인 착수

원래 계획의 타임라인을 기존 폴더 화면에 연결한다. 새 패키지나 별도 DB 스키마 없이 SQLite GROUP BY와 WPF TreeView를 재사용한다. 집계는 선택한 루트 전체의 저장 항목 기준이고 미검증/오류도 제외하지 않고 별도 수로 표시한다. EXIF 달력 시각과 추정 UTC를 임의로 같은 시간대로 바꾸지 않는다. 수집 중에는 목록만 갱신하고 타임라인은 완료/취소 후 갱신해 전체 DB 집계 반복을 줄인다. 실제 아이폰/GPU/HDR 검증과 지도 데이터 작업은 미완료로 유지한다.

미구현 집계 검사가 실패한 후 구현하고 폴더 전체 집계·다른 루트 격리· 추정/오류 분리·윤년/12월/연도 경계·읽기 전용 DB/원본 해시 검사를 통과했다. WPF 205개 합성 항목에서 2페이지 상태로 월을 선택해 첫 페이지로 돌아가는지, 연도/월/직접 기간/전체 복귀/빈 기간/빈 폴더 전환을 확인했다. 같은 루트의 집계는 날짜/페이지 목록 요청이 오래되어도 버리지 않게 분리했고, 트리 선택 복원 이벤트가 페이지를 초기화하지 않게 같은 키를 무시한다. SQL 집계와 트리 월 그룹 전체 생성은 대규모 성능 검증이 아니며 추후 커버링 인덱스/계층 가상화를 검토한다.

## 아이폰 미디어 지원 착수

공식 NuGet에서 최신 안정 버전으로 Magick.NET 15.0.0, LibVLCSharp.WPF 3.10.2, VideoLAN.LibVLC.Windows 3.0.24를 확인했다. 기존 Magick.NET Notice에는 libheif 1.23.6/libde265 1.1.3이 포함돼 있다. HEIC 합성 인코더 부재는 디코더 부재를 뜻하지 않으므로 실제 공개 샘플을 검증한다. 영상은 별도 OS 코덱팩 대신 앱 로컬 VLC를 사용한다. 이번 요청은 사진 보기·영상 재생이며, 영상 촬영일/GPS 전체 추출과 Live Photo 연결, HDR/Dolby Vision 색 정확도 보장은 후속 범위다. 사용자 사진은 자동 검색하지 않는다.

공개 libheif example.heic(1280×854)와 HEIF 확장자 복사본, FFmpeg로 생성한 H.264/AAC MP4 및 HEVC Main10 MOV/MP4 검사에서 표시·실제 영상/음성 디코딩·재생/일시정지/재개/탐색/볼륨·6초 이후 연속 진행·정지·선택 전환/종료·파일 SHA256 불변이 통과했다. 볼륨 반영이 비동기여서 즉시 비교 대신 실제 반영을 기다리도록 검사를 수정했다. HEIC 스트림 읽기는 샌드박스에서 임시 파일 접근 거부가 있었지만 일반 실행 환경에서는 통과했다. 기본 TEMP 쓰기 권한이 필요하며 보안 설정은 변경하지 않았다.

HEVC 합성 파일의 Main10은 ffprobe로 확인했다. HLG/색상 태그 시도만으로 HDR 검증을 완료할 수 없어 생성 스크립트의 해당 태그와 검증 완료 표현을 제거했다. 하드웨어 디코더/스냅샷/종료 과정에 converter·picture allocation·thumbnail clip 로그가 있었으나 재생 시간 진행, 추가 디코딩, 정상 PNG 프레임과 종료 검사는 통과했다. 원인 시점을 완전히 분리한 GPU/4K/HDR 장시간 검증은 남긴다. FFmpeg는 시험 생성 전용이며 앱 런타임에는 포함하지 않는다.

HEIC 임시 파일의 Blob IO 예외를 파일 손상으로 단정하지 않도록 공통 수집기의 오류 분류를 읽기 실패로 보완했다. 사진/영상 경로 검증도 Catalog.ResolveMediaPath로 모아 루트 이탈과 링크/정션 거부를 공통 적용한다.

## WPF 첫 화면 착수

기존 명령행 수집 모듈을 프로젝트 참조로 재사용한다. 별도 MVVM/테마 프레임워크를 추가하지 않고 WPF 기본 컨트롤로 첫 화면을 만든다. 기본 DB는 사용자 LocalAppData/MyPhoto/catalog.sqlite이며 합성 UI 검사는 test-artifacts 내부 DB만 쓴다. 사진은 읽기 전용, 미리보기는 첫 프레임·긴 변 2400px·입력 5천만 픽셀 한도다. 확대율은 이 미리보기 기준이며 원본 해상도를 복원하는 기능이 아니다. 폴더별 조회와 OFFSET 페이지를 추가하되 100만 건 성능 보장으로 표시하지 않는다.

합성 UI 검사에서 205개 항목의 200/5건 페이지, 날짜 범위, 미리보기 핸들 해제, 800% 양방향 스크롤, 오래된 비동기 결과 폐기, 취소 및 수집 중 닫기, 원본 해시 불변이 통과했다. 검사 화면 PNG를 직접 확인했다. 실제 마우스 드래그·폴더/DB 대화상자와 대용량/복수 프레임 사진은 수동/후속 검증으로 남긴다. UI 목록은 현재 선택한 루트로 제한하며 DB 행의 상대 경로가 루트를 벗어나면 미리보기를 거부한다. 개발 실행용 Start-MyPhoto.cmd를 추가하고 배포 설치본이라고 표시하지 않는다.

개발 실행기의 합성 검사도 exit 0이었다. 실행기 자동 복원에서 NU1900이 재발했지만 공식 피드 강제 재조회 후 최종 복원/빌드는 경고 없이 성공했다. 기존 DB 수집 회귀검사도 새 폴더/페이지 조건을 포함해 통과했다.

## 읽기 전용 DB 수집 착수

미완료 HEIC/RAW/영상 검증은 유지한 채 독립적인 읽기 전용 DB 수집을 먼저 구현한다. Magick.NET 15.0.0을 재사용하고 Microsoft.Data.Sqlite 10.0.14 배포 존재를 공식 NuGet에서 확인했다. 새 앱 프로젝트가 아닌 현재 저장소의 명령행 기반 수집 모듈이다. 임의 원본 편집·사용자 사진 자동 검색·GUI는 이번 범위에서 제외한다. 촬영 EXIF는 시간대 없는 달력 시각으로 보존하고 파일 수정일 대체는 UTC·추정 출처를 명시한다. 촬영 시각의 시간대 보정과 ExifTool 전체 태그 통합은 후속 범위다.

시험에서 날짜 상한 생략이 빈 문자열로 변환되어 전체 조회를 막는 문제를 발견해 SQL NULL로 수정했다. 중단 시 첫 파일이 오류일 수도 있으므로 정상 항목이 커밋된 시점에 취소하는 검사로 보완했다. 정상 항목만 증분 건너뛰기하고 오류는 재시도한다. EXIF 배열은 GetValue의 실제 값으로 저장하고 원시 프로필은 Base64로 별도 보존한다. WINPATH 비교에 OrdinalIgnoreCase를 등록해 한글·공백·비ASCII 대소문자 경로의 중복을 방지한다. 원본 전체 픽셀 디코딩이나 100만 건 성능을 검증했다는 뜻은 아니다.

## ExifTool 소스 경계 착수

Git for Windows에 포함된 Perl v5.42.2를 발견했다. 공식 Git 원격에서 13.60 태그가 980409314fddbd83d9092b5c160fafab7f67fd52임을 확인했다. SourceForge 실행 파일 대신 이 고정 소스를 기존 Perl로 실행해 검증한다. 시스템 설치나 원본 사진 접근 없이 기존 합성 시험을 확장한다. 이 방식은 개발 PC 시험용이며 일반 사용자에게 Git 설치를 요구하는 배포 결정이 아니다.

합성 JPEG의 한글/공백 파일명, 남위/서경 GPS 소수 좌표, 촬영일 JSON 재읽기, 디코딩 픽셀 및 ImageDataHash SHA256 동일성, 백업 복원 해시가 통과했다. 기본 샌드박스에서 Git Perl은 MSYS 공유 객체 접근 거부(0xC0000022)로 실패했고 일반 실행 환경 재시도는 통과했다. 관리자 실행이 필요한 앱이라는 뜻은 아니다. NuGet --force --no-http-cache 잠금 복원은 경고 없이 성공했으며 이후 빌드도 경고/오류 0개였다. 실제 RAW/HEIC/영상과 배포 조건 검토는 여전히 남았다.

## 미디어 검증 착수

178a853 기준 독립 검토에서 Standards 0건, Spec 1건(출력 경로 강제 누락)을 확인했다. 시험 출력을 현재 프로젝트 루트의 test-artifacts 하위로 제한하고 기존 디렉터리·링크/정션을 거부하도록 보강한다.

SourceForge의 안내/직접/미러 URL이 모두 ZIP 대신 HTML을 반환했다. 받은 HTML은 실행하지 않았다. ExifTool 검증은 보류하고 기존 Magick.NET으로 두 시험 경계를 우선 검증했다. JPEG 쓰기는 픽셀을 다시 인코딩하므로 앱 원본 적용용 구현으로 채택하지 않는다. 합성 AVIF는 통과했지만 HEIC 인코더가 없어 HEIC 읽기 검증은 하지 못했다. RAW·동영상과 제3자 코덱 전체의 배포 조건은 미완료로 유지한다.

사용자가 읽기/미리보기 및 JPEG 복사본의 백업·쓰기·재읽기·복원 경계를 확인했다. 검토 기준은 178a853이다. ExifTool GitHub 저장소에는 latest 릴리스 API가 없어 공식 홈페이지 링크를 확인했고 Windows 13.60의 SourceForge 배포를 발견했다. Magick.NET Q8 x64는 NuGet 15.0.0으로 고정해 먼저 합성 샘플로 검증한다. 이번 결과는 실제 RAW·동영상·모든 아이폰 파일 지원 입증이 아니다.

## 2026-11-02 인터뷰

본체 한 대, 개인용, 10만~100만 미디어, 내장 디스크와 외장 USB를 대상으로 한다. 일반 이미지·아이폰 형식·카메라 RAW·동영상을 포함한다. 여러 PC 동기화와 NAS는 제외한다.

우선순위는 날짜·지도 검색 정확성이다. 기본 화면은 연도·월 타임라인이며 지도는 별도 화면이다. 한국 시도·시군구는 로컬 경계 데이터로 자동 분류하고 기준 연도를 표시한다. 해외 행정구역과 촬영 당시 옛 지명 복원은 첫 버전에서 제외한다.

GPS 자동 추정도 원하므로 실제 GPS와 후보를 분리하고 사용자 확인을 요구한다. 촬영 날짜가 없으면 파일 수정일을 쓰되 추정 날짜로 구분한다. 추출 가능한 원본 태그와 사용자 보정은 별도로 보존한다.

원본 수정은 DB 보정 후 명시적 적용, 별도 폴더 백업, 용량 확인을 거친다. 기본 정리와 완전 동일 파일 중복 탐지를 포함한다. 얼굴·사물 AI 검색은 제외한다. 온라인 지도·필요한 좌표/지명 요청은 허용하지만 원본과 전체 DB는 전송하지 않는다.

사용자는 프로젝트 경로, 로컬 Markdown 이슈, 기본 상태 이름, AGENTS.md 및 단일 용어집을 선택했다. GitHub push 요청으로 원격 저장소를 지정했지만 이슈 관리 방식을 GitHub Issues로 바꾸라는 요청은 아니므로 로컬 방식을 유지한다.

## 계획과 구현의 경계

.NET 10 WPF/SQLite/WebView2, 캐시 10GB, GPS 후보 30분/1km, 검색 2초 목표는 계획 초안의 기술 기본값이다. 미디어 도구 버전·전체 코덱·지역 데이터 명칭/최신성·실제 성능은 미검증이다. 원본 적용과 실행본 제공은 구현 후 시험 통과가 필요하다.

이번 push는 문서와 개발 지침만 저장한다. 사진·개인 DB·GPS 원자료·기존 진단 폴더·XnView 배포 파일은 포함하지 않는다.
