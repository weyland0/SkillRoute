# REST-контракты MVP

## Общий формат

Базовый путь — `/api`. В таблицах `…` означает этот префикс. Организацию определяет сервер по аутентифицированному пользователю. Пользователь принадлежит ровно одной организации. Identity & Organizations, Knowledge Base, Learning Designer и Learning & Assessment описывают реализованные операции. Остальные разделы фиксируют проект будущих модулей.

- В запросах и ответах используется JSON с именами полей в camelCase, идентификаторами UUID в строках и датами ISO 8601 в UTC. Исключения по формату указаны у операций. Поля в описаниях обязательны. `T|null` означает обязательное поле с допустимым null. Маркер `?` означает необязательное входное поле.
- Проектируемые списки учебных модулей используют `?limit=20&cursor=…`. Значение `limit` от 1 до 100, первый запрос не передаёт `cursor`. Ответ `Page<T> = {items: T[], nextCursor: string|null}`. Курсор непрозрачен, связан с организацией, пользователем, операцией, сортировкой и фильтрами. Некорректный курсор возвращает `400 invalid_cursor`. Сортировка по дате убывания, затем по UUID убывания, если не оговорено иное. Списки сотрудников и назначений используют отдельно описанные `offset` и `limit`.
- Сессия передаётся cookie. Каждый изменяющий запрос требует заголовок `X-CSRF-Token` и соответствующий cookie. Токен выдаёт `GET /api/auth/csrf-token` для текущей сессии, в том числе до входа. Ответы API имеют `Cache-Control: no-store`.
- Для операций, отмеченных `[K]`, обязателен UUID в `Idempotency-Key`. Область ключа — организация, пользователь, HTTP-операция с параметрами пути и ключ. В течение 24 часов идентичный запрос возвращает исходный код успеха и актуальное представление того же ресурса. Другой запрос с тем же ключом возвращает `409 idempotency_mismatch`. Одновременный повтор возвращает тот же результат либо `409 request_in_progress`, допускающий повтор с тем же ключом. Для загрузки отпечаток включает нормализованное имя и байты файла, для условных команд — также исходный `If-Match`. Перед возвратом результата снова проверяются доступ и владелец, затем ключ проверяется до повторной проверки предусловий команды.
- Ответ об ошибке — `application/problem+json`: `{type: string, title: string, status: number, code: string, traceId: string, errors?: Record<string, string[]>}`. Поля в `errors` используют точечный путь. Для `429` указывается `Retry-After` в секундах.
- Общие ошибки — `401 unauthenticated` (нет действующей сессии), `403 forbidden` (роль не подходит), `403 password_change_required` (требуется смена временного пароля), `404 not_found` (ресурс отсутствует или принадлежит другой организации), `400 invalid_request` (неверный формат тела или фильтра). Операции записи также могут вернуть `403 csrf_invalid`. Для `[K]` применяются общие ошибки ключа. Неожиданный сбой возвращает `500 internal_error`. Таблицы содержат дополнительные ошибки каждой операции.
- `202` содержит `Location` ресурса для опроса. Опрос выполняется примерно раз в 2 секунды, пока операция активна. Состояние фоновой ошибки передаётся в успешном ответе ресурса со статусом `failed`. UI останавливает опрос и показывает доступное действие.

В описаниях `id` и поля с окончанием `Id` — UUID, `*At` — время UTC, `score` и `lessonProgress` проектируемых модулей — целые 0–100; проценты Learning Coach выдаются десятичными числами с точностью до двух знаков. Для объектов ниже указан полный состав публичных полей.

## Identity & Organizations

- `Profile = {id, organizationId, email: string, firstName: string, lastName: string, role: "manager"|"employee", mustChangePassword: boolean, createdAtUtc: timestamp}`
- `Organization = {id, name: string, createdAtUtc: timestamp}`.
- `Employee = {id, firstName: string, lastName: string, email: string, isActive: boolean, mustChangePassword: boolean, createdAtUtc: timestamp}`. Список руководителя включает деактивированных сотрудников и сортируется по фамилии, имени, UUID. Для будущего назначения подходят активные сотрудники.
- Название организации ограничено 160 символами, имя и фамилия — 80, email — 254. Пароли ограничены 128 символами. Для нового пароля требуется минимум 12 символов, строчная и заглавная буквы, цифра и специальный символ.

