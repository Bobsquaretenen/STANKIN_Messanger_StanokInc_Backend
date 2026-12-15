# Stage 1: сборка .NET 10 приложения
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY StankinMessenger.sln ./
COPY StankinMessengerApi/StankinMessengerApi.csproj StankinMessengerApi/
RUN dotnet restore StankinMessengerApi/StankinMessengerApi.csproj

COPY StankinMessengerApi/ StankinMessengerApi/
RUN dotnet publish StankinMessengerApi/StankinMessengerApi.csproj -c Release -o /app/publish --no-restore

# Stage 2: лёгкий runtime-образ
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

RUN apt-get update && apt-get install -y libgssapi-krb5-2


COPY --from=build /app/publish .
RUN mkdir -p /app/uploads

# Render автоматически передаёт переменную PORT (по умолчанию 10000)
ENV ASPNETCORE_ENVIRONMENT=Production
ENV PORT=10000
EXPOSE 10000

ENTRYPOINT ["dotnet", "StankinMessengerApi.dll"]
