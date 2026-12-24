@echo off
set F=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
"%F%\csc.exe" -nologo -utf8output -codepage:65001 -optimize -target:winexe -platform:x64 -win32icon:"%~dp0Symbol.ico" -out:"%~dp0..\Autokorrektur.exe" -r:System.Web.Extensions.dll -r:"%F%\WPF\UIAutomationClient.dll" -r:"%F%\WPF\UIAutomationTypes.dll" -r:"%F%\WPF\WindowsBase.dll" "%~dp0Autokorrektur.cs"
