#!/bin/sh
# Startet die Website lokal. Eigene Datendatei: ./start-website.sh --daten "/pfad/Kostenstellen PlanIst-daten.txt"
cd "$(dirname "$0")"
exec dotnet run -c Release -- --browser "$@"
