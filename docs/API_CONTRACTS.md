# REST-контракты MVP

## Общий формат

Базовый путь — `/api/v1`. В таблицах `{org}` означает UUID организации. Все пути с `{org}` начинаются с `/api/v1/organizations/{org}`. Пути без организации, например `/auth/csrf`, добавляются непосредственно к `/api/v1`.

- В запросах и ответах используется JSON с именами полей в camelCase, идентификаторами UUID в строках и датами ISO 8601 в UTC. Исключения по формату указаны у операций. Поля в описаниях обязательны. `T|null` означает обязательное поле с допустимым null. Маркер `?` означает необязательное входное поле.
- Списки используют `?limit=20&cursor=…`. Значение `limit` от 1 до 100, первый запрос не передаёт `cursor`. Ответ `Page<T> = {items: T[], nextCursor: string|null}`. Курсор непрозрачен, связан с организацией, пользователем, операцией, сортировкой и фильтрами. Некорректный курсор возвращает `400 invalid_cursor`. Сортировка по дате убывания, затем по UUID убывания, если не оговорено иное.
- Сессия передаётся cookie. Каждый `POST` и `PUT` требует заголовок `X-CSRF-Token` и соответствующий cookie. После входа и выхода клиент получает новый токен через `GET /auth/csrf`. Ответы с сессионными и пользовательскими данными имеют `Cache-Control: no-store`.
- Для операций, отмеченных `[K]`, обязателен UUID в `Idempotency-Key`. Область ключа — организация, пользователь, HTTP-операция с параметрами пути и ключ. В течение 24 часов идентичный запрос возвращает исходный код успеха и актуальное представление того же ресурса. Другой запрос с тем же ключом возвращает `409 idempotency_mismatch`. Одновременный повтор возвращает тот же результат либо `409 request_in_progress`, допускающий повтор с тем же ключом. Для загрузки отпечаток включает нормализованное имя и байты файла, для условных команд — также исходный `If-Match`. Перед возвратом результата снова проверяются доступ и владелец, затем ключ проверяется до повторной проверки предусловий команды.
- Ответ об ошибке — `application/problem+json`: `{type: string, title: string, status: number, code: string, traceId: string, errors?: Record<string, string[]>}`. Поля в `errors` используют точечный путь. Для `429` указывается `Retry-After` в секундах.
- Общие ошибки для операций с организацией — `401 unauthenticated`, `403 forbidden` (членство есть, роль не подходит), `404 not_found` (нет доступного ресурса или активного членства), `400 invalid_request` (неверный формат тела, идентификатора, заголовка или фильтра). Операции записи также могут вернуть `403 csrf_invalid`. Для `[K]` применяются общие ошибки ключа. Неожиданный сбой возвращает `500 internal_error`. Таблицы содержат дополнительные ошибки каждой операции.
- `202` содержит `Location` ресурса для опроса. Опрос выполняется примерно раз в 2 секунды, пока операция активна. Состояние фоновой ошибки передаётся в успешном ответе ресурса со статусом `failed`. UI останавливает опрос и показывает доступное действие.

В описаниях `id` и поля с окончанием `Id` — UUID, `*At` — время UTC, `score` и `lessonProgress` — целые 0–100. Для объектов ниже указан полный состав публичных полей.

## Identity & Organizations

- `User = {id, email: string, displayName: string}`
- `Membership = {organizationId, organizationName: string, role: "manager"|"employee"}`
- `Me = {user: User, memberships: Membership[]}`
- `Employee = {id, displayName: string}`. `id` — идентификатор пользователя. Список для назначения содержит активных сотрудников, сортировка по имени и затем UUID по возрастанию.

| Метод и путь | Назначение и доступ | Запрос | Успех | Дополнительные ошибки |
|---|---|---|---|---|
| `GET /auth/csrf` | Получить токен, доступно до и после входа | Без тела | `200 {csrfToken: string}`, устанавливает CSRF-cookie при необходимости | — |
| `POST /auth/login` | Вход, доступно до входа | `{email: string, password: string}` | `200 Me` и cookie сессии | `400 invalid_request`, `401 invalid_credentials`, `403 csrf_invalid`, `429 too_many_attempts` |
| `POST /auth/logout` | Выход, любой аутентифицированный пользователь | Без тела | `204`, сессионный cookie очищен | `401 unauthenticated`, `403 csrf_invalid` |
| `GET /auth/me` | Сведения о текущем пользователе, любая сессия | Без тела | `200 Me`, только активные членства | `401 unauthenticated` |
| `GET …/{org}/employees` | Список для назначения, руководитель | Пагинация | `200 Page<Employee>` | `400 invalid_cursor` |

## Knowledge Base

`Document = {id, fileName: string, mediaType: string, sizeBytes: number, status: "queued"|"processing"|"ready"|"failed", errorCode: string|null, createdAt, processedAt: timestamp|null}`.

