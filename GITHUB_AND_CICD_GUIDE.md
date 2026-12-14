# Инструкция по работе с GitHub и CI/CD — СТАНКИН Мессенджер

Данное руководство описывает, как загрузить проект `New_STANKIN_Project` на GitHub и как всей команде выстроить процессы **CI/CD (Continuous Integration / Continuous Deployment)**.

---

## Часть 1. Подготовка проекта перед отправкой на GitHub

### 1.1. Проверьте, чтобы в репозиторий не попали секреты и лишние файлы
В корне проекта уже настроен файл `.gitignore`, который автоматически исключает:
- `bin/`, `obj/`, `publish/` — артефакты сборки;
- `.idea/`, `.vs/`, `*.user` — локальные настройки Rider / Visual Studio;
- `uploads/` — загруженные пользователями файлы;
- `appsettings.Local.json`, `appsettings.Production.json`, `.env` — локальные секреты.

> **Важно про пароли в `appsettings.json`:**  
> Перед публикацией в **публичный** репозиторий GitHub замените реальный локальный пароль PostgreSQL в `StankinMessengerApi/appsettings.json` на заглушку (например, `Password=YOUR_LOCAL_PASSWORD`), а свой настоящий локальный пароль храните в **User Secrets** Rider (`ПКМ по проекту → Tools → .NET User Secrets`) или в файле `StankinMessengerApi/appsettings.Local.json` (он уже в `.gitignore`).

