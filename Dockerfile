FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY Directory.Build.props Directory.Packages.props WebApplicationRestaurant.slnx ./
COPY src/WebApplicationRestaurant.Domain/WebApplicationRestaurant.Domain.csproj src/WebApplicationRestaurant.Domain/
COPY src/WebApplicationRestaurant.Application/WebApplicationRestaurant.Application.csproj src/WebApplicationRestaurant.Application/
COPY src/WebApplicationRestaurant.Infrastructure/WebApplicationRestaurant.Infrastructure.csproj src/WebApplicationRestaurant.Infrastructure/
COPY src/WebApplicationRestaurant.Web/WebApplicationRestaurant.Web.csproj src/WebApplicationRestaurant.Web/

RUN dotnet restore src/WebApplicationRestaurant.Web/WebApplicationRestaurant.Web.csproj

COPY src/ src/
RUN dotnet publish src/WebApplicationRestaurant.Web/WebApplicationRestaurant.Web.csproj \
    -c Release \
    -o /app/publish \
    --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
ENV HttpsRedirection__Enabled=false
EXPOSE 8080

COPY --from=build /app/publish .
USER $APP_UID

HEALTHCHECK --interval=15s --timeout=3s --start-period=15s --retries=3 \
    CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /health/live HTTP/1.1\\r\\nHost: localhost\\r\\nConnection: close\\r\\n\\r\\n' >&3 && head -n 1 <&3 | grep -q '200 OK'"]

ENTRYPOINT ["dotnet", "WebApplicationRestaurant.Web.dll"]
