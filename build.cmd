@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "LIB="
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
set "FLAGS=/nologo /utf8output /codepage:65001 /optimize+ /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /langversion:5"
set "RES=/win32icon:Emblem.ico /resource:Emblem.ico,sigil /resource:Summit.png,summit /resource:dps.tsv,baseline"
set "CORE=Combat.cs Ratings.cs TreeIndex.cs LogFiles.cs Updater.cs"
if not exist build mkdir build
"%CSC%" %FLAGS% /target:winexe %RES% /main:Report /out:build\RaidReport.exe Program.cs Artwork.cs %CORE% || goto failed
if /i not "%~1"=="test" goto done
for %%T in (CombatChecks LogChecks UpdaterChecks) do (
  "%CSC%" %FLAGS% /target:exe /main:%%T /out:build\%%T.exe %CORE% tests\%%T.cs || goto failed
  build\%%T.exe || goto failed
)
"%CSC%" %FLAGS% /target:exe %RES% /main:WindowChecks /out:build\WindowChecks.exe Program.cs Artwork.cs %CORE% tests\WindowChecks.cs || goto failed
build\WindowChecks.exe || goto failed
:done
popd
exit /b 0
:failed
popd
exit /b 1
