# Руководство по запуску тестов — СТАНКИН Мессенджер

В папке `tests/` расположен полноценный набор автоматических тестов **`StankinMessengerApi.Tests`** (xUnit + `Microsoft.AspNetCore.Mvc.Testing`), покрывающий 5 направлений тестирования приложения:

1. **Функциональное тестирование и реальное время** (`Category=Functional`) — авторизация 3 ролей, чаты, сообщения, отметки прочтения, лимиты реакций, мультимедиа/голос/файлы, видеозвонки, WebSockets и WebRTC-сигналинг.
2. **Безопасность и конфиденциальность** (`Category=Security`) — JWT-подписи, RBAC, защита от IDOR, режим «Только для чтения», блокировка исполняемых файлов, Path Traversal, PBKDF2, защита от SVG XSS.
3. **Производительность и нагрузочное тестирование** (`Category=Performance`) — конкурентное чтение/запись API, 20 одновременных WebSocket-клиентов (замер RTT), пропускная способность загрузки/скачивания файлов.
4. **Кроссбраузерная совместимость и адаптивность** (`Category=CrossBrowser`) — валидация HTML/Viewport/UTF-8, проверка всех локальных ассетов на отсутствие 404, CSS media queries, фоллбэки `MediaRecorder`/`Fullscreen API`, регрессия UI.
5. **Интеграционное тестирование и API** (`Category=Integration`) — 3-схемная структура PostgreSQL (`identity`, `chat`, `storage`), персистентность `storage.story`, парсинг `DATABASE_URL` для Render, парсинг и импорт реальных Excel `.xlsx` файлов из `import_samples/`.

Актуальные результаты последнего прогона зафиксированы в [TEST_REPORT.md](TEST_REPORT.md).

---

## Безопасность данных при запуске тестов

Тесты **не изменяют** вашу рабочую базу данных `stankin_messenger`:
- Перед запуском фабрика `TestWebAppFactory` автоматически создаёт изолированную временную БД `stankin_test_<id>` на вашем сервере PostgreSQL и временную папку `uploads` в системном каталоге Temp.
- После завершения прогона временная БД и временные файлы автоматически удаляются.

---

## Требования

- **.NET 10 SDK** (`dotnet --version`)
- **Запущенный локальный сервер PostgreSQL** (16/17/18)
- Доступ к PostgreSQL настроен одним из способов:
  1. Уже существующий файл `StankinMessengerApi/appsettings.Local.json` (рекомендуется для локальной разработки), **или**
  2. Переменная окружения `TEST_DB_CONNECTION` (или `DATABASE_URL`).

---

## Запуск тестов из командной строки

Выполняйте команды из корневой папки репозитория (`Final_Stankin_Project`).

### 1. Запустить весь набор тестов (все 5 категорий)

```bash
dotnet test StankinMessenger.sln --configuration Release
```

### 2. Запустить с подробным выводом и сохранением TRX-отчёта

**Windows (PowerShell):**
```powershell
dotnet test StankinMessenger.sln --configuration Release `
  --logger "console;verbosity=normal" `
  --logger "trx;LogFileName=test-results.trx" `
  --results-directory tests/TestResults
```

**Linux / macOS:**
```bash
dotnet test StankinMessenger.sln --configuration Release \
  --logger "console;verbosity=normal" \
  --logger "trx;LogFileName=test-results.trx" \
  --results-directory tests/TestResults
```

### 3. Запустить отдельную категорию тестов

```bash
# 1. Функциональные и WebSocket/WebRTC тесты
dotnet test --filter "Category=Functional"

# 2. Тесты безопасности и конфиденциальности
dotnet test --filter "Category=Security"

# 3. Нагрузочные тесты и замеры производительности (с выводом метрик)
dotnet test --filter "Category=Performance" --logger "console;verbosity=detailed"

# 4. Кроссбраузерность, адаптивность и целостность фронтенда
dotnet test --filter "Category=CrossBrowser"

# 5. Интеграции с PostgreSQL, Render URI и Excel (.xlsx)
dotnet test --filter "Category=Integration"
```

### 4. Запуск с явной строкой подключения (например, в CI или с другим паролем PostgreSQL)

**Windows (PowerShell):**
```powershell
$env:TEST_DB_CONNECTION = "Host=localhost;Port=5432;Database=postgres;Username=postgres;Password=ВАШ_ПАРОЛЬ"
dotnet test StankinMessenger.sln --configuration Release
```

**Linux / macOS:**
```bash
TEST_DB_CONNECTION="Host=localhost;Port=5432;Database=postgres;Username=postgres;Password=ВАШ_ПАРОЛЬ" \
  dotnet test StankinMessenger.sln --configuration Release
```

---

## Запуск в JetBrains Rider

1. Откройте решение `StankinMessenger.sln` в **JetBrains Rider**.
2. В левой панели убедитесь, что отображается проект `StankinMessengerApi.Tests` (в папке `tests/`).
3. Откройте окно **Unit Tests** (`Alt + 8` на Windows/Linux или `⌘ + 8` на macOS).
4. Нажмите **Run All Tests** (зелёная иконка запуска) — Rider покажет дерево всех 38 тестов с группировкой по классам/категориям и временем выполнения каждого теста.
5. Для повторного запуска отдельного класса или метода кликните на зелёную иконку слева от строки с `[Fact]` / `[Theory]` прямо в редакторе кода.

---

## Структура папки `tests/`

```text
tests/
├── README.md                              # Эта инструкция по запуску тестов
├── TEST_REPORT.md                         # Подробный отчёт о результатах прогона
├── TestResults/
│   └── test-results.trx                   # Машиночитаемый отчёт VSTest (TRX)
└── StankinMessengerApi.Tests/
    ├── StankinMessengerApi.Tests.csproj   # Проект xUnit (.NET 10)
    ├── Infrastructure/
    │   └── TestWebAppFactory.cs           # Изолированная БД, временные uploads, JWT & WS хелперы
    ├── FunctionalAndRealtimeTests.cs      # Категория 1: Функционал, WebSocket, WebRTC
    ├── SecurityAndPrivacyTests.cs         # Категория 2: JWT, RBAC, IDOR, XSS, Path Traversal
    ├── PerformanceAndLoadTests.cs         # Категория 3: Нагрузка HTTP/DB/WS/Upload
    ├── CrossBrowserAndResponsiveTests.cs  # Категория 4: HTML/CSS/JS, адаптивность, регрессия UI
    └── IntegrationsAndApiTests.cs         # Категория 5: PostgreSQL 3 схемы, story, Excel .xlsx
```
