#!/bin/bash
# Hossam SoriAmp.app 만들기. 사용법: Scripts/build-app.sh [버전]
# 결과: build/Hossam SoriAmp.app (Apple Silicon·Intel 공용, 임시 서명)
set -euo pipefail

cd "$(dirname "$0")/.."
VERSION="${1:-0.1.0}"
NAME="Hossam SoriAmp"
APP="build/$NAME.app"

# 유니버설 빌드는 다른 빌드 시스템을 쓰므로 캐시를 따로 둠(같이 쓰면 swift test가 깨짐)
UNI=(-c release --arch arm64 --arch x86_64 --scratch-path build/universal-cache)
swift build "${UNI[@]}"
BIN="$(swift build "${UNI[@]}" --show-bin-path)/SoriAmp"

rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN" "$APP/Contents/MacOS/$NAME"
# 글꼴은 Windows판과 함께 쓰려고 저장소 맨 위 Resources/Fonts에 둠
cp -R ../Resources/Fonts "$APP/Contents/Resources/Fonts"

# 아이콘
ICONSET="build/AppIcon.iconset"
rm -rf "$ICONSET"
swift Scripts/make-icon.swift "$ICONSET"
iconutil -c icns "$ICONSET" -o "$APP/Contents/Resources/AppIcon.icns"
rm -rf "$ICONSET"

cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleDevelopmentRegion</key><string>ko</string>
    <key>CFBundleLocalizations</key><array><string>ko</string></array>
    <key>CFBundleName</key><string>${NAME}</string>
    <key>CFBundleDisplayName</key><string>${NAME}</string>
    <key>CFBundleIdentifier</key><string>io.github.leekh4232.soriamp</string>
    <key>CFBundleExecutable</key><string>${NAME}</string>
    <key>CFBundleIconFile</key><string>AppIcon</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleShortVersionString</key><string>${VERSION}</string>
    <key>CFBundleVersion</key><string>${VERSION}</string>
    <key>LSMinimumSystemVersion</key><string>14.0</string>
    <key>LSApplicationCategoryType</key><string>public.app-category.music</string>
    <key>NSHighResolutionCapable</key><true/>
    <key>SoriAmpSingleInstance</key><true/>
    <key>NSHumanReadableCopyright</key><string>MIT License</string>
    <key>CFBundleDocumentTypes</key>
    <array>
        <dict>
            <key>CFBundleTypeName</key><string>Audio</string>
            <key>CFBundleTypeRole</key><string>Viewer</string>
            <key>LSHandlerRank</key><string>Alternate</string>
            <key>LSItemContentTypes</key>
            <array>
                <string>public.audio</string>
                <string>public.mp3</string>
                <string>public.mpeg-4-audio</string>
                <string>org.xiph.flac</string>
                <string>com.microsoft.waveform-audio</string>
                <string>public.aiff-audio</string>
            </array>
        </dict>
        <dict>
            <key>CFBundleTypeName</key><string>Playlist</string>
            <key>CFBundleTypeRole</key><string>Viewer</string>
            <key>LSHandlerRank</key><string>Alternate</string>
            <key>CFBundleTypeExtensions</key>
            <array><string>m3u</string><string>m3u8</string><string>pls</string></array>
        </dict>
    </array>
</dict>
</plist>
PLIST

codesign --force --deep --sign - "$APP"
echo "완료: $APP"
