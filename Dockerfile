FROM mcr.microsoft.com/dotnet/sdk:10.0.404@sha256:fe0fd4e93bd2fbb47c883b7a6369e5c8d3db8bf01cdc5981f6ee35fbdf3ff4fb AS build
WORKDIR /source
# The container SDK is pinned independently; global.json pins the local workstation SDK.
COPY Directory.Build.props ./
COPY src/FulfilDesk.Web/FulfilDesk.Web.csproj src/FulfilDesk.Web/packages.lock.json ./src/FulfilDesk.Web/
RUN dotnet restore src/FulfilDesk.Web/FulfilDesk.Web.csproj --locked-mode
COPY src/FulfilDesk.Web/ ./src/FulfilDesk.Web/
RUN dotnet publish src/FulfilDesk.Web/FulfilDesk.Web.csproj -c Release --no-restore -o /out /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0.15@sha256:bfd912c83295ce66d4b706ebb8541b9f14259b0e76fbb88b2751f58ce2399d2e AS demo
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS="" \
    FulfilDesk__Mode=PortfolioDemo \
    DOTNET_EnableDiagnostics=0
WORKDIR /app
RUN mkdir /app/.portfolio-demo && chown app:app /app/.portfolio-demo
COPY --from=build /out/ ./
USER app
EXPOSE 10000
ENTRYPOINT ["dotnet", "FulfilDesk.Web.dll"]