| Метод и путь | Назначение и доступ | Запрос | Успех | Дополнительные ошибки |
|---|---|---|---|---|
| `POST …/{org}/documents` | Загрузить источник, руководитель | `[K]`, `multipart/form-data`, одно поле `file`, файл до 10 МиБ | `202 Document`, `Location` карточки документа | `413 file_too_large`, `415 unsupported_file_type` |
| `GET …/{org}/documents` | Показать загруженные документы, руководитель | Пагинация, `status?: Document.status` | `200 Page<Document>` | `400 invalid_request`, `400 invalid_cursor` |
| `GET …/{org}/documents/{documentId}` | Состояние обработки, руководитель | Без тела | `200 Document` | — |
| `GET …/{org}/documents/{documentId}/text` | Сверить учебный материал с готовым источником, руководитель | Без тела | `200 {documentId, text: string}` | `409 document_not_ready` |

Поддерживаются `application/pdf` и `application/vnd.openxmlformats-officedocument.wordprocessingml.document`. После приёма файл может перейти в `failed` с кодом `invalid_document`, `no_extractable_text`, `document_limits_exceeded` или `processing_failed`. Для новой загрузки после отказа нужен новый ключ.

## Learning Designer

- `ProgramSummary = {id, title: string, status: "draft"|"published", createdAt, updatedAt, publishedAt: timestamp|null}`
- `Program = {program: ProgramSummary, revision: number, sourceDocumentIds: UUID[], content: Content|null, review: {reviewedById, reviewedAt}|null}`
- `Content = {topics: Topic[], diagnostic: AssessmentDraft, final: AssessmentDraft, scenario: ScenarioDraft}`
- `Topic = {id, title: string, lessons: LessonDraft[]}`, `LessonDraft = {id, title: string, body: string, sourceDocumentIds: UUID[]}`
- `AssessmentDraft = {id, questions: QuestionDraft[]}`, `QuestionDraft = {id, topicId, prompt: string, options: {id, text: string}[], correctOptionId}`
- `ScenarioDraft = {id, brief: string, customerProfile: string, openingMessage: string, criteria: {id, name: string, rubric: string}[]}`
- `AsyncState = {status: "queued"|"running"|"succeeded"|"failed", errorCode: string|null, retryable: boolean, retryAt: timestamp|null, createdAt, updatedAt}`. `retryable` имеет смысл для `failed` и равен false в остальных состояниях. `retryAt` содержит ближайшее известное время повтора для неудачной операции с ограничением по времени. В остальных случаях поле равно null.
- `Generation = {id, programId, operation: AsyncState}`. При успехе черновик загружается по адресу программы.

Порядок вложенных объектов задаёт порядок их массивов. В `Content` допускаются 1–8 тем,
1–3 урока в каждой теме, 1–16 вопросов в каждом тесте, 2–5 вариантов в вопросе и 1–5 критериев симуляции. Каждый тест покрывает каждую тему. У каждого урока есть хотя бы один уникальный источник из `sourceDocumentIds` программы. Названия ограничены 160 символами, вопрос, вариант, бриф, профиль клиента, первая реплика и рубрика — 1 000 символами на поле, текст урока — 4 000 символами. Текстовые поля непустые, содержимое урока — простой текст. UUID сохраняются при редактировании существующего элемента. Для новых элементов клиент генерирует UUID, сервер проверяет уникальность и недопустимость переноса чужих идентификаторов.

Ответ `Program` сопровождается `ETag: "n"`, где n равно `revision`. Для команд ниже с `If-Match` принимается один такой ETag. Изменение источников, правки материалов, успешная генерация и публикация увеличивают ревизию. Источники можно менять, пока содержание отсутствует и нет активной генерации. После отказа генерации набор источников снова доступен для редактирования. Редактирование материалов и публикация доступны после успешной генерации.

