FROM mcr.microsoft.com/dotnet/sdk:11.0.101 AS build
WORKDIR /src
COPY api/Directory.Build.props api/Directory.Build.targets api/Directory.Packages.props api/.editorconfig api/
COPY tests/observability/OtlpDecoder.props tests/observability/
COPY tests/observability/otlp tests/observability/otlp
COPY api/src/Wallow.TelemetryGateway api/src/Wallow.TelemetryGateway
RUN dotnet publish api/src/Wallow.TelemetryGateway -c Release -o /out

FROM mcr.microsoft.com/dotnet/aspnet:11.0.1
WORKDIR /app
COPY --from=build /out .
USER $APP_UID
ENTRYPOINT ["dotnet", "Wallow.TelemetryGateway.dll"]
