# Отчёт о тестировании СТАНКИН Мессенджер

- **Дата прогона:** 14.12.2026
- **Среда:** .NET 10.0 (`Release`), xUnit 2.9 / VSTest 3.1.4, ASP.NET Core `WebApplicationFactory`, PostgreSQL 18 (изолированная временная БД `stankin_test_*`)
- **Исходный файл результатов (TRX):** [test-results.trx](TestResults/test-results.trx)
- **Итог:** **39 / 39 тестов пройдено (100%)**, провалено: **0**, пропущено: **0**
- **Общее время прогона:** `43.03 с` (включая автоматическое создание временной БД, применение 3-схемной миграции `identity`/`chat`/`storage`, сидирование и последующее удаление временной БД)

---

## Сводка по 5 категориям тестирования

| № | Категория тестирования | Тестовый класс | Тест-кейсов | Пройдено | Провалено | Статус |
|---|---|---|---:|---:|---:|:---:|
| 1 | Функциональное и тестирование в реальном времени | `FunctionalAndRealtimeTests` | 7 | 7 | 0 | ✅ PASS |
| 2 | Безопасность и конфиденциальность | `SecurityAndPrivacyTests` | 15 | 15 | 0 | ✅ PASS |
| 3 | Производительность и нагрузочное тестирование | `PerformanceAndLoadTests` | 4 | 4 | 0 | ✅ PASS |
| 4 | Кроссбраузерность, адаптивность и регрессия UI | `CrossBrowserAndResponsiveTests` | 8 | 8 | 0 | ✅ PASS |
| 5 | Интеграционное тестирование и API | `IntegrationsAndApiTests` | 5 | 5 | 0 | ✅ PASS |
| | **ИТОГО** | **5 наборов** | **39** | **39** | **0** | **✅ 100%** |

---

## Дефекты, выявленные и исправленные в ходе автотестирования и живой проверки в браузере

1. **Сбой скачивания файлов (`HTTP 400 Bad Request` на `?download=1`):**
   - *Причина:* эндпоинт `GET /api/files/{messageId}` в `MessageEndpoints.cs` принимал `bool? download`, из-за чего `?download=1` отклонялся ASP.NET Core на этапе model binding.
   - *Исправление:* параметр переведён на `string? download` (поддержка и `"1"`, и `"true"`), добавлена нормализация параметризованных MIME-типов (`audio/webm;codecs=opus` → `audio/webm`) и клиентская загрузка через авторизованный `Blob`.
2. **Приоритет переменных окружения относительно `appsettings.Local.json`:**
   - *Исправление:* в `Program.cs` добавлен `.AddEnvironmentVariables()` после `AddJsonFile("appsettings.Local.json")`.
3. **Блокировка открытия вкладки видеозвонка браузерным popup-блокером:**
   - *Причина:* `window.open()` вызывался после `await apiFetch(...)` (вне синхронного контекста клика).
   - *Исправление:* резервирование вкладки звонка (`reserveCallTabSync`) перенесено в синхронный обработчик клика до сетевого запроса с фоллбэком на текущую вкладку.
4. **Дублирование плитки участника при повторном входе одного пользователя в звонок:**
   - *Исправление:* в `RealtimeHub.HandleCallJoinAsync` добавлена дедупликация по `UserId` (закрытие старого соединения того же пользователя) + проверка в `videoCall.js`.
5. **Перекрытие заголовка «Список групп» и индикатора WebSocket логотипом СТАНКИН на экранах ≤ 1580 px:**
   - *Исправление:* добавлен адаптивный класс `.stankin-corner-logo` в `app.css` (`chatT.html`, `chatS.html`).
6. **Отображение `0:00` у голосовых WebM в Chromium:**
   - *Исправление:* добавлен обход особенности Chrome MediaRecorder (`duration === Infinity`) в `shared.js` для корректного расчёта длительности и перемотки.

---

## Подробные результаты по категориям

### 1. Функциональное и тестирование в реальном времени (`Category=Functional`)

