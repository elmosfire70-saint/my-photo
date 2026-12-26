# 아이폰 사진·영상 지원

2026-11-02 공식 NuGet 피드의 최신 안정 패키지를 확인하고 고정했다. 사진 보기와 영상 재생을 추가한 개발 버전이며 일반 배포·모든 아이폰 파일 호환성을 보장하는 제품 인증은 아니다.

## 사용

실행 중인 앱을 닫고 바탕화면의 내 사진함 실행.cmd로 다시 실행한다. 폴더를 선택하거나 다시 수집하면 예전에 미검증이던 HEIC/HEIF·MOV/MP4 항목을 다시 처리한다. 원본을 변환·수정하지 않으며 Windows HEVC 코덱팩/VLC 프로그램을 시스템에 설치하지 않는다.

- HEIC/HEIF 사진은 기존 이미지와 같이 미리보기·확대·스크롤/이동을 지원한다. 입력 5천만 픽셀/긴 변 2400px 미리보기 한도는 유지한다.
- MOV/MP4/AVI/MKV/WMV는 선택 시 로컬 파일만 최대 5초간 분석하고 자동 재생하지 않는다. 재생/계속, 일시정지, 정지, 탐색, 볼륨을 제공한다. [F11 전체 화면과 혼합 슬라이드쇼](slideshow.md)에서도 볼 수 있다.
- 수집 시 로컬 runtime/ffmpeg-fixtures-8.1.2 아래 고정 해시의 ffprobe를 사용한다. Apple QuickTime creationdate → 컨테이너 creation_time(생성일) → 파일 수정 UTC(추정) 순으로 표시한다. 시차를 따로 보관하며 날짜는 태그의 달력 날짜 기준이다. 기기·해상도와 ISO 6709 부호 있는 십진도 위경도 태그를 읽는다. 시간대와 측지기준을 추측하지 않는다. 도구 누락·실패 시 GPS 미추출과 추정 날짜를 표시하고 다음 수집 때 다시 시도한다. 추출 대상은 일부 태그이며 도분초 형식의 영상 위치와 모든 영상 트랙을 지원하지 않는다.
- 실제 아이폰 ProRAW·모든 HEIC 변종·4K/60fps·HDR/Dolby Vision 색상·gain map·장시간 재생·모든 하드웨어 호환성은 별도 검증이 필요하다.

## 4K 재생 검사 (0.10.2)

미리보기·F11·혼합 슬라이드쇼는 같은 재생기를 사용한다. 3840×2160 이상의 픽셀 수인 H.264·HEVC는 VLC 하드웨어 디코딩을 요청한다. 실제 사용 여부는 GPU·드라이버와 코덱 프로필에 따라 다르다. WPF 창의 그래픽 설정은 바꾸지 않는다. 다른 영상은 소프트웨어 디코딩으로 재생하고 직접 렌더링을 끈다. VLC 출력 단계에서 늦은 프레임도 표시하므로 장치가 지속적으로 느리면 표시 지연이 생길 수 있다. 탐색 손잡이는 놓을 때 한 번만 이동한다.

프로젝트 루트의 test-artifacts 폴더에 고정 FFmpeg로 합성 영상을 만든다. 기존 파일을 덮어쓰지 않는다. 출력 폴더는 매번 새 이름을 사용한다.

    $ff = './runtime/ffmpeg-fixtures-8.1.2/ffmpeg-8.1.2-essentials_build/bin/ffmpeg.exe'
    & $ff -nostdin -v error -n -f lavfi -i testsrc2=size=3840x2160:rate=60 -f lavfi -i sine=frequency=440:sample_rate=48000 -t 12 -c:v libx265 -preset ultrafast -x265-params pools=6:log-level=error -pix_fmt yuv420p10le -tag:v hvc1 -crf 23 -c:a aac -ac 2 test-artifacts/uhd60.mov
    & $ff -nostdin -v error -n -f lavfi -i testsrc2=size=3840x2160:rate=30 -f lavfi -i sine=frequency=440:sample_rate=48000 -t 12 -c:v libx264 -preset ultrafast -threads 6 -crf 22 -c:a aac -ac 2 test-artifacts/uhd30.mp4
    & $ff -nostdin -v error -n -f lavfi -i testsrc2=size=3840x2160:rate=60 -f lavfi -i sine=frequency=440:sample_rate=48000 -t 12 -c:v libx264 -preset veryfast -threads 8 -crf 23 -c:a aac -ac 2 test-artifacts/avc60.mp4
    dotnet build src/PhotoLibrary.Desktop -c Release
    dotnet src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --playback-test test-artifacts/runavc60 avc60.mp4
    dotnet src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --playback-test test-artifacts/run60 uhd60.mov
    dotnet src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --playback-test test-artifacts/run30 uhd30.mp4

