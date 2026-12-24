# REST API — Negotiation MVP

Источник машинного контракта: `/openapi/v1.json` в Development; схема генерируется ASP.NET Core из актуальных DTO/endpoints. `/api/health` возвращает `{status:"ok"}`. Cookie auth, CSRF header `X-CSRF-Token` для любых мутаций, `GET /api/auth/csrf-token` перед записью. Problem Details с безопасным code, статусами 400/401/403/404/409/422/429/502/503/504. Данные API не кешируются браузером. Для ресурсов вне организации/владения — 404.

## Сохранённые Identity и Knowledge

- POST `/api/auth/register`, `/login`, `/logout`, `/change-password`; GET `/api/auth/me`, `/csrf-token`.
- GET `/api/organization`; GET/POST `/api/employees`; PATCH `/api/employees/{id}/access` — Manager.
- GET/POST `/api/documents`; GET `/api/documents/{id}`, `/preview`, `/download`; DELETE `/api/documents/{id}` — Manager своей организации. Multipart file PDF/DOCX, Idempotency-Key UUID для безопасного повтора загрузки; paging cursor. Извлечение и ограничения файлов сохранены.

## Сценарии — Manager

| Метод | URL | Действие |
| --- | --- | --- |
| POST | `/api/simulator/scenarios` | Создать draft, 201 |
| GET | `/api/simulator/scenarios?offset=0&limit=20` | `{items,nextOffset}` своей организации |
| GET/PUT | `/api/simulator/scenarios/{id}` | Просмотреть/обновить draft с version |
| POST | `/api/simulator/scenarios/{id}/activate` | `{version}`, draft → active |
| POST | `/api/simulator/scenarios/{id}/archive` | `{version}`, закрыть новые старты, историю сохранить |

Тело create/update: `documentIds: UUID[]` (0–5, distinct), `title` ≤160, `description` ≤600, `employeeGoal` ≤800, `customerRole` ≤400, `situation` ≤1200, `customerBehavior` ≤800 (характер клиента), `customerNeeds` ≤800, `objections` 1–5 непустых строк ≤300, `openingMessage` ≤1000, `version` для update. Все текстовые поля непустые. Ответ ScenarioView содержит те же поля плюс id/status/version. ProgramId отсутствует. Активный сценарий не редактируется.

Документы проверяются по организации/готовности при save/activate/start. Чужой/удалённый — 404, неготовый — 409 documents_not_ready, превышение бюджета — 422 simulation_context_limit. Пустой выбор разрешён: контекстом остаётся описание сценария.

## Тренировки — Employee

- GET `/api/simulator/available-scenarios`: активные своей организации, только `id,title,description,employeeGoal,remainingSessions,activeSessionId`. Скрытые поведение/потребности/возражения/контекст не выдаются.
- POST `/api/simulator/sessions`: **`{scenarioId,requestId}`**; AssignmentId/ProgramId/диагностика не нужны. Повтор того же requestId возвращает ту же сессию; другое содержимое — 409. Только active-сценарий той же организации. Квота 3 сессии по сотруднику/сценарию, не более одной active.
- POST `/api/simulator/sessions/{id}/messages`: `{clientMessageId,text}`. Текст до 1000 символов, до 8 реплик сотрудника. Повтор ID с тем же текстом не создаёт лишний ход; изменённый текст — 409. STT использует этот же текстовый контракт.
- POST `/api/simulator/sessions/{id}/complete`: закрыть и оценить. Требуется хотя бы один ход сотрудника. Повтор успешного complete возвращает сохранённую оценку.
- POST `/api/simulator/sessions/{id}/evaluation/retry`: только failed, cooldown и остаток попыток. Не более 3 попыток оценки.
- GET `/api/simulator/my-sessions?scenarioId=&offset=0&limit=20`: только собственная история.

GET `/api/simulator/sessions/{id}` и `/{id}/evaluation`: собственный Employee либо Manager той же организации. DTO SessionView: id/scenarioId/employeeId/employeeName/title/employeeGoal/customerRole, статусы/даты, квоты, provider, messages, evaluation. AssignmentId/ProgramId и внутренние снимки не выдаются. Message: id/sequenceNumber/role/content/createdAtUtc. Evaluation: modelName/provider/totalScore/scorePercent/createdAtUtc/result. Result: пять criteria `{code,score,explanation,evidenceMessageNumbers}`, strengths/weaknesses/recommendations/summary. Итоговый процент вычисляет сервер.

Manager GET `/api/simulator/results?employeeId=&scenarioId=&offset=0&limit=20` — история своей команды. Employee этот endpoint недоступен.

## Reporting практики

Manager GET `/api/reports/overview`: employeeCount/scenarioCount/sessionCount/evaluatedCount/averageScore. GET `/api/reports/sales-performance`; Employee GET `/api/my-reports/sales-performance`. Фильтры employeeId/scenarioId/fromUtc/toUtc/evaluationStatus, offset/limit (1–100). Интервал `[fromUtc,toUtc)`, входные даты нормализуются UTC. Employee всегда ограничен своим Id, даже при передаче чужого employeeId.

SalesReport: metrics (счётчики, averageScore/bestScore nullable, latest с сохранёнными рекомендациями), criteria с sampleCount/needsPractice и порогом, history с nextOffset, scenarios. История не содержит полные переписки; их открывают отдельным авторизованным GET сессии.

## Удалённые контракты

`/api/programs`, `/api/learning-assignments`, `/api/my-learning`, `/api/my-learning/{assignment}/simulator/*`, `/api/reports/programs`, `/employees`, `/assignments`, теоретические `/api/my-reports/overview` и `/assignments/*` больше не зарегистрированы (404). Старые frontend клиенты должны обновиться вместе с Backend. Identity/Knowledge и команды диалога/оценки сохранены. Новые поля/сигнатуры — намеренное изменение контракта по задаче реструктуризации.

## Голосовой режим

GET `/api/simulator/voice-settings` — Employee: maxAudioBytes/minSeconds/maxSeconds/mimeTypes/provider. POST `/api/simulator/sessions/{id}/transcriptions` — Employee/owner/organization/active с остатком ходов, CSRF и отдельным speech rate limit. Один multipart field `file`, WebM/Opus, Ogg/Opus или MP4/M4A. До 10 МиБ, 0.5–45с по конфигурации; сервер проверяет структуру/длительность и не сохраняет аудио. Ответ `{text,language:"ru"}`. Endpoint не создаёт сообщения, не вызывает диалоговый LLM и не сохраняет расшифровку; далее UI вызывает прежний Send. Повторная проверка active/квот после STT защищает гонку с завершением.

Коды: 400 invalid_audio_multipart, 413 audio_too_large, 415 unsupported_audio, 422 empty_audio/invalid_audio/audio_duration/empty_transcription; 429 speech_busy либо provider rate limit с Retry-After, прежние auth/owner/status/AI ошибки. [Полный контракт и состояния](VOICE_SIMULATOR.md). Добавление customerRole к безопасному SessionView не меняет исторические snapshots/БД.