| Метод и путь | Назначение и доступ | Запрос | Успех | Дополнительные ошибки |
|---|---|---|---|---|
| `GET /api/health` | Проверка HTTP-хоста, публично | Без тела | `200 {status: "ok"}` | — |
| `GET /api/auth/csrf-token` | Получить токен до или после входа | Без тела | `200 {csrfToken: string}`, устанавливает CSRF-cookie при необходимости | — |
| `POST /api/auth/register` | Создать организацию и её руководителя, публично | `{organizationName, firstName, lastName, email, password}`, все поля строки | `201 Profile` | `409 email_exists`, `429 too_many_attempts` |
| `POST /api/auth/login` | Вход, публично | `{email: string, password: string}` | `200 Profile` и cookie сессии | `401 invalid_credentials`, `429 too_many_attempts` |
| `POST /api/auth/logout` | Выход, любая действующая сессия | Без тела | `204`, сессионный cookie очищен | — |
| `GET /api/auth/me` | Собственный профиль, любая действующая сессия | Без тела | `200 Profile` | — |
| `POST /api/auth/change-password` | Смена пароля, любая действующая сессия | `{currentPassword: string, newPassword: string}` | `200 Profile` с обновлённой сессией | `409 concurrent_change`, `429 too_many_attempts` |
| `GET /api/organization` | Текущая организация, любая роль после смены временного пароля | Без тела | `200 Organization` | — |
| `GET /api/employees` | Список сотрудников, руководитель | `offset` по умолчанию 0, `limit` от 1 до 100, по умолчанию 30 | `200 {items: Employee[], nextOffset: number|null}` | — |
| `POST /api/employees` | Создать сотрудника, руководитель | `{firstName: string, lastName: string, email: string}` | `201 {employee: Employee, temporaryPassword: string}`, `Location` карточки | `409 email_exists` |
| `GET /api/employees/{id}` | Карточка сотрудника, руководитель | UUID сотрудника | `200 Employee` | — |
| `PATCH /api/employees/{id}/access` | Включить или отключить доступ, руководитель | `{isActive: boolean}` | `200 Employee` | `409 concurrent_change` |

Регистрация не принимает роль или организацию из запроса и не начинает сессию. Временный пароль возвращается только при создании сотрудника. До смены пароля работают вход, выход, получение профиля, смена пароля и публичные технические операции. Отключение отзывает действующую сессию. В рабочем API пути, принимающие данные организации, используют текущую серверную привязку.

## Knowledge Base

`Document = {id, fileName: string, fileExtension: ".pdf"|".docx", mediaType: string, sizeBytes: number, status: "ready", createdAt, processedAt}`. Публичный список содержит только обработанные документы, доступ к удаляемому документу закрывается сразу после фиксации удаления в БД.

| Метод и путь | Назначение и доступ | Запрос | Успех | Дополнительные ошибки |
|---|---|---|---|---|
| `POST …/documents` | Загрузить и обработать источник, руководитель | `multipart/form-data`, одно поле `file`, до 10 МиБ по умолчанию, необязательный `Idempotency-Key` | `201 Document`, `Location` карточки | `400 invalid_multipart/invalid_file_name/empty_file`, `409 document_quota_exceeded/idempotency_mismatch`, `413 file_too_large`, `415 unsupported_file_type`, `422 invalid_document/protected_pdf/no_extractable_text/document_limits_exceeded/processing_timeout`, `429 upload_busy`, `500 storage_unavailable` |
| `GET …/documents` | Показать загруженные документы, руководитель | Пагинация `limit` и `cursor` | `200 Page<Document>` | `400 invalid_request`, `400 invalid_cursor` |
| `GET …/documents/{documentId}` | Получить метаданные, руководитель | Без тела | `200 Document` | `404 not_found` |
| `GET …/documents/{documentId}/preview` | Получить начальный фрагмент извлечённого текста, руководитель | Без тела | `200 {documentId, text: string, characterCount: number, truncated: boolean}` | `404 not_found` |
| `GET …/documents/{documentId}/download` | Скачать оригинал, руководитель | Без тела | `200`, PDF или DOCX как вложение | `404 not_found`, `500 storage_unavailable` |
| `DELETE …/documents/{documentId}` | Удалить документ и оригинал, руководитель | Без тела | `204` | `404 not_found`, включая повтор после успешного удаления, `500 deletion_pending` при файловой ошибке с последующим повтором |