12초 합성 영상 전용 검사다. F11에서 1초 예열 후 9초간 VLC 표시율(명목의 95% 이상), 재생 시작부터 측정 종료까지 누적 손실 0장, 통계 갱신 간격(600ms 미만), 오디오 버퍼 증가를 검사하고 드래그·뒤로 탐색·일시정지·재개를 확인한다. 통계는 묶음으로 갱신돼 갱신 간격이 화면 정지 시간을 뜻하지 않는다. CPU 초는 모든 스레드 합계다. 실제 GPU 사용은 VLC의 Using D3D11VA 기록과 별도 nvidia-smi dmon -s u의 dec 열로 확인한다.

### 10분 연속 시험

위 avc60.mp4를 반복해 단일 605초 파일로 만든다. 재생 검사에서 605초 이상은 짧은 탐색 검사 대신 예열 후 600초 동안 연속 재생한다. 합성 파일과 시험 복사본에 약 4GB가 필요하다.

    & $ff -nostdin -v error -n -stream_loop 50 -i test-artifacts/avc60.mp4 -map 0:v -map 0:a -c:v copy -af aresample=async=1 -c:a aac -t 605 test-artifacts/avc-long103.mp4
    dotnet src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --playback-test test-artifacts/probe-soak103 avc-long103.mp4

30초마다 표시·손실·오디오 버퍼의 누적 수, 통계 갱신 최대 간격과 프로세스 전용 메모리를 출력한다. 음소거 검사이므로 스피커 음질이나 입 모양과 소리의 일치는 측정하지 않는다.

## Live Photo

기존 DB는 **검색 최적화…**에서 새 백업 경로를 선택하고 v4로 전환한 뒤 사진과 영상 폴더를 각각 다시 수집한다. 새 DB는 최초 수집으로 충분하다. 다른 등록 폴더에 있고 파일명이 달라도 같은 DB에 두 파일을 수집하면 된다.