| Тест | Время | Что проверено | Статус |
|---|---:|---|:---:|
| `Auth_AllThreeRoles_CanLoginAndVerifySession` | 132 мс | Вход `admin`, `teacher`, `241801`, проверка `/api/me`, отклонение входа с чужой ролью (`401`) | ✅ |
| `ChatAndMessages_FullCrud_ReadReceipts_AndSearch` | 646 мс | Создание чата с учебной группой, отправка/редактирование/удаление сообщений, глобальный поиск `/api/chats/search`, отметки прочтения (`message_reads`) и отчёт `/reads` | ✅ |
| `Reactions_StudentLimit1_TeacherLimit3_EnforcedProperly` | 604 мс | Лимит реакций: студент — максимум 1 (новая заменяет старую); преподаватель — максимум 3 (4-я вытесняет самую старую) | ✅ |
| `MultimediaUploadAndDownload_ImageVoiceVideoFile_WorksWithNormalizedMimeAndRange` | 222 мс | Загрузка и выдача голосового `.webm` (`audio/webm;codecs=opus` → `audio/webm`, `durationSec`, HTTP `206 Partial Content` Range), документа `.txt` (`?download=1`, `Content-Disposition: attachment`), изображения `.png` | ✅ |
| `VideoCall_StartDoesNotAutoSendMessage_AttendanceWorks_AndTeacherLogoutEndsCall` | 251 мс | Старт видеозвонка **не** создаёт автоматическое сообщение `[CALL]` в чате, работает отметка посещаемости, выход преподавателя (`/api/logout`) автоматически завершает активный звонок | ✅ |
| `RealtimeWebSocket_MessagingBroadcast_AndWebRtcSignalingRelay` | 326 мс | Подключение двух WebSocket-клиентов, `ping` → `pong`, мгновенный broadcast `chat:updated` и `call:status`, полный цикл WebRTC-сигналинга (`call:join`, `call:joined`, `call:peer-joined`, `call:offer`, `call:answer`, `call:ice`, `call:ended`) | ✅ |
| `VideoCall_SameUserRejoiningFromSecondTab_IsDeduplicated` | 314 мс | Повторное подключение того же пользователя в звонок со второй вкладки дедуплицируется по `UserId` (`peers.Length == 0`, `participantsCount == 1`) | ✅ |

---

### 2. Безопасность и конфиденциальность (`Category=Security`)

| Тест | Время | Что проверено | Статус |
|---|---:|---|:---:|
| `UnauthenticatedRequests_MustReturn401` (6 маршрутов) | 2–36 мс | Анонимные запросы к `/api/me`, `/api/chats`, `/api/admin/stats`, `/api/admin/users`, `/api/study-groups`, `/api/files/1` отклоняются с `401 Unauthorized` | ✅ |
| `TamperedOrInvalidJwt_MustBeRejectedWith401` | 54 мс | Подмена подписи JWT и невалидные токены отклоняются с `401 Unauthorized` | ✅ |
| `Rbac_StudentsAndTeachers_CannotAccessPrivilegedEndpoints` | 132 мс | Студент и преподаватель получают `403 Forbidden` при попытке доступа к `/api/admin/*`, студент не может создавать чаты и просматривать `/api/study-groups` | ✅ |
| `CrossChatIdorPrevention_NonMemberCannotReadMessagesOrDownloadFiles` | 1043 мс | Студент из другой группы (`241901`) не может читать сообщения, отправлять сообщения, скачивать файлы и смотреть статус звонка чужого чата (`403 Forbidden`) | ✅ |
| `ReadOnlyChat_BlocksStudentMessagesAndUploads_AllowsTeacher` | 123 мс | При `isOpen = false` студент получает `403` на отправку текста, загрузку файлов и старт звонка; преподаватель сохраняет полный доступ | ✅ |
| `DangerousExecutableUploads_MustBeBlocked` (`.exe`, `.ps1`, `.bat`, `.dll`) | 78–109 мс | Загрузка исполняемых файлов и скриптов блокируется сервером с `400 Bad Request` | ✅ |
| `PathTraversal_AndSvgInlineXss_AndPasswordHashExposure_Protected` | 178 мс | Блокировка Path Traversal (`../../appsettings.json`), проверка PBKDF2-хэширования (100 000 итераций), отсутствие `passwordHash` в ответах API, принудительная отдача `.svg` с `Content-Disposition: attachment` и `X-Content-Type-Options: nosniff` | ✅ |

---

### 3. Производительность и нагрузочное тестирование (`Category=Performance`)