Загрузка завершается после извлечения текста. Ошибка обработки возвращается сразу, без создания карточки. По умолчанию фрагмент ограничен 5 000 символами. Совпадающие имя и содержимое с тем же ключом в области организации и загрузившего пользователя возвращают тот же документ, пока он хранится. После удаления ключ можно использовать для новой загрузки. Полный текст доступен через внутренний контракт `ReadReadySourcesAsync`.

## Learning Designer

Все операции требуют роль Manager. Организация берётся из серверного контекста. Чужой или отсутствующий идентификатор возвращает `404 not_found`.

- `ProgramSummary = {id, title, description, lessonCount, status, createdAtUtc}`.
- `Program = {id, title, description, learningObjectives, status, revision, generationModel, createdAtUtc, updatedAtUtc, publishedAtUtc, sources, lessons}`. Статус `draft` или `published`, дата публикации до этого равна null.
- `Source = {documentId, fileName}`. Имя зафиксировано при генерации. Старый источник может быть уже удалён.
- `Lesson = {id, sortOrder, title, content, questions}`. `Question = {id, sortOrder, text, options, correctOptionIndex, explanation}`. Варианты — строки, индекс правильного ответа начинается с 0.
- При запросе `PUT` передаются `title`, `description`, `learningObjectives` и массивы `lessons` и `questions`. Порядок задаётся положением элементов в массивах. Для существующего элемента передаётся `id`, для нового поле опускается. Допустимы 1–4 урока, 1–3 вопроса на урок, 2–5 различных ответов на вопрос, 1–6 целей. После сохранения сервер возвращает идентификаторы и новые позиции.

| Метод и путь | Назначение | Запрос | Успех | Дополнительные ошибки |
|---|---|---|---|---|
| `GET …/programs/generation-settings` | Режим и доступность генерации | Без тела | `200 {provider, available, maxDocuments, maxLessons, maxQuestionsPerLesson}` | — |
| `POST …/programs/generate` | Извлечь готовые источники и сгенерировать черновик | `{title, learningGoal?, instructions?, sourceDocumentIds: UUID[]}`, 1–3 разных источника, необязательный `Idempotency-Key` | `201 Program`, `Location`, `ETag` | `400 invalid_sources/invalid_request`, `403 ai_disabled`, `404 not_found`, `409 documents_not_ready/generation_in_progress/idempotency_mismatch`, `422 ai_context_too_large/ai_insufficient_sources/ai_invalid_output`, `429`, `502/503/504` |
| `GET …/programs` | Список программ, новые первыми | `limit`, `cursor`, необязательный `status=draft\|published` | `200 Page<ProgramSummary>` | `400 invalid_cursor/invalid_request` |
| `GET …/programs/{id}` | Карточка с материалами, источниками и ответами для руководителя | Без тела | `200 Program`, `ETag` | — |
| `PUT …/programs/{id}` | Заменить содержимое черновика | Содержимое курса, `If-Match` | `200 Program`, новый `ETag` | `409 invalid_state`, `412 revision_mismatch`, `422 invalid_program`, `428 precondition_required` |
| `POST …/programs/{id}/publish` | Утвердить проверенную ревизию | `{reviewConfirmed: true}`, `If-Match` | `200 Program`, новый `ETag` | `409 invalid_state`, `412 revision_mismatch`, `422 review_required/invalid_program`, `428 precondition_required` |
| `DELETE …/programs/{id}` | Удалить черновик | `If-Match` | `204` | `409 invalid_state`, `412 revision_mismatch`, `428 precondition_required` |

