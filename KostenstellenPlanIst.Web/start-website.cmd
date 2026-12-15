@echo off
rem Startet die Website lokal und öffnet sie im Browser. Beenden: dieses Fenster schließen oder Strg+C.
rem Eigene Datendatei: start-website.cmd --daten "C:\Pfad\Kostenstellen PlanIst-daten.txt"
cd /d "%~dp0"
dotnet run -c Release -- --browser %*
if errorlevel 1 pause
