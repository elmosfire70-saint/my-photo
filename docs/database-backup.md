# 사진함 DB 수동 백업

사진 폴더 수집이 끝나면 상단 `DB 백업…`에서 별도 폴더와 새 `.sqlite` 파일 이름을 선택한다. 기존 파일은 덮어쓰지 않으므로 이름을 바꿔야 한다. 백업 중에는 폴더/DB 변경과 추가 백업을 막으며 완료 후 종료할 수 있다. 저장 성공뿐 아니라 무결성 검증까지 통과해야 완료로 표시한다.

이 파일은 사진함 메타데이터 DB의 백업이다. 원본 사진·동영상·지도 캐시는 포함하지 않는다. DB 안에 파일 경로·EXIF·GPS가 있으므로 개인 자료로 취급하고 공유 저장소나 Git에 올리지 않는다. 원본과 다른 디스크에 보관하면 원본 디스크 장애 위험을 줄일 수 있다.

단순 DB 파일 복사 대신 [Microsoft.Data.Sqlite 공식 백업 API](https://learn.microsoft.com/dotnet/standard/data/sqlite/backup)를 사용한다. WAL에 커밋된 변경도 포함한 일관된 스냅샷을 만들고 같은 대상 디렉터리의 작업 전용 임시 파일에서 `PRAGMA integrity_check`와 사진함 식별자 검사를 통과한 뒤 새 이름으로 이동한다. 링크 경로·기존 대상·원본 덮어쓰기는 거부한다. 정상적으로 처리되는 실패에서는 작업 소유 임시 파일만 제거한다. 강제 종료/전원 차단 시 숨김 임시 파일이 남을 수 있으며 다음 실행에서 임의 삭제하지 않는다.

앱은 작업 중 응답하도록 백그라운드에서 실행하지만 API 자체는 단계별 취소를 제공하지 않는다. 다른 프로그램에서 DB를 쓰는 중이라면 백업 완료를 기다려야 할 수 있다. 전체 디스크 용량 사전 예약·대용량 소요 시간·전원 차단 시험은 아직 하지 않았다. 저장 실패는 완료로 표시하지 않는다.

## 명령행과 검증

```powershell
dotnet run --project src/PhotoLibrary.Index -c Release --no-restore -- backup SOURCE.sqlite NEW_BACKUP.sqlite
dotnet run --project src/PhotoLibrary.Index -c Release --no-restore -- --self-test test-artifacts/backup-new
dotnet src/PhotoLibrary.Desktop/bin/Release/net10.0-windows/PhotoLibrary.Desktop.dll --smoke-test test-artifacts/backup-ui-new
```

## DB 복원과 장애 복구

1. 수집과 백업이 끝나면 **DB 복원…**에서 본인이 만든 수동 또는 일일 백업을 고른다. **DB 위치…**는 이번 실행에 사용할 작업 DB를 지정하는 기능이므로 백업 자체를 지정하지 않는다.
2. 여유 공간을 확인하고 SQLite로 별도 작업 DB를 만든다. 식별자·버전·테이블 정의·무결성·날짜·등록 폴더와 최신 항목의 EXIF를 확인한다. GPS 표시는 한 건의 참고값이다.
3. 경로·건수·날짜 범위를 확인하고 **예**를 누른다. 기본값은 아니요다. 취소하면 기존 DB를 유지한다. 승인 후에는 앱을 다시 켜도 복원본을 사용한다.
4. 상단 등록 폴더 목록에서 재수집 없이 저장된 목록을 확인한다. 사진 보기에는 원본 드라이브가 필요하다. 복원본은 별도 DB여서 일일 백업도 별도로 생성된다.
5. **이전 DB**는 직전 DB가 있었다면 재검증하고 승인 후 그 경로로 돌아간다. 서로 다른 DB의 변경을 병합하지 않는다. 기존 DB와 백업은 자동 삭제하지 않는다.

시작 시 설정된 DB의 손상·누락·잠금 등으로 검증이 실패하면 수집과 자동 백업을 보류한다. 분리된 드라이브는 먼저 연결하고 앱을 다시 연다. 해결되지 않으면 이전 DB 또는 정상 백업에서 복원한다. 최초 기본 DB가 없는 경우는 신규 설치와 구별할 수 없어 시작 안내를 제공한다. 백업 없는 데이터 복구나 사진 원본 복원은 지원하지 않는다.

복원본은 `%LOCALAPPDATA%\MyPhoto\restored-<고유값>.sqlite`에 저장한다. 승인 후 같은 디렉터리에서 임시 설정을 `recovery.json`으로 교체한다. 잠금 파일로 복원 동시 실행을 막는다. 강제 종료 시 미연결 후보나 임시 파일이 남을 수 있다. 실제 전원 차단과 디스크 고장은 검증하지 않았으므로 백업은 별도 저장 장치에 보관한다.

## 일일 자동 백업

`자동 백업 폴더…`에서 기존 폴더를 선택하면 설정을 `%LOCALAPPDATA%\MyPhoto\backup-settings.json`에 보관한다. 사용자가 선택하기 전에는 꺼져 있으며 실제 백업 위치를 임의 지정하지 않는다. `자동 백업 끄기`는 설정만 해제하고 기존 백업은 삭제하지 않는다. 설정 실패나 백업 실패는 전용 상태줄과 툴팁에 표시한다.

설정 후 앱 시작·DB 변경·수집 완료와 실행 중 1분 간격으로 로컬 날짜를 확인한다. DB 경로 해시와 날짜로 파일을 구분하며 같은 날 파일은 검증 후 유지한다. 오늘 백업 뒤 다시 수집한 내용은 다음 날 백업에 들어간다. 지금 최신 내용을 별도로 보관하려면 수동 백업을 사용한다. 앱이 꺼진 날에는 백업하지 않으며 놓친 날짜를 소급 생성하지 않는다.

백업 폴더 분리/공간 부족/손상 등으로 실패한 DB와 날짜는 같은 실행에서 매분 다시 백업하지 않는다. 폴더를 다시 지정하거나 앱을 재시작하면 재시도한다. 기존 손상 백업을 자동 교체하거나 삭제하지 않으므로 새 폴더 선택 또는 별도 보관 후 수동 조치가 필요하다. 백업은 자동 정리하지 않아 사용자가 용량을 관리해야 한다.

검증은 `integrity_check`와 사진함 식별 검사를 공유한다. 합성 CHECK 위반 자료에서 읽기 전용 핸들이 오류를 보고하지 않는 차이를 확인하여 검증 대상에 RW 연결을 열고 `query_only=ON`으로 SQL 쓰기를 막는다. 시작 DB·이전 DB·일일 백업 재검증에는 쓰기 접근 권한도 필요하다. 복원 입력은 읽기 전용으로 열고 복사본을 검증한다. 원본 사진을 쓰기 가능하게 열지 않는다.

자동 백업 검사는 날짜 주입으로 같은 날 재실행/윤일 다음 날·DB 분리, 설정 재읽기/해제, 기존 손상 보존, 폴더 연결 해제, 실패 후 제어 복귀·반복 재시도 방지·재설정, 종료 대기와 합성 원본 해시를 검증한다. 실제 24시간 경과·전원 차단·동시 앱 두 개·디스크 가득 참의 실물 시험은 아직 하지 않았다.

최종 Release 빌드 0경고/0오류, `--self-test test-artifacts/daily-backup-catalog-final`, `--smoke-test test-artifacts/daily-backup-ui-verified`, `--map-test test-artifacts/daily-backup-map-final`, `--slideshow-test test-artifacts/daily-backup-slideshow-final` 모두 exit 0이다. 자동 백업 화면은 `test-artifacts/daily-backup-ui-verified/daily-backup.png`에서 확인했다.

검증 결과는 Release 빌드 0경고/0오류, `--self-test test-artifacts/backup-catalog-final`, `--smoke-test test-artifacts/backup-ui-final`, `--map-test test-artifacts/backup-map-regression` 모두 exit 0이다. WAL 커밋 반영·기존 대상 보존·손상 DB 거부·CHECK 제약을 위반한 합성 DB의 무결성 실패 시 미공개/임시 정리·원본 해시와 UI 복귀를 확인했다. 화면 캡처는 `test-artifacts/backup-ui-final/window.png`다.
