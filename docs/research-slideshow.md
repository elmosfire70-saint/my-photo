# 사진 슬라이드쇼 전환 지연 조사

**재생 중 한 장 선행 읽기와 PNG 왕복 제거를 함께 적용하는 것을 권한다.** 지금은 대기 시간이 끝나야 다음 사진을 읽는다. 타이머를 바꿔도 이 순서가 같으면 읽는 시간은 그대로 더해진다. 첫 사진과 수동 이동은 별도로 디코딩 비용을 줄여야 한다. [재생 코드](../src/PhotoLibrary.Desktop/SlideshowWindow.xaml.cs#L36) · [현재 간격의 의미](slideshow.md)

기준은 `ade2a84`의 [WPF .NET 10 x64](../src/PhotoLibrary.Desktop/PhotoLibrary.Desktop.csproj), [Magick.NET-Q8-x64 15.0.0과 Microsoft.Data.Sqlite 10.0.14](../src/PhotoLibrary.Index/PhotoLibrary.Index.csproj)다. [실측 결과와 구현 순서](upgrade-plan.md)와 아래 공식 자료 근거를 구분한다.

## 현재 경로에서 확인한 사실

- 자동 재생은 타이머가 울리면 타이머를 멈추고, 필요할 때만 200건 페이지를 조회한다. 영상·오류를 제외하고 읽기 가능한 사진을 찾은 뒤 `Photo.Source`를 바꾸고 타이머를 다시 시작한다. 따라서 연속 자동 전환의 소스 교체 간격은 대략 **설정 시간 + 큐 지연 + 페이지 조회·건너뛰기·사진 준비·UI 반영 시간**이다. WPF는 설정 시간보다 이른 실행을 막지만 정시 실행을 보장하지 않는다. [NavigateAsync](../src/PhotoLibrary.Desktop/SlideshowWindow.xaml.cs#L52) · [DispatcherTimer](https://learn.microsoft.com/en-us/dotnet/api/system.windows.threading.dispatchertimer?view=windowsdesktop-10.0)
- [PreviewLoader.Load](../src/PhotoLibrary.Desktop/PreviewLoader.cs#L11)는 경로를 검증하고 읽기 전용으로 연다. 헤더로 원본 5천만 픽셀 제한을 적용하고 첫 프레임 읽기 → 방향 보정 → 긴 변 최대 2400px 축소 → 메모리 PNG 인코딩 → WPF 재디코딩 → 동결을 수행한다. [메인 미리보기](../src/PhotoLibrary.Desktop/MainWindow.xaml.cs#L334)도 같은 함수를 쓴다. PNG 왕복이 존재한다는 사실만으로 가장 느린 단계라고 단정할 수 없다.
- [기존 검사](../src/PhotoLibrary.Desktop/SlideshowSmokeTest.cs#L89)는 1초·2초 설정에서 이동 여부를 검사하지만 `WaitAsync`의 제한은 10초다. 통과해도 정시 전환을 입증하지 않는다. 소스 교체와 실제 표시도 구분한다. [CompositionTarget.Rendering](https://learn.microsoft.com/en-us/dotnet/api/system.windows.media.compositiontarget.rendering?view=windowsdesktop-10.0)은 렌더링 **직전** 이벤트다.

## 검증할 가설과 위험

1. **자동 재생 중 한 장만 선행 읽기.** 현재 사진 표시 직후 기존 백그라운드 로더로 다음 유효 사진을 준비한다. 예상 간격은 큐·UI 비용을 제외하면 `max(설정 시간, 준비 시간)`이다. 준비가 늦으면 현재 사진을 유지하고 같은 작업을 기다린다. 첫 진입은 빨라지지 않는다. 동결한 결과만 UI에 넘기고, 준비 중에는 현재 위치·페이지·건너뛴 수·끝 상태를 바꾸지 않는다. 일시정지·역이동·닫기 후 늦은 자동 전환을 막고 입력 연타로 중복 디코딩이 쌓이지 않는지 확인한다. [Freezable 스레드 공유](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/freezable-objects-overview) · [기존 탐색 규칙](slideshow.md)
2. **PNG 왕복 제거.** 방향 보정과 축소 뒤 `GetPixels().ToByteArray(PixelMapping.BGRA)`를 [BitmapSource.Create](https://learn.microsoft.com/en-us/dotnet/api/system.windows.media.imaging.bitmapsource.create?view=windowsdesktop-10.0)의 배열 오버로드에 넘기고 동결하는 안이다. [Bgra32](https://learn.microsoft.com/en-us/dotnet/api/system.windows.media.pixelformats.bgra32?view=windowsdesktop-10.0)는 sRGB 4바이트이므로 행 간격은 밀집 배열에서 폭 × 4다. 2400² 한 장의 배열만 약 22MiB이며 무복사나 전체 메모리 감소를 전제하지 않는다. 투명도·ICC/CMYK·DPI·방향과 메인 확대 화면을 비교한다. API 근거는 [고정 패키지](../src/PhotoLibrary.Index/packages.lock.json)의 `lib/net10.0/Magick.NET.Core.xml` 중 `PixelMapping.BGRA`, `IPixelCollection.ToByteArray(PixelMapping)`이다.
3. **큰 JPEG만 읽기 단계에서 축소.** 원본 크기 검사를 먼저 통과한 JPEG에 [ImageMagick의 jpeg:size](https://imagemagick.org/defines/)를 적용해 비교한다. 고정 패키지 `Magick.NET-Q8-x64.xml`의 `JpegReadDefines.Size`도 정확한 출력 크기를 보장하지 않으므로 최종 크기 제한과 방향 보정은 유지한다. 대안인 [WPF DecodePixelWidth](https://learn.microsoft.com/en-us/dotnet/api/system.windows.media.imaging.bitmapimage.decodepixelwidth?view=windowsdesktop-10.0)는 한 축만 지정하면 종횡비를 유지한다. 다만 [WIC GetClosestSize](https://learn.microsoft.com/en-us/windows/win32/api/wincodec/nf-wincodec-iwicbitmapsourcetransform-getclosestsize)는 기본 JPEG의 자체 축소를 1/2·1/4·1/8로, PNG는 미지원으로 설명한다. WPF 출력 크기 지정이 곧 모든 코덱의 원본 디코딩 비용 절감이라는 뜻은 아니다. HEIC 등으로 일반화하지 않는다.
4. **뒤쪽 페이지 지연은 분리 검증.** [Catalog.List](../src/PhotoLibrary.Index/Catalog.cs#L143)는 EXIF·프로필 JSON까지 읽는다. 먼저 슬라이드쇼용 열만 읽는 경우를 비교한다. [SQLite OFFSET](https://sqlite.org/rowvalue.html#scrolling_window_queries)은 앞 행을 계산 후 버린다. 깊은 페이지에서 문제가 남으면 고정 폴더와 기간 안에서 다음 행 조건을 `date_text < $date OR (date_text = $date AND relative_path > $path)`로 묶는다. 날짜 내림차순·경로 오름차순이므로 두 열을 한 방향으로 비교하면 안 된다. 이전 페이지는 부등호와 정렬을 모두 뒤집고 표시 순서를 복원한다. [현재 WINPATH 정렬과 스키마](../src/PhotoLibrary.Index/Catalog.cs#L240)를 유지해 합성 DB에서만 복합 인덱스 `(root, date_text DESC, relative_path ASC)` 후보를 [EXPLAIN QUERY PLAN](https://sqlite.org/eqp.html)으로 확인한다. 커서 조건만으로 인덱스 탐색이 보장되지 않는다. [선택한 절대 위치에서 시작](../src/PhotoLibrary.Desktop/MainWindow.xaml.cs#L399)하는 첫 조회는 별도다.

## 비교 기준

[기존 합성 검사](slideshow.md)에 첫 사진·수동 이동·연속 재생을 나누고, 같은 페이지와 경계, 같은 시각의 여러 파일, 큰 JPEG·투명 PNG·공개 HEIC를 구분한다. 한 번에 한 변경만 적용해 준비 단계별 시간, 설정 대비 전환 초과 시간의 중앙값·95백분위, 최대 메모리와 선행 읽기 적중률을 비교한다. 순서·화질·닫기·원본 불변이 깨지거나 개선이 없으면 해당 변경을 제외한다.
