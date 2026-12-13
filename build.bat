@echo off
rem 231 통역 빌드 (Windows 기본 .NET Framework 4.x csc 사용)
chcp 65001 >nul
cd /d "%~dp0src"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /codepage:65001 /win32icon:app.ico /resource:index.html,index.html /resource:side.html,side.html /resource:vocab.html,vocab.html /resource:data\common.txt,common.txt /resource:data\idioms.txt,idioms.txt /resource:logo.png,logo.png /resource:note.png,note.png /r:System.Web.Extensions.dll /r:System.Net.Http.dll /r:System.Security.dll /out:"..\231 통역.exe" Core.cs Engines.cs Program.cs
pause
