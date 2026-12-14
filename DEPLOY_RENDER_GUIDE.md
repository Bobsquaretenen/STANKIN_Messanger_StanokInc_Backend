# Инструкция по развёртыванию СТАНКИН Мессенджера на Render.com

Проект полностью готов к бесплатному развёртыванию на **[Render.com](https://render.com/)**:
- [`Dockerfile`](./Dockerfile) — мультистейдж сборка ASP.NET Core 10.
- [`render.yaml`](./render.yaml) — Render Blueprint, создающий одновременно **Web Service (Docker)** и **PostgreSQL**.
- Автоматическая поддержка `PORT`, `DATABASE_URL` (`postgres://...` с SSL), обратного прокси (`X-Forwarded-Proto`) и healthcheck-маршрута `/health`.
- **Автоматическая инициализация базы данных:** при первом запуске приложение само создаёт все 3 схемы (`identity`, `chat`, `storage`), 9 таблиц и заполняет их стартовыми пользователями и учебным чатом — вручную выполнять SQL на Render **не требуется**.

---

## 1. Учётные данные, которые создаются в БД автоматически

После успешного деплоя в базе данных сразу будут доступны следующие учётные записи (пароли сохраняются в БД в зашифрованном виде PBKDF2-SHA256):

| Роль | Страница входа | Логин / Студенческий билет | Пароль | ФИО |
| :--- | :--- | :--- | :--- | :--- |
| **Администратор** | Администратор | `admin` | `admin123` | Администратор |
| **Преподаватель** | Преподаватель | `teacher` | `teacher123` | Петров Пётр Петрович |
| **Студент (ИДБ-24-18)** | Студент | `241801` | `student123` | Иванов Иван Иванович |
| **Студент (ИДБ-24-18)** | Студент | `241802` | `student123` | Смирнова Анна Сергеевна |
| **Студент (ИДБ-24-18)** | Студент | `241803` | `student123` | Кузнецов Дмитрий Олегович |
| **Студент (ИДБ-24-19)** | Студент | `241901` | `student123` | Попова Мария Андреевна |
| **Студент (ИДБ-24-19)** | Студент | `241902` | `student123` | Соколов Артём Игоревич |

Также автоматически создаются:
- групповой чат **`ИДБ-24-18 · Программирование`** (владелец — `teacher`, участники — студенты `241801`, `241802`, `241803`) с приветственным сообщением;
- стартовая запись в журнале администратора `storage.story`.

> **Если хотите задать свой пароль администратора сразу при деплое:** измените переменную окружения `Seed__AdminPassword` на Render перед первым запуском (или после деплоя смените пароли в панели администратора).

---

## 2. Способ 1 (Самый быстрый — 1 клик): Деплой через Render Blueprint (`render.yaml`)

Этот способ создаёт и Web Service, и базу данных PostgreSQL автоматически, сразу связывая их через `DATABASE_URL`.

1. Убедитесь, что проект загружен в ветку `main` на GitHub (см. [`GITHUB_AND_CICD_GUIDE.md`](./GITHUB_AND_CICD_GUIDE.md)).
2. Перейдите на [https://render.com](https://render.com) и войдите через **GitHub**.
3. В правом верхнем углу нажмите **New + → Blueprint**.
4. Выберите репозиторий **`STANKIN_Messanger_StanokInc_Backend`** (ветка `main`).
5. Render автоматически прочитает [`render.yaml`](./render.yaml) и покажет 2 ресурса:
   - **Web Service:** `stankin-messenger` (Runtime: `Docker`, Plan: `Free`)
   - **PostgreSQL:** `stankin-messenger-db` (Database: `stankin_messenger`, User: `stankin`, Plan: `Free`)
6. Нажмите **Apply** (или **Approve**).
7. Дождитесь окончания сборки Docker-образа (обычно 3–5 минут). Перейдите в **stankin-messenger → Logs** и убедитесь, что появились строки:
   ```text
   Схемы базы данных (identity, chat, storage) проверены и актуальны.
   Создан администратор по умолчанию: admin / admin123. Смените пароль!
   Созданы демо-данные: преподаватель teacher/teacher123, студенты 241801…241902 / student123.
   Now listening on: http://0.0.0.0:10000
   ```
8. Откройте выданный HTTPS-адрес вида `https://stankin-messenger.onrender.com`:
   - Проверьте healthcheck: `https://stankin-messenger.onrender.com/health` → `{"status":"ok"}`.
   - Войдите как `admin` / `admin123`, перейдите в **Учебные группы → ИМПОРТ ИЗ EXCEL** и при желании загрузите дополнительные группы из папки [`import_samples/`](./import_samples).

---

## 3. Способ 2 (Долгосрочный бесплатный вариант): Render Web Service + внешняя БД Neon.tech

> **Почему это важно:** бесплатная PostgreSQL на Render действует **30 дней**, после чего удаляется. Если нужно, чтобы база жила **бессрочно и бесплатно**, используйте бесплатный PostgreSQL от **[Neon.tech](https://neon.tech)** (512 МБ бесплатно навсегда, банковская карта не требуется) или **[Supabase](https://supabase.com)**.

### Шаг 1. Создайте бесплатную PostgreSQL на Neon.tech
1. Зарегистрируйтесь на [https://neon.tech](https://neon.tech) через GitHub.
2. Нажмите **Create Project** → название `stankin-messenger`, регион `Europe (Frankfurt)`.
3. Скопируйте **Connection string** (выберите вкладку **Direct connection**, без `-pooler`), например:
   ```text
   postgresql://neondb_owner:ПАРОЛЬ@ep-xxxxx.eu-central-1.aws.neon.tech/neondb?sslmode=require
   ```

### Шаг 2. Создайте Web Service на Render
1. На [https://render.com](https://render.com) нажмите **New + → Web Service**.
2. Подключите репозиторий **`STANKIN_Messanger_StanokInc_Backend`**.
3. Задайте параметры:
   - **Name:** `stankin-messenger`
   - **Branch:** `main`
   - **Language / Runtime:** `Docker`
   - **Dockerfile Path:** `./Dockerfile`
   - **Instance Type:** `Free`
   - **Health Check Path:** `/health`
4. В разделе **Environment Variables** добавьте переменные:

| Ключ | Значение | Назначение |
| :--- | :--- | :--- |
| `ASPNETCORE_ENVIRONMENT` | `Production` | Режим продакшена |
| `DATABASE_URL` | Строка подключения из Neon.tech (`postgresql://...`) | Подключение к PostgreSQL (SSL включится автоматически) |
| `Jwt__Key` | Случайная строка >= 40 символов (нажмите Generate) | Секретный ключ подписи JWT-токенов |
| `Seed__AdminLogin` | `admin` | Логин первого администратора |
| `Seed__AdminPassword` | `admin123` (или свой сложный пароль) | Пароль первого администратора |
| `Seed__DemoData` | `true` | Автоматически создать `teacher`, студентов `241801`–`241902` и учебный чат |

5. Нажмите **Deploy Web Service**. При первом запуске приложение само создаст схемы `identity`, `chat`, `storage` в Neon и заполнит начальные данные.

---

## 4. Ручная проверка / просмотр БД на Render (опционально)

Если вы хотите вручную посмотреть таблицы в созданной БД на Render:
1. В Render откройте `stankin-messenger-db` → вкладка **Info** → скопируйте **External Database URL** (или команду `PSQL Command`).
2. Выполните в терминале (или подключитесь через JetBrains Rider Database Tool Window / DBeaver):
   ```bash
   psql "<EXTERNAL_DATABASE_URL>" -c "SELECT id_user, login, role, study_group, full_name FROM identity.users ORDER BY id_user;"
   ```

---

## 5. Важные особенности бесплатного тарифа Render

- **Автоматический HTTPS и WSS (`wss://`)**: Render бесплатно выпускает TLS-сертификат, поэтому **WebSockets**, **запись голосовых сообщений** и **WebRTC (камера/микрофон/демонстрация экрана)** работают прямо в браузере с любых устройств.
- **«Засыпание» Free Web Service**: через 15 минут без запросов бесплатный контейнер засыпает; первый запрос после паузы просыпается за 30–50 секунд. За 2 минуты до защиты/демонстрации просто откройте `/health` (или настройте бесплатный мониторинг раз в 10 минут через [UptimeRobot](https://uptimerobot.com)).
- **Хранение загруженных файлов (`uploads/`)**: диск бесплатного контейнера Render очищается при редеплое. Для постоянной эксплуатации в будущем рекомендуется подключить бесплатное S3-хранилище (**Cloudflare R2** — 10 ГБ бесплатно).
- **WebRTC за строгими корпоративными сетями**: публичные STUN-серверы Google уже настроены в `wwwroot/js/videoCall.js`; если в университетском Wi-Fi блокируется P2P-трафик, добавьте бесплатный TURN-сервер ([Metered.ca Open Relay](https://www.metered.ca/tools/openrelay/)) в массив `ICE_CONFIG.iceServers`.
