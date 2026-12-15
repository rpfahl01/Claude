# Container-Image der Website. Bauen im Wurzelordner des Repos (die Website nutzt Quelldateien der Desktop-App):
#   docker build -f KostenstellenPlanIst.Web/Dockerfile -t kostenstellen-planist .
#   docker run -p 8080:8080 -v planist-daten:/daten kostenstellen-planist
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY KostenstellenPlanIst/Model KostenstellenPlanIst/Model
COPY KostenstellenPlanIst/IO KostenstellenPlanIst/IO
COPY KostenstellenPlanIst/beispiel KostenstellenPlanIst/beispiel
COPY KostenstellenPlanIst.Web KostenstellenPlanIst.Web
RUN dotnet publish KostenstellenPlanIst.Web -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080 \
    PLANIST_DATEN="/daten/Kostenstellen PlanIst-daten.txt"
VOLUME /daten
EXPOSE 8080
ENTRYPOINT ["dotnet", "KostenstellenPlanIst.Web.dll"]
