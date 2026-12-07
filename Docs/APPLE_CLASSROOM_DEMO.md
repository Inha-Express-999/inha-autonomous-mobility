# Mac 관제와 iPhone 승객 앱 수업 시연

Mac의 Unity 관제 앱이 Python 서버를 실행한다. iPhone의 Unity 승객 앱에서 같은 서버로 호출하면 관제의 운행 요청에 표시된다. Mac은 `127.0.0.1:8765`를 사용하고 iPhone은 같은 LAN에 있는 Mac의 IP로 접속한다.

## Mac에서 관제 빌드

1. 시연에 사용할 저장소 작업 트리를 Mac에 준비한다. Git LFS로 관리하는 캠퍼스 에셋도 받는다. Unity Hub에서 **6000.3.21f1**과 iOS Build Support를 설치한다. Mac에서 Xcode를 열어 초기 설정을 완료한다.
2. 저장소 루트에서 Python 3.11 이상의 가상환경을 만든다. Mac에서 새로 만든 환경을 사용한다.

   ```sh
   python3 -m venv .venv
   .venv/bin/python -m pip install -e ./backend
   ```

3. Unity의 **File → Build Profiles**에서 macOS를 활성화한다. 빌드 프로필의 CPU 아키텍처를 시연 Mac에 맞추고 **InhaExpress → Build → PC macOS LAN Demo**를 실행한다.
4. 저장소 안의 `.utmp/apple-demo/InhaMobil.app`을 연다. 이 앱은 체크아웃에서 Python 코드, `.venv`, 지도 파일을 찾는다. 관제 화면 우상단에 표시된 `IP:8765`를 확인한다.

## 무료 Apple 계정으로 iPhone 설치

1. Unity에서 iOS 빌드 프로필을 활성화하고 iOS Player Settings의 SDK가 **Device SDK**인지 확인한다. **InhaExpress → Build → Mobile iOS Xcode Project**를 실행한다.
2. `.utmp/apple-demo/iOS/Unity-iPhone.xcodeproj`를 Xcode에서 연다. **Xcode → Settings → Accounts**에 개인 Apple 계정을 추가한다.
3. `Unity-iPhone` 타깃의 **Signing & Capabilities**에서 **Automatically manage signing**을 켜고 **Personal Team**을 선택한다. 기본 Bundle Identifier `kr.ac.inha.inhamobil.demo`가 이미 등록되어 있으면 본인 고유 값으로 바꾼다.
4. iPhone을 USB로 연결하고 기기에서 Mac을 신뢰한다. Xcode가 요청하면 iPhone의 **설정 → 개인정보 보호 및 보안 → 개발자 모드**를 켜고 재시동 후 확인한다. Xcode 실행 대상에 연결한 iPhone을 선택하고 **Run**으로 설치한다.

무료 Personal Team의 프로비저닝 프로필은 발급 후 **7일** 동안 유효하다. 수업 날짜가 유효기간 안에 들어가도록 설치하고, 만료되면 Xcode에서 다시 빌드·설치한다. [Apple 계정 및 Personal Team](https://developer.apple.com/help/account/basics/about-your-developer-account/) · [Xcode 실기기 실행](https://developer.apple.com/documentation/xcode/running-your-app-on-simulated-or-physical-devices)

## 수업 직전 리허설

1. Mac과 iPhone을 서로 통신 가능한 같은 Wi-Fi에 연결한다. 학교 Wi-Fi가 기기 간 연결을 막으면 같은 개인 공유기나 별도 기기의 핫스팟에 두 기기를 연결한다.
2. iPhone 승객 앱에 관제에 표시된 `IP:8765`를 입력하고 **연결**을 누른다. iOS가 **로컬 네트워크** 접근을 묻는 경우 허용하고, 연결이 실패하면 한 번 더 누른다.
3. Mac 관제에서 운행을 시작한다. iPhone에서 서로 다른 두 거점을 골라 **차량 호출**을 누른 뒤 Mac에서 같은 요청의 배정과 차량 움직임을 확인한다. iPhone에서 본인 요청의 상태 갱신을 확인한다.
4. Mac 자체의 연결을 확인하려면 `curl -fsS http://127.0.0.1:8765/v1/desktop/info`를 실행한다. iPhone Safari에서 `http://<Mac-IP>:8765/v1/desktop/info`가 열리면 같은 `run_id`인지 확인한다. Safari는 열리는데 앱만 실패하면 iPhone 설정에서 Inha Mobil의 로컬 네트워크 접근을 확인한다.

웹으로 시연할 때는 Mac 브라우저에서 `http://127.0.0.1:8765/demo/`를 열 수 있다. 웹은 2D 지도와 알고리즘 비교 화면을 제공한다. iPhone 승객 화면과 Unity 3D 관제를 함께 보여줄 때는 위 네이티브 앱 구성을 사용한다.

iOS 내보내기는 Unity에 네 자리 `VERSION`을 사용하고 Xcode의 `CFBundleShortVersionString`에는 앞 세 자리를 기록한다. 내부 iOS 시연 빌드 번호는 `1`이다. 빌드 기록은 `.utmp/apple-demo/InhaMobil.app.build-info.txt`와 `.utmp/apple-demo/iOS/build-info.txt`에서 확인한다. `source_head`는 빌드 당시 Git HEAD이며 작업 트리 수정분은 실행 파일에 포함될 수 있다. Mac 실행 파일과 Xcode 내보내기, iPhone 서명·LAN 연결·렌더링 성능은 Mac과 iPhone에서 확인한다.