| Метод и путь | Назначение и доступ | Запрос | Успех | Дополнительные ошибки |
|---|---|---|---|---|
| `POST …/{org}/programs` | Создать пустой черновик, руководитель | `[K]`, `{title: string, sourceDocumentIds?: UUID[]}`, 0–5 различных готовых источников в порядке приоритета, по умолчанию пустой список | `201 Program`, `Location` программы | `404 not_found` (источник вне доступа), `409 documents_not_ready`, `422 invalid_program` |
| `GET …/{org}/programs` | Список программ, руководитель | Пагинация, `status?: ProgramSummary.status` | `200 Page<ProgramSummary>` | `400 invalid_request`, `400 invalid_cursor` |
| `GET …/{org}/programs/{programId}` | Карточка и материалы для проверки, руководитель | Без тела | `200 Program` | — |
| `PUT …/{org}/programs/{programId}/sources` | Изменить источники пустого черновика, руководитель | `If-Match`, `{sourceDocumentIds: UUID[]}`, 0–5 различных готовых источников в порядке приоритета | `200 Program`, новый ETag при изменении | `404 not_found` (источник вне доступа), `428 precondition_required`, `412 revision_mismatch`, `409 documents_not_ready`, `409 invalid_state` (содержание уже есть либо генерация активна), `422 invalid_program` |
| `POST …/{org}/programs/{programId}/generations` | Запустить генерацию или создать новую операцию после отказа, руководитель | `[K]`, без тела | `202 Generation`, `Location` операции | `403 ai_disabled`, `409 sources_required`, `409 generation_in_progress`, `409 invalid_state` (содержание уже существует или программа опубликована) |
| `GET …/{org}/programs/{programId}/generations` | Найти текущие и предыдущие операции после перезагрузки страницы, руководитель | Пагинация | `200 Page<Generation>` | `400 invalid_cursor` |
| `GET …/{org}/programs/{programId}/generations/{generationId}` | Опрос операции, руководитель | Без тела | `200 Generation` | — |
| `PUT …/{org}/programs/{programId}` | Сохранить отредактированную программу, руководитель | `If-Match`, `{title: string, content: Content}` | `200 Program`, новый ETag | `428 precondition_required`, `412 revision_mismatch`, `409 invalid_state`, `422 invalid_content` |
| `POST …/{org}/programs/{programId}/publish` | Опубликовать проверенную ревизию, руководитель | `[K]`, `If-Match`, `{reviewConfirmed: true}` | `200 Program`, новый ETag | `428 precondition_required`, `412 revision_mismatch`, `409 invalid_state`, `422 review_required`, `422 invalid_content` (включая недопустимый контекст симуляции) |

В случае потерянного ответа на `PUT` клиент перечитывает карточку. Если версия изменилась, UI даёт руководителю сверить сохранённые материалы до повторной правки.

## Learning & Assessment

- `Stage = "diagnostic"|"lessons"|"final_assessment"|"simulator"|"completed"`. Выбирается первый незавершённый этап по фактам сдачи диагностики, завершения всех уроков, сдачи итогового теста и сохранения оценки симуляции.
- `Assignment = {id, programId, programTitle: string, employeeId, assignedAt, stage: Stage, lessonProgress: number}`
- `AssignmentDetail = {assignment: Assignment, route: RouteTopic[], diagnosticResult: Result|null, finalResult: Result|null, simulationSessionId: UUID|null}`
- `RouteTopic = {id, title: string, priority: boolean, lessons: {id, title: string, completed: boolean}[]}`. Маршрут до диагностики — пустой массив. После неё `priority` соответствует баллу темы ниже 60.
- `AssessmentView = {id, kind: "diagnostic"|"final", questions: {id, topicId, prompt: string, options: {id, text: string}[]}[]}`
- `Result = {attemptId, kind: "diagnostic"|"final", score, topicScores: {topicId, score}[], submittedAt}`. Темы идут в порядке программы.
- `Lesson = {id, topicId, title: string, body: string, completed: boolean}`

Для маршрутов сотрудника проверяется владение назначением. Ключей тестов, сырых оценок провайдера и внутренних инструкций симулятора в ответах сотрудника нет. Ранее открытые уроки и результаты остаются доступны после прохождения этапа.

| Метод и путь | Назначение и доступ | Запрос | Успех | Дополнительные ошибки |
|---|---|---|---|---|
| `POST …/{org}/assignments` | Назначить опубликованную программу, руководитель | `[K]`, `{programId, employeeId}` | `201 Assignment` при создании, `200 Assignment` для существующей пары | `404 not_found` (нет программы или членства), `409 program_not_published`, `409 employee_ineligible` |
| `GET …/{org}/me/assignments` | Мои назначения, сотрудник | Пагинация | `200 Page<Assignment>` | `400 invalid_cursor` |
| `GET …/{org}/me/assignments/{assignmentId}` | Этап, маршрут и результаты, сотрудник | Без тела | `200 AssignmentDetail` | — |
| `GET …/{org}/me/assignments/{assignmentId}/assessments/{kind}` | Получить тест, сотрудник | `kind` = `diagnostic` или `final`, без тела | `200 AssessmentView` | `409 stage_locked` (итоговый тест до всех уроков) |
| `POST …/{org}/me/assignments/{assignmentId}/assessments/{kind}/attempts` | Сдать тест, сотрудник | `[K]`, `{answers: {questionId, optionId}[]}`, один ответ на каждый вопрос | `201 Result` | `409 stage_locked`, `409 assessment_already_submitted`, `422 invalid_answers` |
| `GET …/{org}/me/assignments/{assignmentId}/lessons/{lessonId}` | Открыть урок, сотрудник | Без тела | `200 Lesson` | `409 stage_locked` (диагностика ещё не сдана) |
| `PUT …/{org}/me/assignments/{assignmentId}/lessons/{lessonId}/completion` | Отметить урок пройденным, сотрудник | Без тела | `200 Lesson` с `completed: true`, в том числе при повторе | `409 stage_locked` |

