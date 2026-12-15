; Bộ cài GarmentStock – cài cho người dùng hiện tại, không cần quyền quản trị.
; Build:  makensis -DVERSION=1.0.0 -DSRC=<thư mục publish> -DOUT=<file setup.exe> installer/QuanLyNPL.nsi
;         Bản Quản trị (nhà cung cấp): thêm -DADMIN (publish với -p:Edition=Admin → QuanLyNPL_Admin.exe)
;         Bản Lite – Kho thành phẩm: thêm -DLITE (publish với -p:Edition=Lite → GarmentStock_Lite.exe)
Unicode true
SetCompressor /SOLID lzma
RequestExecutionLevel user

!ifndef VERSION
  !define VERSION "1.0.0"
!endif
!ifdef ADMIN
  !define APPNAME "GarmentStock - Quản trị cấu hình"
  !define APPKEY "QuanLyNPL_Admin"
  !define EXE "QuanLyNPL_Admin.exe"
  !define DATADIR "QuanLyNPL_Admin"
!else ifdef LITE
  !define APPNAME "GarmentStock Lite - Kho thành phẩm"
  !define APPKEY "GarmentStock_Lite"
  !define EXE "GarmentStock_Lite.exe"
  !define DATADIR "GarmentStock_Lite"
!else
  !define APPNAME "GarmentStock - Quản Lý Nguyên Phụ Liệu"
  !define APPKEY "QuanLyNPL"
  !define EXE "QuanLyNPL.exe"
  !define DATADIR "QuanLyNPL"
!endif
!define UNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APPKEY}"

Name "${APPNAME} ${VERSION}"
OutFile "${OUT}"
InstallDir "$LOCALAPPDATA\Programs\${APPKEY}"
InstallDirRegKey HKCU "Software\${APPKEY}" "InstallDir"
BrandingText "${APPNAME} ${VERSION}"

VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "${APPNAME}"
VIAddVersionKey "FileDescription" "Bộ cài ${APPNAME}"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "Phan Anh Đức · garmentstock.net"

!include "MUI2.nsh"
!define MUI_ICON "${SRC}\app.ico"
!define MUI_UNICON "${SRC}\app.ico"
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TEXT "Trình cài đặt sẽ cài ${APPNAME} ${VERSION} lên máy tính.$\r$\n$\r$\nPhần mềm chạy offline trên một máy, dữ liệu lưu tại:$\r$\n%LOCALAPPDATA%\${DATADIR}\data.db$\r$\n$\r$\nLần đầu mở phần mềm, bạn sẽ tạo mã PIN để khóa ứng dụng."
!define MUI_FINISHPAGE_RUN "$INSTDIR\${EXE}"
!define MUI_FINISHPAGE_RUN_TEXT "Mở ${APPNAME} ngay"
!define MUI_FINISHPAGE_SHOWREADME "$INSTDIR\HUONG_DAN.txt"
!define MUI_FINISHPAGE_SHOWREADME_TEXT "Xem hướng dẫn sử dụng nhanh"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Vietnamese"

Section "Cài đặt"
  ; Đóng phiên bản đang chạy (nếu có) để ghi đè tệp khi nâng cấp
  nsExec::Exec 'taskkill /IM ${EXE} /F'
  SetOutPath "$INSTDIR"
  File /r "${SRC}\*.*"
  WriteUninstaller "$INSTDIR\GoCaiDat.exe"
  CreateDirectory "$SMPROGRAMS\${APPNAME}"
  CreateShortcut "$SMPROGRAMS\${APPNAME}\${APPNAME}.lnk" "$INSTDIR\${EXE}" "" "$INSTDIR\app.ico"
  CreateShortcut "$SMPROGRAMS\${APPNAME}\Hướng dẫn sử dụng.lnk" "$INSTDIR\HUONG_DAN.txt"
  CreateShortcut "$SMPROGRAMS\${APPNAME}\Gỡ cài đặt.lnk" "$INSTDIR\GoCaiDat.exe"
  CreateShortcut "$DESKTOP\${APPNAME}.lnk" "$INSTDIR\${EXE}" "" "$INSTDIR\app.ico"
  WriteRegStr HKCU "Software\${APPKEY}" "InstallDir" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayName" "${APPNAME}"
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINSTKEY}" "Publisher" "QuanLyNPL"
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayIcon" "$INSTDIR\app.ico"
  WriteRegStr HKCU "${UNINSTKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTKEY}" "UninstallString" '"$INSTDIR\GoCaiDat.exe"'
  WriteRegDWORD HKCU "${UNINSTKEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTKEY}" "NoRepair" 1
SectionEnd

Section "Uninstall"
  nsExec::Exec 'taskkill /IM ${EXE} /F'
  Delete "$DESKTOP\${APPNAME}.lnk"
  RMDir /r "$SMPROGRAMS\${APPNAME}"
  RMDir /r "$INSTDIR"
  DeleteRegKey HKCU "${UNINSTKEY}"
  DeleteRegKey HKCU "Software\${APPKEY}"
  ; Không xóa dữ liệu %LOCALAPPDATA%\${DATADIR} (data.db, sao lưu) để tránh mất dữ liệu.
  MessageBox MB_OK "Đã gỡ phần mềm. Dữ liệu vẫn được giữ tại $LOCALAPPDATA\${DATADIR} (xóa thủ công nếu không cần)."
SectionEnd
