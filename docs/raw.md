# RAW 사진 보기

앱을 닫고 다시 실행한 뒤 RAW가 있는 폴더를 선택한다. 이전에 수집한 폴더라면 **다시 수집**을 누른다. 기존 미검증 항목과 읽기 오류는 다시 처리한다. 원본 변경이나 JPEG 파일 생성, 시스템 코덱 설치는 필요 없다.

- 목록에서 **RAW · 형식명**을 선택한다. 카메라·렌즈·초점 거리·조리개·노출 시간·ISO 등 읽을 수 있는 항목을 표시한다. 날짜와 GPS는 원본 EXIF를 사용한다. 촬영일이 없으면 파일 수정 UTC를 추정값으로 표시하며 GPS가 없으면 위치를 만들지 않는다. 모든 제조사 태그를 보관하는 기능은 아니다.
- 내장 JPEG의 긴 변이 1600px 이상(원본이 작으면 원본 긴 변 기준)이면 먼저 사용한다. 없거나 작거나 읽을 수 없으면 RAW 직접 해독을 시도한다. 해독 대상은 5천만 픽셀 이하이며 미리보기·전체 화면·슬라이드쇼는 긴 변 최대 2400px이다. 고해상도 RAW라도 조건에 맞는 내장 JPEG는 사용할 수 있다.
- 미리보기 색감·노출·잘리는 범위는 제조사 현상 결과와 다를 수 있다. 헤더 판독과 이미지 해독은 별개여서 촬영 정보가 있어도 미리보기가 실패할 수 있다. 미지원 기종·압축 방식이나 손상 파일은 다른 사진으로 이동해 계속 탐색한다.

## 시험과 범위

공개 시험 자료로 Canon EOS 40D sRAW(CR2), EOS R6(CR3), Nikon D3S(NEF), Sony ILCE-7S(ARW), Canon PowerShot S2 IS CHDK 및 iPhone 12 Pro(DNG)를 확인했다. 각 기종의 모든 설정, 다른 기종, 모든 ProRAW 변형 및 HDR 색 정확도를 보장하지 않는다.

개인 PC용 개발 버전의 로컬 구성은 Magick.NET Q8 x64 15.0.0에 포함된 LibRaw 0.22.2와 [MetadataExtractor 2.10.0](https://www.nuget.org/packages/MetadataExtractor/2.10.0)이다. 제3자 재배포 검토 및 별도 설치판은 범위 밖이다.

검사용 파일은 저장소에 넣지 않는다. [rawpy 시험 폴더](https://github.com/letmaik/rawpy/tree/main/test)의 RAW_CANON_40D_SRAW_V103.CR2, iss030e122639.NEF 및 [raw.pixls.us](https://raw.pixls.us/)에서 내려받은 4661.CR3, 1582.ARW, 943.DNG를 test-artifacts/phase8-samples 아래에 둔다. 추가로 4264.DNG와 첫 CR2의 회전·GPS 시험 사본 rotated.CR2가 있으면 함께 검사한다. 시험 명령과 사본 작성 방법은 [결정 기록](../context-notes.md)을 참조한다.
