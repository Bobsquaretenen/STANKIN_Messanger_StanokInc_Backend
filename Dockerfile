# Этап сборки: используем образ с .NET 10 SDK
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Копируем файл проекта и восстанавливаем зависимости
COPY *.csproj ./
RUN dotnet restore

# Копируем весь остальной код и публикуем приложение
COPY . .
RUN dotnet publish -c Release -o /app/publish

# Финальный этап: образ только со средой выполнения .NET 10
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://+:${PORT:-10000}

# Указываем точку входа (замените имя DLL на ваше)
ENTRYPOINT ["dotnet", "StankinMessengerApi.dll"]
