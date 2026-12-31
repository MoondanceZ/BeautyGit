@echo off
setlocal
for /f "usebackq delims=" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -prerelease -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "vs=%%i"
if not defined vs exit /b 1
call "%vs%\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
cl /nologo /std:c++17 /EHsc /O1 /MT /LD /W4 /utf-8 /DUNICODE /D_UNICODE "%~dp0OpenState.cpp" /Fo"%~dp1OpenState.obj" /link /out:"%~1" /def:"%~dp0OpenState.def" runtimeobject.lib /implib:"%~dp1OpenState.lib" /Brepro /opt:ref ole32.lib shlwapi.lib uuid.lib
