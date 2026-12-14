# Инструкция по выгрузке проекта в `main` на GitHub и командному CI/CD

Данная инструкция адаптирована под ваш локальный репозиторий `D:\Rider\Projects\NewProject\Final_Stankin_Project` и привязанный удалённый репозиторий GitHub (`origin`: `https://github.com/Bobsquaretenen/STANKIN_Messanger_StanokInc_Backend.git`).

---

## Часть 1. Что уже подготовлено в репозитории

Перед отправкой в `main` структура репозитория полностью очищена и приведена к продакшн-виду:
- Удалены устаревшие дубликаты файлов из корня (`Program.cs`, `StankinMessengerApi.csproj`, `Models/`, `wwwroot/`, `bin/`, `obj/`) и вложенный дубликат `STANKIN_Messanger_StanokInc_Backend/`.
- Персональный пароль PostgreSQL вынесен из `StankinMessengerApi/appsettings.json` в локальный файл `StankinMessengerApi/appsettings.Local.json`, который **исключён из Git** через `.gitignore` (в репозиторий попадает безопасный шаблон `appsettings.Local.json.example`).
- В корне организованы все необходимые файлы: `StankinMessenger.sln`, `StankinMessengerApi/`, `Dockerfile`, `.dockerignore`, `render.yaml`, `.github/workflows/ci.yml`, `messenger_db_backup.sql`, `ERD-diagram.jpg`, `import_samples/*.xlsx`, `README.md` и руководства.

---

## Часть 2. Отправка готового проекта в ветку `main` на GitHub

### Вариант A. Через PowerShell / терминал Rider (рекомендуется)

Откройте терминал в папке `D:\Rider\Projects\NewProject\Final_Stankin_Project` и выполните шаги по порядку:

```powershell
# 1. Перейдите в папку проекта и убедитесь, что вы на ветке main
cd D:\Rider\Projects\NewProject\Final_Stankin_Project
git branch

# 2. Проверьте, какие файлы изменены/удалены и что НЕТ bin/, obj/, uploads/ и appsettings.Local.json
git status

# 3. Добавьте все изменения (включая удаления старых дубликатов и новые файлы)
git add -A

# 4. Ещё раз проверьте индекс перед коммитом
git status -s

# 5. Создайте коммит
git commit -m "Prepare production-ready project for Render deployment, CI/CD, cross-platform README, and Excel import templates"

# 6. Синхронизируйте ветку main (если на GitHub были новые коммиты) и отправьте изменения
git pull origin main --rebase
git push -u origin main
```

> **Проверка после push:** откройте `https://github.com/Bobsquaretenen/STANKIN_Messanger_StanokInc_Backend` на вкладке **Code** (ветка `main`) и на вкладке **Actions** — пайплайн `CI/CD — STANKIN Messenger` запустится автоматически и должен загореться зелёным.

### Вариант B. Через интерфейс JetBrains Rider

1. Откройте `D:\Rider\Projects\NewProject\Final_Stankin_Project\StankinMessenger.sln` в **JetBrains Rider**.
2. В правом нижнем углу убедитесь, что активна ветка **`main`**.
3. Нажмите **`Ctrl+K`** (вкладка **Commit**):
   - Убедитесь, что отмечены все изменения в `Changes` (новые файлы, правки и удаления устаревших дубликатов) и среди них нет `appsettings.Local.json`.
   - Введите сообщение коммита: `Prepare final project for deployment`.
   - Нажмите **Commit and Push…** → подтвердите отправку в `origin/main`.

### Если нужно привязать другой (новый) репозиторий GitHub
```powershell
git remote set-url origin https://github.com/<ВАШ_ЛОГИН>/<НОВЫЙ_РЕПОЗИТОРИЙ>.git
git push -u origin main
```

---

## Часть 3. Командная работа и CI/CD (`.github/workflows/ci.yml`)

В репозитории настроен готовый пайплайн GitHub Actions: [`.github/workflows/ci.yml`](./.github/workflows/ci.yml).

### 3.1. Модель ветвления для команды
- **`main`** — стабильная ветка продакшена. Прямые пуши рекомендуется закрыть через Branch Protection; изменения вливаются через **Pull Request** после зелёного CI. Каждый merge в `main` автоматически деплоится на Render.
- **`develop`** — ветка интеграции задач команды (создаётся один раз: `git checkout -b develop && git push -u origin develop`).
- **`feature/<задача>`** / **`fix/<баг>`** — личные ветки разработчиков.

### 3.2. Что автоматически проверяет CI/CD
При каждом `push` и `pull_request` в `main` или `develop`:
1. **`build-and-verify` (CI):**
   - Устанавливает `.NET 10 SDK` на `ubuntu-latest`.
   - Выполняет `dotnet restore StankinMessenger.sln`.
   - Собирает проект в конфигурации `Release` (`dotnet build --configuration Release --no-restore`).
   - Проверяет публикацию (`dotnet publish`).
   - Собирает `Dockerfile` (`docker build -t stankin-messenger:ci .`), чтобы гарантировать успешный деплой на Render.
2. **`deploy-render` (CD — только при `push` в `main`):**
   - Если в секретах GitHub задан `RENDER_DEPLOY_HOOK_URL`, отправляет `POST`-запрос на Deploy Hook в Render и запускает автообновление сайта.

### 3.3. Настройка защиты ветки `main` и секрета CD на GitHub
1. **Branch Protection:** GitHub → **Settings → Branches → Add branch protection rule**:
   - Branch name pattern: `main`
   - Включите **Require a pull request before merging**
   - Включите **Require status checks to pass before merging** → выберите **`Build .NET 10 & Verify SQL/Docker`**
2. **Секрет Render Deploy Hook (опционально, если выключен Auto-Deploy на Render):**
   - В Render: откройте Web Service → **Settings → Deploy Hook** → скопируйте URL.
   - В GitHub: **Settings → Secrets and variables → Actions → New repository secret** → Name: `RENDER_DEPLOY_HOOK_URL`, Secret: вставьте URL.

### 3.4. Ежедневный цикл разработчика
```powershell
git checkout develop
git pull origin develop
git checkout -b feature/my-feature
# ... внесение изменений и локальная проверка: dotnet build StankinMessenger.sln -c Release
git add -A
git commit -m "feat: описание задачи"
git push -u origin feature/my-feature
```
Далее откройте **Pull Request** на GitHub → дождитесь зелёного статуса CI → пройдите Code Review → выполните **Merge**.