`ETag` имеет вид `"n"`, где n равно `revision`. Проверки публикации выполняются повторно по сохранённому содержимому. Генерация синхронна. Неуспешная попытка не записывает черновик. Успешный повтор с тем же ключом и запросом возвращает ранее созданную программу, пока она существует. Ключ ограничен автором и организацией. Заголовок `Retry-After` передаётся при известном ограничении. Learning Coach реализован на этапе 4; сценарии переговоров остаются проектом.

## Learning & Assessment

Реализован этап 4. Его контракт заменяет первоначальный проект с отметками уроков и отдельным итоговым тестом. Все запросы требуют активной сессии и сменённого временного пароля; POST также требует `X-CSRF-Token`.

| Метод | Путь относительно `/api` | Роль и результат |
|---|---|---|
| POST | `/learning-assignments` | Manager: `{learningProgramId, employeeIds: UUID[]}` (1–100 различных UUID) → 201 `AssignmentView[]`, весь набор атомарен |
| GET | `/learning-assignments` | Manager: фильтры `learningProgramId?`, `employeeId?`, `offset=0`, `limit=20` (1–100) → `AssignmentPage` |
| GET | `/learning-assignments/{id}` | Manager: сводка назначения организации |
| GET | `/my-learning` | Employee: собственные назначения, `offset`, `limit` → `AssignmentPage` |
| GET | `/my-learning/{id}` | Employee: собственная карточка |
| GET | `/my-learning/{id}/diagnostic` | Employee: `QuizView`, первый вопрос каждого урока |
| POST | `/my-learning/{id}/diagnostic/submit` | Employee: `SubmitInput` → обновлённая карточка |
| GET | `/my-learning/{id}/recommendations` | Employee: `Recommendation[]`, до диагностики пустой массив |
| GET | `/my-learning/{id}/lessons/{lessonId}` | Employee после диагностики: `{id,title,content,questions}` без ключей |
| GET | `/my-learning/{id}/lessons/{lessonId}/quiz` | Employee: `QuizView` без ключей |
| POST | `/my-learning/{id}/lessons/{lessonId}/attempts` | Employee: `SubmitInput` → обновлённая карточка с сохранённым разбором |
| GET | `/my-learning/{id}/progress` | Employee: обновлённая карточка |

`SubmitInput = {attemptId: UUID, answers: [{questionId: UUID, selectedOptionIndex: int}]}`. Индекс с нуля. UUID создаётся до отправки, повторяется при сетевом сбое. Ровно один ответ на каждый вопрос, неизвестные вопросы и варианты отвергаются. Повтор UUID с теми же ответами возвращает текущее состояние, с другими — 409. Диагностика однократная; тест урока допускает до трёх попыток до первого успеха.

`QuizView = {title, questions: [{id,text,options:string[]}], attemptsRemaining, passPercent}`. Правильных индексов, объяснений и внутренних правил оценивания нет.

`AssignmentPage = {items: AssignmentView[], nextOffset: int|null}`. `AssignmentView` содержит `id`, `learningProgramId`, `employeeId`, `employeeName`, `title`, `description`, `learningObjectives`, `assignedAtUtc`, `completedAtUtc?`, `status=notStarted|inProgress|completed`, `progressPercent`, `diagnosticScorePercent?`, `lessons`, `recommendations`, `attempts`, `passPercent=70`, `maxAttempts=3`.

`lessons[] = {lessonId,title,status:notStarted|inProgress|passed,bestScorePercent,attemptsUsed}`. `recommendations[] = {lessonId,title,diagnosticPercent,priority,recommendationText}` в рекомендованном порядке. `attempts[]` содержит только завершённые тесты уроков: `{id,lessonId,attemptNumber,correctAnswersCount,totalQuestionsCount,scorePercent,isPassed,submittedAtUtc,answers:[{questionId,selectedOptionIndex,isCorrect,correctOptionIndex,explanation}]}`. Диагностические ответы и ключи в карточке не раскрываются.

