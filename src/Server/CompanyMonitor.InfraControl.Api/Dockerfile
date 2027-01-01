FROM mcr.microsoft.com/dotnet/sdk:10.0.405 AS build
WORKDIR /src
COPY . .
RUN dotnet restore src/Server/CompanyMonitor.InfraControl.Api/CompanyMonitor.InfraControl.Api.csproj --locked-mode
RUN dotnet publish src/Server/CompanyMonitor.InfraControl.Api/CompanyMonitor.InfraControl.Api.csproj -c Release -o /out --no-restore
FROM mcr.microsoft.com/dotnet/aspnet:10.0.16
WORKDIR /app
COPY --from=build /out .
ENV ASPNETCORE_URLS=http://+:8080
ENTRYPOINT ["dotnet","CompanyMonitor.InfraControl.Api.dll"]