## Sales Simulator

Ресурс сессии обозначен как `S = …/{org}/me/assignments/{assignmentId}/simulation`. Только сотрудник-владелец назначения обращается к `S` и его вложенным ресурсам. Для симуляции нужен сданный итоговый тест.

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
| `GET …/{org}/reports/assignments` | Результаты обучения и компетенций, руководитель | Пагинация, `employeeId?: UUID`, `programId?: UUID`, фильтры применяются совместно | `200 Page<ReportRow>` | `400 invalid_request`, `400 invalid_cursor` |

## AI Integration

Модуль не предоставляет REST-операций для Frontend. Внешний провайдер вызывается через внутренний контракт, описанный в [AI_INTEGRATION.md](AI_INTEGRATION.md). Публичные команды запуска и опроса находятся в разделах Designer и Simulator. Перед интеграцией текстовые контракты переносятся в OpenAPI согласно [плану](IMPLEMENTATION_PLAN.md).

## Внутренние контракты модулей

Контракты ниже выполняются внутри процесса и поддерживают отмену. Вызов принимает проверенный `organizationId` из авторизованного контекста либо сохранённой фоновой задачи. DTO содержат значения и идентификаторы. Сущности EF Core и HTTP-детали GroqCloud остаются в модулях-владельцах.

- `AssignmentSummary = {assignmentId, programId, programTitle, employeeId, assignedAt, learningStage, lessonProgress, diagnosticResult: Result|null, finalResult: Result|null}`
- `SimulationSummary = {assignmentId, sessionId, status: Session.status, evaluation: Evaluation|null}`

| Владелец → потребитель | Операция и вход | Результат и семантика |
|---|---|---|
| Knowledge Base → Learning Designer | `ReadReadySources(organizationId, documentIds)`, 1–5 UUID в порядке выбора | `ReadySource[]` в том же порядке, где `ReadySource = {documentId, fileName, extractedText}`. Для недоступного идентификатора возвращается `not_found`, для источника в ином состоянии — `documents_not_ready`. Частичный набор не возвращается. При привязке можно проверять те же предусловия по метаданным без чтения текста. |
| Learning Designer → Learning & Assessment | `ReadPublishedProgram(organizationId, programId)` | `{id, title, publishedAt, topics, diagnostic, final}` с проверенным содержанием в формах `Content`. Результат неизменяем, ключи тестов доступны только Backend. Для черновика — `program_not_published`, для чужого или отсутствующего UUID — `not_found`. |
| Learning Designer → Sales Simulator | `ReadPublishedScenario(organizationId, programId)` | `ScenarioDraft` из опубликованной программы, включая стабильные идентификаторы критериев. Те же ошибки доступности. |
| Learning & Assessment → Sales Simulator | `ReadSimulationEligibility(organizationId, assignmentId, employeeId)` | `{assignmentId, programId, eligible: boolean}`, допуск после итогового теста. Чужое назначение выглядит как `not_found`. |
| Learning & Assessment → Reporting и API | `ListAssignmentSummaries(organizationId, paging, employeeId?, programId?)` | `Page<AssignmentSummary>`. `learningStage` — `diagnostic`, `lessons`, `final_assessment` или `simulator`, без составного статуса `completed`. Модуль применяет фильтры, порядок и курсор к назначениям до подгрузки сводок. В представлении сотрудника выборка дополнительно ограничена его идентификатором. |
| Sales Simulator → Reporting и API | `GetSimulationSummaries(organizationId, assignmentIds)` | `SimulationSummary[]` для существующих сессий в указанном наборе. Общий этап `completed` формируется только при сохранённой оценке. Отсутствие сессии сохраняет этап Learning. |
| Identity & Organizations → Learning & Assessment и Reporting | `GetEmployee(organizationId, userId)`, `GetMembers(organizationId, userIds)` | Назначение требует активного сотрудника. Пакетное чтение возвращает `{id, displayName, role, isActive}` по существующим членствам, включая деактивированных для исторического отчёта. |
| Identity & Organizations → AI Integration | `CheckAiAccess(organizationId, initiatedBy, requiredRole)` | Решение об активном членстве, роли и политике организации. Отказ нормализуется в `ai_policy_denied` для уже принятой фоновой операции. |

Моки с теми же DTO и кодами используются для независимой разработки потребителей. Владельцы меняют внутренний контракт согласованно, по правилам [плана](IMPLEMENTATION_PLAN.md).
