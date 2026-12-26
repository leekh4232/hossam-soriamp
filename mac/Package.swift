// swift-tools-version:5.9
import PackageDescription

let package = Package(
    name: "SoriAmp",
    platforms: [.macOS(.v14)],
    products: [
        .executable(name: "SoriAmp", targets: ["SoriAmp"]),
    ],
    targets: [
        // 화면과 무관한 순수 로직(재생목록, 태그, EQ 프리셋, 테마 해석)은 테스트할 수 있게 분리함
        .target(name: "SoriAmpCore"),
        .executableTarget(name: "SoriAmp", dependencies: ["SoriAmpCore"]),
        .testTarget(name: "SoriAmpCoreTests", dependencies: ["SoriAmpCore"]),
        // 화면을 띄우지 않고 볼 수 있는 앱 쪽 동작(앨범 정리, 같은 곡 판정)
        .testTarget(name: "SoriAmpTests", dependencies: ["SoriAmp", "SoriAmpCore"]),
    ]
)
