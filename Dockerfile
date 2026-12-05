FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY Directory.Build.props WebApplicationRestaurant.slnx ./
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
EXPOSE 8080

COPY --from=build /app/publish .
USER $APP_UID

ENTRYPOINT ["dotnet", "WebApplicationRestaurant.Web.dll"]
