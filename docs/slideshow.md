# 사진·동영상 전체 화면과 혼합 슬라이드쇼

지도는 [기본 창](map.md)에만 표시한다. 동영상은 MOV·MP4·AVI·MKV·WMV를 지원한다. 기존 폴더는 **다시 수집**한다.

## 사용법

1. 폴더 수집과 목록 조회가 끝나면 사진이나 동영상을 선택한다.
2. `전체 화면 (F11)` 또는 F11 키로 선택한 항목을 연다. 동영상은 한 편만 재생한다. 미리보기에서 재생 중이었다면 해당 재생을 멈추고 가능한 경우 보던 위치에서 시작한다. 사진은 더블클릭으로도 열 수 있으며 미리보기의 임시 회전은 적용하지 않는다.
3. `슬라이드쇼`를 누르면 사진과 영상이 섞인 목록을 자동 재생한다. 전체 화면에서도 사진의 `재생` 또는 동영상의 `슬라이드쇼 시작`을 누르면 된다. 영상은 사진 타이머와 무관하게 끝까지 재생하고 다음 항목으로 넘어간다. 탐색 막대와 볼륨을 조절할 수 있다.
4. 사진 간격은 기본 5초이며 1~300초 정수로 입력한다. 전체 화면에서는 `간격 적용`을 누르거나 입력란에서 Enter를 누른다. 잘못된 입력은 기존 설정을 유지한다.
5. Space는 재생/일시정지, 좌우 화살표는 이전/다음이다. 간격 입력란에서 편집 중에는 Space/좌우 키를 텍스트 편집에 사용한다.
6. Esc/F11 또는 `닫기`로 돌아온다. 원래 창의 폴더·선택·기간 입력·페이지·확대 상태는 바꾸지 않는다.

목록에서 상태 열을 정렬하거나 기간 조회가 실패해도 선택 사진의 원래 페이지 위치와 경로를 확인해 연다. 선택한 첫 사진을 읽을 수 없거나 목록이 달라졌다면 다른 사진을 대신 보여주지 않는다. Esc로 돌아가 원본과 목록을 확인한다. 이후 이전/다음 이동 순서는 페이지 내 상태 정렬이 아닌 기존 DB 날짜·경로 순서다.

선택 위치에서 시작해 **목록에 적용된 폴더·날짜·지역·앨범 등 검색 조건**으로 이어진다. 200건 페이지를 넘어 이동하며 모든 항목을 메모리에 모으지 않는다. 이동 중 미검증·오류·읽지 못한 항목은 건너뛴다. 마지막 항목에서 멈추며 다시 재생하면 처음부터 시작한다. 자동 반복은 하지 않는다.

사진은 검은 배경에 비율을 유지해 화면에 맞춘다. 사진 미리보기는 긴 변 최대 2400px, 입력 5천만 픽셀 제한을 유지한다. 영상은 이 PC에서 가속 디코딩 오류를 줄이기 위해 소프트웨어로 해독한다. 특수 코덱·DRM·4K 고프레임 영상의 재생과 HDR 색상 정확도는 보장하지 않는다.

자동 재생 중 다음 한 건의 사진은 미리 읽고 동영상은 경로와 파일 정보만 준비한다. 이동 시 경로·크기·수정 시각을 확인하고 변경된 경우 다시 읽는다. 일시정지·역방향·종료 시 이전 준비 결과로 자동 전환하지 않는다. 원본을 수정하거나 이동하지 않는다.

일반 불투명 sRGB 이미지 중 별도 색 프로필이 없는 경우 메인 화면과 슬라이드쇼가 PNG 중간 압축 없이 픽셀을 직접 전달한다. 나머지는 기존 변환 방식을 유지한다.

전체 화면에서 바꾼 간격은 원래 창에도 반영되지만 앱 재시작 시 기본 5초로 돌아온다. 기존 OFFSET 조회를 재사용하므로 아주 뒤쪽 페이지의 대규모 탐색 성능은 아직 보장하지 않는다. 수집/조회 중에는 시작을 막으며, 다른 프로세스의 DB 갱신까지 고정한 장기 스냅샷은 아니다.

## 검증

0.10.0의 `--iphone-test`는 기존 시험용 MP4로 AVI(MPEG-4/MP3)·MKV(H.264/AAC)·WMV(WMV2/WMA2)를 생성한다. VLC의 표시 프레임·오디오 버퍼, MKV 전체 화면 이어보기, HEIC → MOV → 손상 MP4 건너뛰기 → HEIF → MKV 순서, 일시정지·마지막 항목·종료를 검사한다.

저장소 루트에서 다음 명령을 실행했다. 사용자 사진 대신 합성/공개 시험 자료만 사용한다.

```powershell
E:/tools/dotnet10/dotnet.exe build src/PhotoLibrary.Desktop -c Release --no-restore
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --slideshow-test test-artifacts/slideshow-ui-verified
E:/tools/dotnet10/dotnet.exe src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --smoke-test test-artifacts/slideshow-regression-ui
E:/tools/dotnet10/dotnet.exe run --project src/PhotoLibrary.Index -c Release --no-restore -- --self-test test-artifacts/slideshow-regression-catalog
```

빌드는 경고/오류 0개이며 위 검사는 모두 exit 0이었다. 새 UI 검사는 203개 합성 사진과 오류/영상/미검증 항목, 다른 기간·다른 루트로 전체 화면 비율·자동 재생 없는 진입·실제 1초/2초 타이머·일시정지·간격 오류·최대 간격 300초·페이지 경계/역방향·읽기 실패 건너뛰기·끝에서 정지/재시작·Esc·닫는 중 늦은 결과·빈 기간·원본 SHA-256 불변을 확인했다.

검사를 반복할 때는 test-artifacts 아래의 새 출력 폴더 이름을 사용한다. 기존 출력 폴더를 덮어쓰지 않는다.

`test-artifacts/slideshow-ui-final/fullscreen.png`와 기존 UI 검사 화면을 직접 확인했다. 실제 다중 모니터·실제 마우스 더블클릭·장시간 슬라이드쇼는 수동 검증으로 남긴다.

공개 HEIC/HEIF와 합성 MOV/MP4의 기존 검사도 `--iphone-test test-artifacts/slideshow-regression-iphone test-artifacts/iphone-media-final`로 실행해 exit 0이었다. 실제 디코딩/재생/원본 해시는 통과했지만 기존 D3D11 picture allocation/converter/thumbnail 로그는 계속 관찰됐으며 이번 변경에서 해결했다고 주장하지 않는다.