Ошибки: 400 `invalid_request`/`invalid_answers`; 401/403 — сессия/роль/CSRF; 404 `not_found` — чужой, неопубликованный или отсутствующий ресурс; 409 `assignment_exists`, `diagnostic_completed`, `attempts_unavailable`, `idempotency_mismatch`, `course_unavailable`; 422 `diagnostic_required`. Данные организации и владельца берутся из сессии. [Правила расчёта](AI_LEARNING_COACH.md).

## Sales Simulator

Ресурс сессии обозначен как `S = …/me/assignments/{assignmentId}/simulation`. Только сотрудник-владелец назначения обращается к `S` и его вложенным ресурсам. Для симуляции нужен сданный итоговый тест.

- `Message = {id, sequence: number, speaker: "employee"|"customer", text: string, createdAt}`
- `Evaluation = {id, evaluatedAt, competencies: {criterionId, name: string, score, feedback: string}[]}`. Критерии идут в порядке программы.
- `Session = {id, assignmentId, brief: string, status: "active"|"closing"|"completed", startedAt, completedAt: timestamp|null, messages: Message[], latestOperation: SimulationOperation|null, evaluation: Evaluation|null}`
- `SimulationOperation = {id, sessionId, kind: "turn"|"evaluation", operation: AsyncState}`

Реплики возвращаются по порядку `sequence`. Сессия ограничена 10 ходами сотрудника и начинается опубликованной репликой клиента. Приём хода сохраняет реплику сотрудника, длина которой от 1 до 600 символов после обрезки пробельных символов. У клиента может быть только один ответ на ход. Завершение требует хотя бы одного обработанного хода и отсутствия необработанной реплики. При ошибке хода новые реплики блокируются до успешного повтора сохранённой операции. Ошибка оценки оставляет сессию в `closing`, повтор оценки использует тот же диалог.

| Метод и путь | Назначение и доступ | Запрос | Успех | Дополнительные ошибки |
|---|---|---|---|---|
| `POST S` | Начать сессию, сотрудник | `[K]`, без тела | `201 Session` и `Location: S`, `200 Session` для существующей сессии | `409 stage_locked`, `403 ai_disabled` для новой сессии |
| `GET S` | Открыть сессию, диалог и оценку, сотрудник | Без тела | `200 Session` | `404 not_found` (сессия ещё не создана) |
| `POST S/turns` | Отправить реплику, сотрудник | `[K]`, `{text: string}` | `202 SimulationOperation`, `Location` операции | `403 ai_disabled`, `409 operation_in_progress`, `409 retry_pending`, `409 turn_limit_reached`, `409 invalid_state`, `422 invalid_message`, `422 sensitive_data_detected` |
| `POST S/evaluation` | Завершить диалог и запустить оценку, сотрудник | `[K]`, без тела | `202 SimulationOperation`, `Location` операции | `403 ai_disabled`, `409 operation_in_progress`, `409 retry_pending`, `409 insufficient_dialogue`, `409 invalid_state` |
| `GET S/operations/{operationId}` | Получить состояние хода или оценки, сотрудник | Без тела | `200 SimulationOperation` | — |
| `POST S/operations/{operationId}/retry` | Повторить последнюю неудачную операцию хода или оценки, сотрудник | `[K]`, без тела | `202 SimulationOperation` с тем же id, `Location` операции | `403 ai_disabled`, `409 operation_in_progress`, `409 invalid_state` (включая `retryable: false`), `429 retry_not_ready` (до `retryAt`) |

После успеха операции UI перечитывает `S` для получения сообщения или оценки. Коды фоновых ошибок генерации и симуляции определены в [AI_INTEGRATION.md](AI_INTEGRATION.md).

## Reporting

`ReportRow = {assignment: Assignment, employee: Employee, diagnosticResult: Result|null, finalResult: Result|null, evaluation: Evaluation|null}`. Исторические назначения деактивированных сотрудников входят в отчёт, пока сохраняются данные пилота. Отчёт упорядочен по времени назначения и UUID.

| Метод и путь | Назначение и доступ | Запрос | Успех | Дополнительные ошибки |
|---|---|---|---|---|
| `GET …/reports/assignments` | Результаты обучения и компетенций, руководитель | Пагинация, `employeeId?: UUID`, `programId?: UUID`, фильтры применяются совместно | `200 Page<ReportRow>` | `400 invalid_request`, `400 invalid_cursor` |