| Тест | Сценарий нагрузки | Измеренные метрики | Статус |
|---|---|---|:---:|
| `ConcurrentApiReads_60ParallelRequests_AllSucceedWithinLatencyBudget` | 60 запросов `GET /api/chats` (конкурентность: 12) | **147.4 RPS**, Avg `72.4 мс`, **P50 `61.9 мс`**, **P95 `134.3 мс`**, Max `152.4 мс`, ошибок: `0` | ✅ |
| `ConcurrentMessageWrites_40MessagesBurst_ZeroErrorsAndAllPersisted` | 40 одновременных записей `POST /api/messages` | **24.4 RPS**, Avg `455.4 мс`, P50 `287.8 мс`, P95 `1429.5 мс`, Max `1615.6 мс`, 40/40 в БД | ✅ |
| `ConcurrentWebSockets_20SimultaneousClients_LowPingPongRtt` | 20 одновременных WebSocket-клиентов (`ping` → `pong`) | **Avg `25.2 мс`**, **P50 `24.7 мс`**, **P95 `27.5 мс`**, Max `39.1 мс`, 100% доставлено | ✅ |
| `FileUpload_2MbBinaryThroughput_AndMax50MbPolicyConfigured` | Загрузка + скачивание бинарного файла 2 МБ + проверка лимита 50 МБ | Upload **`392.4 мс`**, Download **`85.0 мс`**, побайтовое совпадение, лимит `52 428 800 Б` | ✅ |

---

### 4. Кроссбраузерная совместимость, адаптивность и регрессия UI (`Category=CrossBrowser`)

| Тест | Время | Что проверено | Статус |
|---|---:|---|:---:|
| `AllHtmlPages_ServedWithUtf8ViewportNoStoreAndZeroBrokenAssets` (6 страниц) | 9–63 мс | Все 6 HTML-страниц (`index`, `loginToAccountG`, `chatT`, `chatS`, `call`, `adminPan`) отдаются с `UTF-8`, `<meta name="viewport">`, `Cache-Control: no-store`, все локальные CSS/JS/иконки/шрифты возвращают `200 OK` (0 битых ссылок) | ✅ |
| `CssAndResponsiveRules_VerifyAllUiFixesAndBreakpoints` | 27 мс | Адаптивные `@media (max-width: 768px)` и `max-md`, `object-fit: contain` для видеопотока, 3 состояния `.ws-dot` (`good`/`poor`/`offline`), стили полноэкранного режима, лайтбокса, меню реакций и полновысотного layout админки | ✅ |
| `UiRegression_RemovedObsoleteControls_AndCrossBrowserJsFallbacksPresent` | 24 мс | Отсутствие `#audioCallBtn`, `#endForAllBtn`, `#callModeBadge` и `h-[calc(100vh-74px)]`; наличие `#fullscreenShareBtn`, кроссбраузерных кодеков `MediaRecorder` (`webm`/`ogg`/`mp4`), `webkitRequestFullscreen` и STUN-серверов | ✅ |

---

### 5. Интеграционное тестирование и API (`Category=Integration`)

| Тест | Время | Что проверено | Статус |
|---|---:|---|:---:|
| `HealthEndpoint_ReturnsOkStatus` | 11 мс | `GET /health` возвращает `200 OK` и `{"status":"ok"}` | ✅ |
| `PostgresThreeSchemaIntegrity_AllOfficialTablesExist` | 23 мс | Проверка через `information_schema.tables`: все 9 таблиц в 3 схемах (`identity`, `chat`, `storage`) созданы корректно | ✅ |
| `AdminActivityLog_PersistsInStorageStoryAcrossRequests` | 380 мс | Действия создания/удаления пользователей сохраняются в `storage.story` и возвращаются через `GET /api/admin/activity` | ✅ |
| `ConnectionStringHelper_ParsesRenderPostgresUrisAndStandardStrings` | 9 мс | Корректный разбор `postgres://` (Render + `SSL Mode=Require`), `postgresql://localhost` (`SSL Mode=Prefer`), URL-кодированных паролей и стандартных ADO.NET строк | ✅ |
| `ExcelSampleFiles_ParseValidOpenXmlAndImportViaAdminApi` | 1056 мс | Чтение всех 4 реальных `.xlsx` файлов из `import_samples/` (OpenXML) и массовый импорт студентов через `POST /api/admin/users/import` без ошибок | ✅ |
