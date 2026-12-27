#!/usr/bin/env bash
# Đóng gói APK (không cần Gradle / Android Studio).
#   ANDROID_HOME=<sdk> KEYSTORE=<tệp khóa ký .p12> KEYPASS_FILE=<tệp chứa mật khẩu> mobile/android/build.sh <phiên bản> <tệp apk ra>
# Khóa ký KHÔNG để trong repo. Mất khóa = không phát hành được bản cập nhật cài đè (khách phải gỡ app, mất phiếu chờ chưa gửi).
set -euo pipefail
V="$1"; OUT="$(realpath -m "$2")"; cd "$(dirname "$0")"
BT="$ANDROID_HOME/build-tools/35.0.0"; JAR="$ANDROID_HOME/platforms/android-35/android.jar"
IFS=. read -r a b c <<<"$V"; CODE=$(( a * 10000 + b * 100 + c ))
W="$(mktemp -d)"; trap 'rm -rf "$W"' EXIT
mkdir -p "$W/assets/www" "$W/cls" "$W/dex"
cp ../www/{index.html,app.css,core.js,app.js,jsQR.js,jsQR.LICENSE.txt} "$W/assets/www/"
"$BT/aapt2" compile --dir res -o "$W/res.zip"
"$BT/aapt2" link ${DEBUG:+--debug-mode} -o "$W/a.apk" -I "$JAR" --manifest AndroidManifest.xml -A "$W/assets" --version-code "$CODE" --version-name "$V" --min-sdk-version 24 --target-sdk-version 35 "$W/res.zip"
javac -nowarn -encoding UTF-8 --release 11 -classpath "$JAR" -d "$W/cls" src/app/garmentstock/kho/*.java
"$BT/d8" --release --min-api 24 --lib "$JAR" --output "$W/dex" $(find "$W/cls" -name '*.class')
(cd "$W/dex" && zip -q "$W/a.apk" classes.dex)
"$BT/zipalign" -f -P 16 4 "$W/a.apk" "$W/b.apk"
mkdir -p "$(dirname "$OUT")"
"$BT/apksigner" sign --ks "$KEYSTORE" --ks-type PKCS12 --ks-pass "file:$KEYPASS_FILE" --out "$OUT" "$W/b.apk"
rm -f "$OUT.idsig"
"$BT/apksigner" verify --verbose "$OUT" | grep -E "Verifies|v2 scheme"
"$BT/aapt2" dump badging "$OUT" | grep -E "^package|sdkVersion|application-label:"