## AI Integration

Модуль не предоставляет REST-операций для Frontend. Внешний провайдер вызывается через внутренний контракт, описанный в [AI_INTEGRATION.md](AI_INTEGRATION.md). Публичные команды запуска и опроса находятся в разделах Designer и Simulator. Перед интеграцией текстовые контракты переносятся в OpenAPI согласно [плану](IMPLEMENTATION_PLAN.md).

## Внутренние контракты модулей

Контракты ниже выполняются внутри процесса и поддерживают отмену. Вызов принимает проверенный `organizationId` из авторизованного контекста либо сохранённой фоновой задачи. DTO содержат значения и идентификаторы. Сущности EF Core и HTTP-детали GroqCloud остаются в модулях-владельцах.

- `AssignmentSummary = {assignmentId, programId, programTitle, employeeId, assignedAt, learningStage, lessonProgress, diagnosticResult: Result|null, finalResult: Result|null}`
- `SimulationSummary = {assignmentId, sessionId, status: Session.status, evaluation: Evaluation|null}`

| Владелец → потребитель | Операция и вход | Результат и семантика |
|---|---|---|
| Knowledge Base → Learning Designer | `ReadReadySourcesAsync(organizationId, documentIds, token)`, Designer выбирает 1–3 UUID | `ReadySource[]` в том же порядке, где `ReadySource = {documentId, fileName, extractedText}`. Для недоступного идентификатора возвращается `not_found`, для недоступного текста — `documents_not_ready`. Частичный набор не возвращается. |
| Learning Designer → Learning & Assessment | `PublishedCourseReader.ReadCourseAsync(organizationId, programId)` и `ReadAnswerKeyAsync(organizationId, programId)` | Первый вызов возвращает опубликованный курс с отсортированными уроками, вопросами и вариантами, без ключей. Второй возвращает `{questionId, correctOptionIndex, explanation}[]` только для серверного оценивания. Черновики и чужие UUID дают null для курса и пустой список для ключей. |
| Learning Designer → Sales Simulator (проект) | Чтение опубликованного сценария | Сценарий и критерии оценки будут определены на этапе тренажёра. |
| Learning & Assessment → Sales Simulator (проект этапа 5) | `ReadSimulationEligibility(organizationId, assignmentId, employeeId)` | `{assignmentId, programId, eligible: boolean}`, будущий допуск после завершения всех тестов уроков. Чужое назначение выглядит как `not_found`. |
| Learning & Assessment → Reporting (проект) | `ListAssignmentSummaries(organizationId, paging, employeeId?, programId?)` | `Page<AssignmentSummary>`. Для этапа 4 используются `LearningCoach.ListAsync/GetAsync` и `AssignmentView` выше. Будущий агрегат Reporting будет согласован отдельно. Модуль применяет фильтры, порядок и курсор к назначениям до подгрузки сводок. В представлении сотрудника выборка дополнительно ограничена его идентификатором. |
| Sales Simulator → Reporting и API | `GetSimulationSummaries(organizationId, assignmentIds)` | `SimulationSummary[]` для существующих сессий в указанном наборе. Общий этап `completed` формируется только при сохранённой оценке. Отсутствие сессии сохраняет этап Learning. |
| Identity & Organizations → Learning & Assessment | `OrganizationUsers.GetUsersAsync(organizationId, userIds, token)` | Назначение требует активного сотрудника. Пакетное чтение возвращает `{id, displayName, role, isActive}` по существующим учётным записям организации, включая деактивированных для исторического отчёта. |
| Learning Designer → AI Integration | `ILlmClient.CompleteAsync(request, token)` после проверки роли, источников и конфигурации организации | Структурированный ответ, признак завершённости и статистика использования токенов. Транспортные ошибки преобразуются в коды SkillRoute. |

Моки с теми же DTO и кодами используются для независимой разработки потребителей. Владельцы меняют внутренний контракт согласованно, по правилам [плана](IMPLEMENTATION_PLAN.md).
