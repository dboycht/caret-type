@echo off
setlocal
pushd "%~dp0" || exit /b 1
if /i not "%VSCMD_ARG_TGT_ARCH%"=="x64" (
    echo Open the x64 Native Tools Command Prompt for Visual Studio and run build.cmd.
    goto failed
)
where cl.exe >nul 2>&1 || goto failed
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo The .NET Framework C# compiler was not found.
    goto failed
)
set "VERSION="
for /f "tokens=2 delims==;" %%A in ('findstr /c:"internal const string Version = " CaretStyle.cs') do set "VERSION=%%A"
set "VERSION=%VERSION: =%"
set "VERSION=%VERSION:"=%"
if not defined VERSION goto failed
set "EXE=out\CaretType-%VERSION%.exe"
if not exist out mkdir out
if exist out\CaretType.exe del /q out\CaretType.exe
if exist out\CaretType.exe.config del /q out\CaretType.exe.config
cl /nologo /std:c++17 /O2 /W3 /MT /LD /EHsc /utf-8 /Fo"out\CaretTypeTsf.obj" CaretTypeTsf.cpp /link /MACHINE:X64 /DEF:CaretTypeTsf.def /OUT:out\CaretTypeTsf.dll /IMPLIB:out\CaretTypeTsf.lib ole32.lib uuid.lib user32.lib advapi32.lib
if errorlevel 1 goto failed
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /out:"%EXE%" /win32icon:CaretType.ico /win32manifest:CaretType.manifest /resource:out\CaretTypeTsf.dll,CaretType.Tsf.x64.dll /resource:README.md,CaretType.README.md /resource:LICENSE,CaretType.LICENSE /resource:THIRD-PARTY-NOTICES.md,CaretType.THIRD-PARTY-NOTICES.md /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll CaretType.cs SendText.cs TargetMarker.cs CaretStyle.cs ImeSetup.cs ImeManagerForm.cs Localization.cs AppSettings.cs InputMethodSwitcher.cs
if errorlevel 1 goto failed
echo Built single-file %EXE%.
popd
exit /b 0

:failed
popd
exit /b 1
