@echo off
rem voicegarden.cmd - command-line front door for VoiceGarden for Windows.
rem
rem Runs the same command line in VoiceGarden.UI.exe, and waits for it.
rem PowerShell and Windows Terminal return to the prompt straight away for
rem VoiceGarden.UI.exe itself (it is a windowed program), whether or not its
rem work is done. cmd.exe waits for it, and this passes its exit code back:
rem
rem   voicegarden status
rem   voicegarden clones list
rem
rem Arguments are passed on as typed.
"%~dp0VoiceGarden.UI.exe" %*
exit /b %ERRORLEVEL%
