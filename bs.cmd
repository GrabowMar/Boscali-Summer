@echo off
rem Finds, explains and checks the code: bs --help
setlocal
set "BS_PYTHON=python"
where py >nul 2>nul && set "BS_PYTHON=py -3"
%BS_PYTHON% "%~dp0.agents\skills\boscali-summer\scripts\bs.py" %*
