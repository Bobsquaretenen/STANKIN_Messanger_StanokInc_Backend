# СТАНКИН Мессенджер

Корпоративный учебный мессенджер для студентов, преподавателей и администраторов МГТУ «СТАНКИН».

**Стек технологий:** ASP.NET Core 10 (Minimal API, C#) · PostgreSQL 16/18 (3 схемы: `identity`, `chat`, `storage`) · JWT (HS256) · WebSockets · WebRTC (видео- и голосовые вызовы + демонстрация экрана) · HTML5 / Tailwind CSS / Vanilla ES Modules.

---

## Содержание

1. [Возможности системы](#1-возможности-системы)
2. [Структура репозитория](#2-структура-репозитория)
3. [Стартовые учётные записи (создаются автоматически)](#3-стартовые-учётные-записи-создаются-автоматически)
4. [Локальная установка и запуск — Windows](#4-локальная-установка-и-запуск--windows)
5. [Локальная установка и запуск — Linux](#5-локальная-установка-и-запуск--linux)
6. [Локальная установка и запуск — macOS](#6-локальная-установка-и-запуск--macos)
7. [Импорт учебных групп из Excel](#7-импорт-учебных-групп-из-excel)
8. [Документация по GitHub, CI/CD, Render и БД](#8-документация-по-github-cicd-render-и-бд)
9. [Частые проблемы и решения](#9-частые-проблемы-и-решения)

---

## 1. Возможности системы

- **Аутентификация и безопасность:** вход студентов по номеру студенческого билета, преподавателей и администраторов — по текстовому логину; JWT-сессии (`HS256`), PBKDF2-хэширование паролей.
- **Просмотры сообщений и реакции:** автоматический учёт прочтений (`chat.message_reads`), кликабельный счётчик `✓✓ X/Y`, модальное окно «Кто прочитал / Кто не прочитал» с временем прочтения; реакции эмодзи (`chat.message_reactions`) с лимитами (1 для студента, до 3 для преподавателя).
- **Обмен сообщениями и медиа (до 50 МБ):** текстовые сообщения, правка и удаление, отправка изображений (с лайтбоксом), видео (с Range-стримингом), файлов/документов (`storage.files` + `chat.message_attachments`) и запись голосовых сообщений (`MediaRecorder`).
- **Управление чатами:** создание групповых чатов с привязкой к учебным группам (`ИДБ-24-18`), режим модерации «Только для чтения», глобальный поиск по чатам и текстам сообщений.
- **WebSockets и WebRTC:** мгновенная доставка событий по `/ws`, групповые видеозвонки и голосовые вызовы (инициация только преподавателем, автозавершение конференций при выходе преподавателя), демонстрация экрана с окном предпросмотра («Скрыть / Показать») и учёт посещаемости на занятии.
- **Панель администратора:** управление группами и преподавателями, массовый импорт студентов из Excel/CSV с генерацией и выгрузкой паролей, персистентный журнал последних действий в `storage.story`.

---

## 2. Структура репозитория

```text
.
├── StankinMessenger.sln                 # Решение для JetBrains Rider / Visual Studio / dotnet CLI
├── Dockerfile                           # Мультистейдж Docker-образ (.NET 10) для Render и контейнеров
├── .dockerignore                        # Исключения для Docker-сборки
├── render.yaml                          # Render Blueprint (Web Service + PostgreSQL)
├── .github/workflows/ci.yml             # GitHub Actions CI/CD пайплайн
├── messenger_db_backup.sql              # Официальный 3-схемный дамп PostgreSQL (identity, chat, storage)
├── ERD-diagram.jpg                      # ER-диаграмма базы данных
├── import_samples/                      # Готовые Excel-файлы (.xlsx) для массового импорта групп
│   ├── group_IDB_24_20.xlsx             # Группа ИДБ-24-20 (10 студентов)
│   ├── group_IDB_24_21.xlsx             # Группа ИДБ-24-21 (10 студентов)
│   ├── group_IST_24_05.xlsx             # Группа ИСТ-24-05 (8 студентов)
│   └── multi_groups_batch.xlsx          # Сразу 3 группы: ИДБ-25-01, ИДБ-25-02, АДБ-24-11 (12 студентов)
├── README.md                            # Полная локальная инструкция (Windows / Linux / macOS)
├── README_RIDER.md                      # Подробное руководство по запуску в JetBrains Rider
├── README_DB.md                         # Документация схемы базы данных
├── GITHUB_AND_CICD_GUIDE.md             # Выгрузка в main на GitHub и командный CI/CD
├── DEPLOY_RENDER_GUIDE.md               # Деплой на Render.com, настройка БД и учётные данные
└── StankinMessengerApi/
    ├── StankinMessengerApi.csproj       # Проект ASP.NET Core 10
    ├── Program.cs                       # Конфигурация DI, JWT, WebSockets, Reverse Proxy и маршрутов
    ├── appsettings.json                 # Общие настройки (без персональных паролей)
    ├── appsettings.Local.json.example   # Шаблон локального конфига (копируется в appsettings.Local.json)
    ├── Data/                            # AppDbContext, DbInitializer, встроенный Data/Sql/schema.sql
    ├── Models/                          # Сущности БД (identity, chat, storage) и DTO
    ├── Services/                        # JWT, PBKDF2, FileStorage, RealtimeHub, ConnectionStringHelper
    ├── Endpoints/                       # Auth, Chat, Message, Admin, WebSocket маршруты
    └── wwwroot/                         # Фронтенд (HTML, Tailwind CSS + app.css, ES Modules, локальные иконки)
```

---

## 3. Стартовые учётные записи (создаются автоматически)

При первом запуске на пустой базе данных приложение **само создаёт базу `stankin_messenger`** (если её ещё нет), применяет все 3 схемы (`identity`, `chat`, `storage`) и заполняет стартовые данные:

| Роль | Логин / Студенческий билет | Пароль | ФИО / Описание |
| :--- | :--- | :--- | :--- |
| **Администратор** | `admin` | `admin123` | Администратор (доступ в панель управления) |
| **Преподаватель** | `teacher` | `teacher123` | Петров Пётр Петрович (владелец чата «ИДБ-24-18 · Программирование») |
| **Студент (ИДБ-24-18)** | `241801` | `student123` | Иванов Иван Иванович |
| **Студент (ИДБ-24-18)** | `241802` | `student123` | Смирнова Анна Сергеевна |
| **Студент (ИДБ-24-18)** | `241803` | `student123` | Кузнецов Дмитрий Олегович |
| **Студент (ИДБ-24-19)** | `241901` | `student123` | Попова Мария Андреевна |
| **Студент (ИДБ-24-19)** | `241902` | `student123` | Соколов Артём Игоревич |

> **Важно:** в продакшене (например, на Render) обязательно измените пароль администратора через переменную окружения `Seed__AdminPassword` и задайте уникальный ключ подписи `Jwt__Key` (минимум 32 символа).

---

## 4. Локальная установка и запуск — Windows

### Шаг 1. Установите .NET 10 SDK, Git и PostgreSQL
Откройте **PowerShell** от имени администратора:

```powershell
# Установка .NET 10 SDK и Git через winget
winget install Microsoft.DotNet.SDK.10
winget install Git.Git
```

Установите **PostgreSQL 16–18**:
- Скачайте установщик с https://www.postgresql.org/download/windows/ (или `winget install PostgreSQL.PostgreSQL.16`).
- Во время установки задайте и запомните пароль пользователя `postgres`, порт оставьте `5432`.
- Убедитесь, что служба PostgreSQL запущена (`Win+R` → `services.msc` → `postgresql-x64-*` → «Выполняется»).

Проверьте установку в новом окне PowerShell:
```powershell
dotnet --version   # должно быть 10.0.x
git --version
```

### Шаг 2. Клонируйте репозиторий и настройте подключение к БД
```powershell
git clone https://github.com/Bobsquaretenen/STANKIN_Messanger_StanokInc_Backend.git
cd STANKIN_Messanger_StanokInc_Backend

# Создаём локальный файл секретов (он уже в .gitignore и не попадёт в Git)
Copy-Item StankinMessengerApi\appsettings.Local.json.example StankinMessengerApi\appsettings.Local.json
```

Откройте `StankinMessengerApi\appsettings.Local.json` и укажите ваш пароль пользователя `postgres`:
```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Host=localhost;Port=5432;Database=stankin_messenger;Username=postgres;Password=ВАШ_ПАРОЛЬ_POSTGRES"
  }
}
```

### Шаг 3. Сборка и запуск
**Вариант A — через терминал:**
```powershell
dotnet restore StankinMessenger.sln
dotnet build StankinMessenger.sln
dotnet run --project StankinMessengerApi --launch-profile http
```

**Вариант B — через JetBrains Rider:**
1. Откройте `StankinMessenger.sln` в JetBrains Rider.
2. Выберите профиль запуска `StankinMessengerApi: http` (`http://localhost:5230`) или `https` (`https://localhost:7215`).
3. Нажмите **Run (Shift+F10)**.

> Для работы профиля `https` один раз выполните в терминале: `dotnet dev-certs https --trust`.

Откройте в браузере **`http://localhost:5230`** (или **`https://localhost:7215`**). База данных `stankin_messenger`, все таблицы и стартовые пользователи создадутся автоматически!

---

## 5. Локальная установка и запуск — Linux

### Шаг 1. Установка .NET 10 SDK и Git

#### Ubuntu / Debian (22.04 / 24.04 / Debian 12+)
```bash
sudo apt update && sudo apt install -y curl git ca-certificates apt-transport-https

# Установка .NET 10 SDK через официальный скрипт Microsoft (подходит для всех версий Ubuntu/Debian)
curl -sSL https://dot.net/v1/dotnet-install.sh | bash /dev/stdin --channel 10.0

echo 'export DOTNET_ROOT="$HOME/.dotnet"' >> ~/.bashrc
echo 'export PATH="$HOME/.dotnet:$PATH"' >> ~/.bashrc
source ~/.bashrc

dotnet --version   # 10.0.x
```
*(Если в вашем репозитории уже доступен пакет `dotnet-sdk-10.0`, можно установить через `sudo apt install -y dotnet-sdk-10.0`.)*

#### Fedora
```bash
sudo dnf install -y git dotnet-sdk-10.0
```

#### Arch Linux
```bash
sudo pacman -S --needed git dotnet-sdk
```

### Шаг 2. Установка и настройка PostgreSQL

#### Ubuntu / Debian
```bash
sudo apt install -y postgresql postgresql-contrib
sudo systemctl enable --now postgresql
```

#### Fedora
```bash
sudo dnf install -y postgresql-server postgresql-contrib
sudo postgresql-setup --initdb
sudo systemctl enable --now postgresql
```

#### Arch Linux
```bash
sudo pacman -S --needed postgresql
sudo -iu postgres initdb -D /var/lib/postgres/data
sudo systemctl enable --now postgresql
```

Задайте пароль пользователю `postgres`:
```bash
sudo -u postgres psql -c "ALTER USER postgres WITH PASSWORD 'postgres';"
```
> **Важно для Linux (метод аутентификации):** если при запуске появляется ошибка `Ident authentication failed` или `Peer authentication failed`, откройте `/etc/postgresql/*/main/pg_hba.conf` (на Fedora/Arch: `/var/lib/postgres/data/pg_hba.conf`), замените для `127.0.0.1/32` и `::1/128` метод `ident`/`peer` на `scram-sha-256` (или `md5`) и перезапустите службу:
> ```bash
> sudo systemctl restart postgresql
> ```

### Шаг 3. Клонирование, настройка и запуск
```bash
git clone https://github.com/Bobsquaretenen/STANKIN_Messanger_StanokInc_Backend.git
cd STANKIN_Messanger_StanokInc_Backend

cp StankinMessengerApi/appsettings.Local.json.example StankinMessengerApi/appsettings.Local.json
# Отредактируйте пароль в StankinMessengerApi/appsettings.Local.json (если задали не 'postgres')
nano StankinMessengerApi/appsettings.Local.json

dotnet restore StankinMessenger.sln
dotnet build StankinMessenger.sln
dotnet run --project StankinMessengerApi --launch-profile http
```

Приложение доступно по адресу **`http://localhost:5230`**.

---

## 6. Локальная установка и запуск — macOS

Подходит для **Apple Silicon (M1/M2/M3/M4)** и **Intel Mac**.

### Шаг 1. Установите Homebrew (если ещё не установлен)
```bash
/bin/bash -c "$(curl -fsSL https://raw.githubusercontent.com/Homebrew/install/HEAD/install.sh)"
```

### Шаг 2. Установите .NET 10 SDK, Git и PostgreSQL
```bash
# 1. Git и PostgreSQL 16
brew install git postgresql@16

# 2. Добавляем утилиты PostgreSQL в PATH (для Apple Silicon: /opt/homebrew/..., для Intel: /usr/local/...)
echo 'export PATH="$(brew --prefix postgresql@16)/bin:$PATH"' >> ~/.zshrc
source ~/.zshrc

# 3. Запускаем PostgreSQL как фоновую службу
brew services start postgresql@16

# 4. Устанавливаем .NET 10 SDK (через Homebrew cask или официальный .pkg с https://dotnet.microsoft.com/download/dotnet/10.0)
brew install --cask dotnet-sdk
dotnet --version   # должно быть 10.0.x
```

### Шаг 3. Создайте роль `postgres` с паролем
По умолчанию Homebrew создаёт суперпользователя с вашим системным именем macOS, а роли `postgres` может не быть. Создайте её одной командой:
```bash
psql postgres -c "DO \$\$ BEGIN IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'postgres') THEN CREATE ROLE postgres WITH SUPERUSER LOGIN PASSWORD 'postgres'; ELSE ALTER ROLE postgres WITH PASSWORD 'postgres'; END IF; END \$\$;"
```

### Шаг 4. Клонируйте, настройте и запустите проект
```bash
git clone https://github.com/Bobsquaretenen/STANKIN_Messanger_StanokInc_Backend.git
cd STANKIN_Messanger_StanokInc_Backend

cp StankinMessengerApi/appsettings.Local.json.example StankinMessengerApi/appsettings.Local.json
# При необходимости укажите свой пароль в StankinMessengerApi/appsettings.Local.json

# (Опционально) доверяем HTTPS-сертификату разработчика в Keychain для WebRTC/микрофона
dotnet dev-certs https --trust

dotnet restore StankinMessenger.sln
dotnet build StankinMessenger.sln
dotnet run --project StankinMessengerApi --launch-profile http
```

Откройте **`http://localhost:5230`** (или **`https://localhost:7215`** при профиле `https`).

> **Запуск через JetBrains Rider на macOS:** откройте `StankinMessenger.sln` в Rider, убедитесь в настройках **Settings → Build, Execution, Deployment → Toolset and Build**, что выбран `.NET 10 SDK`, и нажмите **Run**.

---

## 7. Импорт учебных групп из Excel

В папке [`import_samples/`](./import_samples) подготовлены 4 проверенных файла `.xlsx` в точном формате, который принимает панель администратора (`ФИО`, `Номер студенческого`, `Группа`):

| Файл | Группы | Кол-во студентов | Диапазон студенческих |
| :--- | :--- | :---: | :--- |
| [`import_samples/group_IDB_24_20.xlsx`](./import_samples/group_IDB_24_20.xlsx) | `ИДБ-24-20` | 10 | `242001` – `242010` |
| [`import_samples/group_IDB_24_21.xlsx`](./import_samples/group_IDB_24_21.xlsx) | `ИДБ-24-21` | 10 | `242101` – `242110` |
| [`import_samples/group_IST_24_05.xlsx`](./import_samples/group_IST_24_05.xlsx) | `ИСТ-24-05` | 8 | `240501` – `240508` |
| [`import_samples/multi_groups_batch.xlsx`](./import_samples/multi_groups_batch.xlsx) | `ИДБ-25-01`, `ИДБ-25-02`, `АДБ-24-11` | 12 | `250101`–`250104`, `250201`–`250204`, `241101`–`241104` |

**Как импортировать:**
1. Войдите под администратором (`admin` / `admin123`).
2. Перейдите на вкладку **«Учебные группы»** → нажмите **«ИМПОРТ ИЗ EXCEL»**.
3. Выберите любой файл из `import_samples/` → проверьте предпросмотр → нажмите **«Создать N студентов»**.
4. Сохраните сгенерированные пароли кнопкой **«Скачать TXT»** или **«Скачать CSV»**.

---

## 8. Документация по GitHub, CI/CD, Render и БД

- [GITHUB_AND_CICD_GUIDE.md](./GITHUB_AND_CICD_GUIDE.md) — выгрузка готового проекта в ветку `main` на GitHub и командный процесс CI/CD.
- [DEPLOY_RENDER_GUIDE.md](./DEPLOY_RENDER_GUIDE.md) — пошаговый бесплатный деплой на **Render.com**, настройка PostgreSQL, автозаполнение БД и учётные данные для входа.
- [tests/README.md](./tests/README.md) — подробная инструкция по повторному запуску всех 5 категорий автотестов.
- [tests/TEST_REPORT.md](./tests/TEST_REPORT.md) — итоговый отчёт о тестировании (39/39 пройдено, метрики производительности и исправленные дефекты).
- [README_RIDER.md](./README_RIDER.md) — подробная инструкция по работе с проектом в **JetBrains Rider**.
- [README_DB.md](./README_DB.md) — подробное описание 3-схемной базы данных (`identity`, `chat`, `storage`) и [ER-диаграмма](./ERD-diagram.jpg).

---

## 9. Частые проблемы и решения

| Проблема | Причина и решение |
| :--- | :--- |
| `28P01: password authentication failed` | Неверный пароль PostgreSQL. Обновите `Password=...` в `StankinMessengerApi/appsettings.Local.json`. |
| `dotnet: command not found` (Linux/macOS) | Добавьте `$HOME/.dotnet` в `PATH` и перезапустите терминал / Rider. |
| `Port 5230 already in use` | Закройте предыдущий экземпляр приложения или измените порт в `StankinMessengerApi/Properties/launchSettings.json`. |
| Камера/микрофон не работают по сети (не localhost) | Браузеры требуют HTTPS на не-localhost адресах — используйте профиль `https` (`dotnet dev-certs https --trust`) или задеплойте на Render (HTTPS выдаётся автоматически). |
| Файл не импортируется из Excel | Убедитесь, что в первой строке заголовки `ФИО`, `Номер студенческого`, `Группа`, а формат группы — 3 заглавные русские буквы и цифры (`ИДБ-24-20`). |