### 1.2. Создайте пустой репозиторий на GitHub
1. Зайдите на [github.com](https://github.com) и нажмите **New repository**.
2. Укажите имя, например `STANKIN_Messenger_Final`.
3. Выберите **Private** (для командной разработки) или **Public**.
4. **Не** ставьте галочки «Add a README file» и «Add .gitignore» (они уже есть в проекте).
5. Нажмите **Create repository** и скопируйте URL репозитория, например:
   ```text
   https://github.com/<ВАШ_ЛОГИН>/STANKIN_Messenger_Final.git
   ```

---

## Часть 2. Загрузка (Push) проекта на GitHub

### Вариант A. Через терминал (PowerShell / Git Bash / терминал в Rider)
Откройте терминал в папке проекта `D:\Rider\Projects\NewProject\New_STANKIN_Project` и выполните:

```powershell
# 1. Инициализируем Git-репозиторий с основной веткой main
git init -b main

# 2. (Если ещё не настроено имя и email в Git)
git config user.name "Ваше Имя"
git config user.email "your.email@example.com"

# 3. Проверяем список файлов, которые попадут в коммит (убедитесь, что нет bin/, obj/, uploads/)
git status

# 4. Добавляем все файлы и делаем первый коммит
git add .
git commit -m "Initial commit: STANKIN Messenger (.NET 10, 3-schema PostgreSQL, JWT, WebSockets, WebRTC, CI/CD)"

# 5. Привязываем удалённый репозиторий GitHub и отправляем ветку main
git remote add origin https://github.com/<ВАШ_ЛОГИН>/STANKIN_Messenger_Final.git
git push -u origin main

# 6. (Рекомендуется для команды) Создаём и отправляем ветку разработки develop
git checkout -b develop
git push -u origin develop
```

> Если GitHub запросит авторизацию: войдите через встроенное окно браузера **Git Credential Manager** или используйте **Personal Access Token (classic / fine-grained)** вместо пароля аккаунта.

### Вариант B. Напрямую через JetBrains Rider (без командной строки)
1. Откройте `StankinMessenger.sln` в **JetBrains Rider**.
2. В верхнем меню выберите **VCS → Enable Version Control Integration… → Git → OK** (если Git ещё не включён).
3. Нажмите `Ctrl+K` (или откройте вкладку **Commit** слева):
   - Отметьте все файлы проекта (кроме временных).
   - Введите сообщение коммита, например: `Initial commit: STANKIN Messenger`.
   - Нажмите **Commit**.
4. В верхнем меню выберите **Git → Manage Remotes… → `+`**:
   - Name: `origin`
   - URL: `https://github.com/<ВАШ_ЛОГИН>/STANKIN_Messenger_Final.git`
5. Нажмите `Ctrl+Shift+K` (**Git → Push…**) и подтвердите отправку ветки `main`.

---

## Часть 3. Командная работа и CI/CD (инструкция для команды)

В проекте уже настроен готовый пайплайн **GitHub Actions**: `.github/workflows/ci.yml`.

### 3.1. Модель ветвления (Git Flow Lite)
Чтобы участники команды не ломали рабочую версию перед сдачей:
- **`main`** — стабильная ветка продакшена. Прямые пуши в `main` запрещены; обновления попадают сюда только через **Pull Request** после прохождения CI. Каждый merge в `main` автоматически деплоится на хостинг (CD).
- **`develop`** — общая ветка интеграции текущих задач команды.
- **`feature/<имя-задачи>`** / **`fix/<описание>`** — рабочие ветки разработчиков (например, `feature/reactions-ui`, `fix/webrtc-audio`).

### 3.2. Защита веток на GitHub (делает тимлид один раз)
В репозитории GitHub откройте **Settings → Branches → Add branch protection rule**:
1. Branch name pattern: `main`.
2. Включите **Require a pull request before merging** (минимум 1 review).
3. Включите **Require status checks to pass before merging** и выберите проверку **`Build .NET 10 & Verify SQL/Docker`**.
4. Сохраните изменения.

### 3.3. Что делает наш CI/CD пайплайн (`.github/workflows/ci.yml`)
При каждом `push` или `pull_request` в `main` и `develop` GitHub Actions автоматически запускает:
1. **CI — `build-and-verify`**:
   - Скачивает код и устанавливает `.NET 10 SDK`.
   - Выполняет `dotnet restore StankinMessenger.sln`.
   - Собирает проект в конфигурации `Release` (`dotnet build --configuration Release`).
   - Проверяет публикацию (`dotnet publish`).
   - Собирает Docker-образ (`docker build -t stankin-messenger:ci .`), гарантируя, что деплой на Render не упадёт.
2. **CD — `deploy-render`** (только при успешном `push` / merge в `main`):
   - Если в секретах GitHub задан `RENDER_DEPLOY_HOOK_URL`, отправляет `POST`-запрос на Deploy Hook в Render и запускает автоматическое обновление работающего сайта.

### 3.4. Ежедневный цикл работы разработчика в команде
```powershell
# 1. Получить актуальные изменения из develop
git checkout develop
git pull origin develop

# 2. Создать ветку под свою задачу
git checkout -b feature/my-task

# 3. Внести изменения, проверить сборку локально в Rider (Build -> Rebuild Solution)
dotnet build StankinMessenger.sln -c Release

# 4. Закоммитить и отправить ветку на GitHub
git add .
git commit -m "feat: краткое описание изменений"
git push -u origin feature/my-task
```
5. На GitHub нажмите **Compare & pull request** (из `feature/my-task` в `develop`).
6. Дождитесь зелёной галочки **CI (`Build .NET 10 & Verify SQL/Docker`)**.
7. Попросите коллегу провести **Code Review** и нажмите **Merge pull request**.
8. Перед релизом / демонстрацией создайте Pull Request из `develop` в `main` → после merge **CD автоматически выкатит новую версию на Render**.

### 3.5. Подключение секрета для автоматического деплоя (CD)
1. На Render откройте свой Web Service → **Settings → Deploy Hook** и скопируйте URL.
2. На GitHub откройте **Settings → Secrets and variables → Actions → New repository secret**:
   - Name: `RENDER_DEPLOY_HOOK_URL`
   - Secret: вставьте скопированный URL.
3. Готово — теперь каждый merge в `main` проходит CI-сборку и сразу запускает деплой на Render.
