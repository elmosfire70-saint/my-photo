# 사진함 구현 검토

기준은 계획 178a853부터 구현 ade2a84까지 16개 커밋·70개 파일이다. 아래 줄 번호와 명세 인용은 **ade2a84 시점**이다. Desktop은 src/PhotoLibrary.Desktop, Index는 src/PhotoLibrary.Index다. 정적 검토이며 사용자의 원본이나 DB로 오류를 일으켜 보지 않았다. [우선순위와 검증 계획](upgrade-plan.md)은 별도로 관리한다.

## Standards

명시 기준과 충돌하는 지점 3건이다.

1. **시험 격리.** plan.md:57 “사용자 설정을 읽거나 쓰지 않는다.” Desktop/Program.cs:19–35의 `new MainWindow(database, onlineMaps: !testing)` 이후 MainWindow.xaml.cs:50–51의 `Loaded += async ... RunDailyBackupAsync()`가 검사보다 먼저 등록된다. UiSmokeTest:18–23, SlideshowSmokeTest:20–24, MapSmokeTest:47–51, IphoneSmokeTest:17–23에서 잘못된 OUT을 거부하기 전에 기존 폴더 설정을 읽고 백업을 시작할 가능성이 있다. 일반 실행 시 발견한 데이터 손상은 아니다.
2. **기능 명세.** docs/agents/issue-tracker.md:5–8의 `.scratch/<feature>/spec.md`와 로컬 이슈 규칙에 비해 슬라이드쇼는 이슈만 있고 지도·백업은 기능별 명세/이슈가 없다. .scratch/location/spec.md:11은 당시 지도 제외 범위다.
3. **문서 일관성.** docs/agents/domain.md:5의 충돌 표시 원칙에 비춰 README.md:11과 docs/gps-metadata.md:3의 “지도 … 아직 제공하지 않는다”는 docs/map.md:3–5와 다르다. 현재 선택 사진 핀은 지원하고 행정구역·지도 검색은 미지원이다.

유지보수 판단 6건이다. 해당 기능을 수정할 때만 함께 정리한다.

1. MainWindow.xaml.cs:306,315–321과 MapPane.xaml.cs:54–63의 `GpsMetadata.Read(row.ExifJson)` 중복, 지도는 기준 확인을 위해 다시 파싱한다. 위치 판정 결과 한 개를 공유한다.
2. MainWindow.xaml.cs:399–400과 SlideshowWindow.xaml.cs:27–31,68의 `_database, _root, _listedFrom, _listedTo` 등이 여러 메서드에서 순서를 바꿔 전달된다. 적용된 조회 조건을 하나로 보존한다.
3. MainWindow.xaml.cs:107,114,132,143,156,174의 `ChooseFolder.IsEnabled = ChooseDatabase.IsEnabled = ...`가 6곳에 흩어진다. 수집/백업의 실행 상태로 한 번만 갱신한다.
4. DailyBackup.cs:57–63, Index/Catalog.cs:277–283에서 `RejectLinks(string path)`가 반복된다. 시험 진입점도 공통 검증을 먼저 적용한다.
5. Index/Catalog.cs:78,107,119,175와 MainWindow.xaml.cs:17은 `file-modified-utc-estimated`와 `exif-original-wall-clock`을 각각 판정한다. 새 영상 날짜 출처를 추가할 때 통계와 표시가 어긋나지 않게 한다.
6. MapPane.xaml.cs:62–63의 `Replace("-", "")`와 tools/probe_sgis_regions.py:57의 `"".join(datum.upper().split())`은 WGS-84 처리 결과가 다르다. 공통 입력·기대값으로 검증한다.

## Spec

동작 불일치 또는 위험 6건, 부분 누락 2건이다. 명백한 범위 초과는 없었다.

| 번호 | 요구와 코드 근거 | 확인할 시나리오와 기대 동작 |
|---|---|---|
| R1 | plan.md:57 “사용자 설정을 읽거나 쓰지 않는다.” Program.cs:19–35, MainWindow.xaml.cs:50–51,98–109 | 위 시험 경로 문제와 동일하다. 가짜 기존 OUT에 시험용 설정과 DB를 놓고 백업 접근 전에 거부해야 한다. |
| R2 | plan.md:69 “현재 폴더/날짜 조건과 선택 위치에서 시작”. MainWindow.xaml:69–81, MainWindow.xaml.cs:219–227,399–400, Catalog.cs:148–155 | 2페이지에서 역전 기간을 적용해 조회가 실패하면 목록은 그대로지만 offset은 0이 된다. 상태 열 정렬도 표시 순서와 DB 순서를 다르게 할 수 있다. F11은 다른 사진을 열지 않아야 한다. |
| R3 | .scratch/desktop/spec.md:6 “저장을 마친 뒤 종료”, docs/desktop-preview.md:20 “현재 파일 저장”. Catalog.cs:123–136 | 메타데이터를 읽고 저장 직전 취소하면 현재 건은 미커밋이다. 이전 커밋은 보존된다. 진행 중 한 건 저장 후 종료할지 명시하고 재개 때 중복이 없어야 한다. |
| R4 | .scratch/iphone/spec.md:6 “재생/일시정지/정지”. MainWindow.xaml.cs:53–54,210–213,297–307, VideoPane.xaml.cs:60–61 | 수집 도중 600ms 갱신으로 목록이 바뀌면 같은 영상을 재선택하며 Stop/Reset할 수 있다. 동일 항목이면 시간과 재생 상태를 유지한다. |
| R5 | docs/timeline.md:10 “직접 기간을 적용하면 트리의 선택을 해제”. MainWindow.xaml.cs:195–206,226–227 | 날짜를 입력만 하고 다음 페이지를 누르면 새 기간의 앞 200건을 건너뛰고 트리가 이전 조건을 가리킬 수 있다. 적용 전에는 기존 조건을 쓴다. |
| R6 | plan.md:57 “실패는 화면에 남기고”. MainWindow.xaml.cs:103–105 | A 백업 실패 → 없는 B 선택 → A 재선택에서 대기 문구가 남고, 기존 B 경유 시 A 재시도 가능성이 있다. DB와 날짜별 결과를 다시 표시한다. |
| R7 | .scratch/desktop/spec.md:9 “축소 여부를 알린다.” PreviewLoader.cs:18–24, MainWindow.xaml.cs:344 | 결과만 2400px인지 원래 2400px인지 구별하기 어렵다. 원본·미리보기 크기와 축소 여부를 함께 표시한다. |
| R8 | docs/slideshow.md:14 “읽기 실패는 건너뛴 개수로 알린다.” SlideshowWindow.xaml.cs:85–97 | 마지막 구간이나 전부 실패 시 개수가 사라진다. 끝·빈 결과에서도 실제 건너뛴 개수를 알린다. |

지도 제공자 설정, 행정구역 검색, DB 복원, RAW, 배포는 기존 후속 범위로 위 건수에서 제외했다.

Standards는 명시 3건·판단 6건으로 시험 격리가 가장 중요하다. Spec은 8건으로 시험 격리와 다른 사진 표시 위험이 가장 중요하다. 두 축에 중복된 항목을 별개 사고로 세지 않는다.