- 목록의 **LIVE 사진**을 선택하고 미리보기 아래 **▶ LIVE 재생**을 누른다. 연결된 영상은 현재 검색 범위 밖에 있어도 재생된다. 종료하면 같은 사진으로 돌아온다. **사진으로** 또는 정지 버튼으로 도중에 돌아올 수 있다.
- **LIVE 영상**은 기존 동영상처럼 직접 열 수 있다. 파일 두 개의 날짜·앨범·별점·목록 건수는 그대로 유지한다. 혼합 슬라이드쇼에서는 조회된 사진과 영상이 각각 목록 순서에 따라 표시된다.
- [Apple의 연결 방식](https://developer.apple.com/videos/play/wwdc2016/501/?time=2225)에 따라 JPEG·HEIC·HEIF의 Apple MakerNote 0x0011과 MOV·MP4의 com.apple.quicktime.content.identifier를 비교한다. 표준 하이픈 UUID 형식만 사용한다. 이름이나 촬영 시각으로 추정하지 않는다.
- 내보내기 중 식별자가 제거된 경우, 짝이 없거나 같은 식별자의 항목이 중복된 경우에는 자동 연결하지 않는다. 겹치는 등록 폴더와 이전 경로의 잔존 기록도 중복으로 본다. 원본이 오프라인이면 기존 표시가 남아도 재생할 수 없다. 재생 전 경로·크기·수정시각을 검사하며 크기와 수정시각이 모두 같은 교체는 구별하지 못한다.

## 엔진·라이선스·해시

- [Magick.NET 15.0.0](https://github.com/dlemstra/Magick.NET/releases/tag/15.0.0). 배포 Notice에 libheif 1.23.6/libde265 1.1.3이 포함돼 있다. HEIC 인코더 없음과 디코더 없음은 다르며 이번에 실제 파일 읽기를 검증했다.
- [LibVLCSharp.WPF 3.10.2](https://www.nuget.org/packages/LibVLCSharp.WPF/3.10.2)와 [VideoLAN.LibVLC.Windows 3.0.24](https://www.nuget.org/packages/VideoLAN.LibVLC.Windows/3.0.24). 앱 폴더의 libvlc/win-x64를 명시해 로드하며 설치된 전역 VLC를 사용하지 않는다. 실제 엔진 버전도 검사한다.
- WPF nupkg SHA-256 `CE90B276CB78D5572B3E1053F9BF41BAC3D18FDF5851332F9E0C2C057932341F`.
- Windows native nupkg SHA-256 `3DA3F37EE2B2B10E5C788D830A3B513658C36521EA1B0F966ED86EB69F41EF3C`.
- NuGet 잠금 파일에 전이 의존성과 contentHash를 보관했다. LibVLCSharp/Windows 패키지에는 LGPL-2.1 계열 표기가 있다. Magick.NET의 Apache-2.0 표기와 libheif/libde265 등 내장 구성요소의 별도 조건을 구분한다. 모든 플러그인의 배포 조건을 일괄 보장하지 않으며 설치본 재배포 전 전체 고지 검토가 남아 있다.

## 재현

저장소 루트에서 실행한다. 출력 폴더는 새 test-artifacts 하위 경로여야 한다.

```powershell
E:/tools/dotnet10/dotnet.exe restore src/PhotoLibrary.Desktop --locked-mode
E:/tools/dotnet10/dotnet.exe build src/PhotoLibrary.Desktop -c Release --no-restore
./tools/New-IphoneFixtures.ps1 -Ffmpeg 'PATH_TO_TRUSTED_FFMPEG.exe' -Output test-artifacts/iphone-media-final
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --iphone-test test-artifacts/iphone-final-local test-artifacts/iphone-media-final
```

FFmpeg는 시험 파일 생성에만 필요하다. 앱 실행에는 필요 없다. 이번에는 [FFmpeg 공식 다운로드](https://ffmpeg.org/download.html)가 안내하는 [Gyan Windows 빌드](https://www.gyan.dev/ffmpeg/builds/)의 8.1.2 essentials ZIP을 별도 runtime에만 풀었고 게시 SHA-256 `DB580001CAA24AC104C8CB856CD113A87B0A443F7BDF47D8C12B1D740584A2EC`과 비교했다. 시스템 PATH/코덱/보안 설정은 변경하지 않았다. 시험 생성기는 신뢰하는 로컬 FFmpeg 경로를 명시해야 한다.

공개 HEIC는 [libheif examples/example.heic](https://github.com/strukturag/libheif/blob/master/examples/example.heic)다. SHA-256 `7F8B363E4936C0666A25F64F3A92FDA10BD8E5453BE4592530B65A55DD98F3F2`가 다르면 생성 스크립트가 중단한다. 동영상은 320×180/24fps/8초 합성 무늬와 AAC 시험음으로 생성했고, 앱 검사는 음소거로 수행했다. HEVC Main10/yuv420p10le/hvc1은 ffprobe로 확인했다. HDR 태그를 넣으려던 중간 파일도 HDR 색상 검증 완료로 취급하지 않았다.

## 검증과 한계

- 공개 HEIC/HEIF 복사본의 1280×854 메타데이터와 WPF 픽셀 미리보기 확인.
- H.264/AAC MP4, HEVC Main10 MOV/MP4에서 실제 영상/음성 디코딩 통계, PNG 프레임 저장/크기, 일시정지·탐색·비동기 볼륨 반영·재개 후 6초 이후 시간/추가 디코딩·정지 확인.
- 손상 영상 오류, 사진 선택 시 영상 중단, 재생 중 창 종료, 읽기 전용 시험 원본 전체의 SHA-256 불변 확인.
- 기존 WPF `--smoke-test test-artifacts/desktop-iphone-regression-01`과 수집 `--self-test test-artifacts/catalog-iphone-regression-01`은 exit 0. 빌드는 경고/오류 0개.
- 최종 앱 로컬 엔진 검사 `--iphone-test test-artifacts/iphone-final-local test-artifacts/iphone-media-final`도 exit 0이었다. Blob IO 오류 분류 보완 후 기존 WPF/수집 검사를 각각 desktop-iphone-final/catalog-iphone-final 새 출력으로 다시 통과했다.
- HEIC 스트림은 제한된 샌드박스의 임시 파일 접근에서 Permission denied로 실패했고 같은 파일을 일반 실행 환경에서 처리하면 통과했다. 정상 TEMP 쓰기 권한이 필요하며 관리자 권한 필수라는 뜻은 아니다.
- 일부 GPU/snapshot/정지 과정에 converter·picture allocation·thumbnail clip 로그가 발생했다. 재생 진행·추가 프레임·정상 PNG 저장은 통과했지만 발생 시점/장시간 GPU 안정성은 완전히 분리 검증하지 못했다. 실제 4K/HDR 성능·색상 정확도 보장은 하지 않는다. 스피커의 실제 음질도 음소거 검사 범위 밖이다.

사진·영상·runtime·캐시·DB·시험 출력은 Git에 포함하지 않는다. 앱은 URL 입력 재생을 제공하지 않으며 VLC 메타데이터 네트워크 요청과 자동 자막 검색을 비활성화했다. 사용자 파일을 외부로 업로드하는 코드나 원본 쓰기 기능은 추가하지 않았다.
