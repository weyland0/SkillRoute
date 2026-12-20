# REST-контракты MVP

## Общий формат

Базовый путь — `/api`. В таблицах `…` означает этот префикс. Организацию определяет сервер по аутентифицированному пользователю. Пользователь принадлежит ровно одной организации. Identity & Organizations и Knowledge Base описывают реализованные операции. Остальные разделы фиксируют проект будущих модулей.

- В запросах и ответах используется JSON с именами полей в camelCase, идентификаторами UUID в строках и датами ISO 8601 в UTC. Исключения по формату указаны у операций. Поля в описаниях обязательны. `T|null` означает обязательное поле с допустимым null. Маркер `?` означает необязательное входное поле.
- Проектируемые списки учебных модулей используют `?limit=20&cursor=…`. Значение `limit` от 1 до 100, первый запрос не передаёт `cursor`. Ответ `Page<T> = {items: T[], nextCursor: string|null}`. Курсор непрозрачен, связан с организацией, пользователем, операцией, сортировкой и фильтрами. Некорректный курсор возвращает `400 invalid_cursor`. Сортировка по дате убывания, затем по UUID убывания, если не оговорено иное. Список сотрудников этапа 1 использует отдельно описанные `offset` и `limit`.
- Сессия передаётся cookie. Каждый изменяющий запрос требует заголовок `X-CSRF-Token` и соответствующий cookie. Токен выдаёт `GET /api/auth/csrf-token` для текущей сессии, в том числе до входа. Ответы API имеют `Cache-Control: no-store`.
- Для операций, отмеченных `[K]`, обязателен UUID в `Idempotency-Key`. Область ключа — организация, пользователь, HTTP-операция с параметрами пути и ключ. В течение 24 часов идентичный запрос возвращает исходный код успеха и актуальное представление того же ресурса. Другой запрос с тем же ключом возвращает `409 idempotency_mismatch`. Одновременный повтор возвращает тот же результат либо `409 request_in_progress`, допускающий повтор с тем же ключом. Для загрузки отпечаток включает нормализованное имя и байты файла, для условных команд — также исходный `If-Match`. Перед возвратом результата снова проверяются доступ и владелец, затем ключ проверяется до повторной проверки предусловий команды.
- Ответ об ошибке — `application/problem+json`: `{type: string, title: string, status: number, code: string, traceId: string, errors?: Record<string, string[]>}`. Поля в `errors` используют точечный путь. Для `429` указывается `Retry-After` в секундах.
- Общие ошибки — `401 unauthenticated` (нет действующей сессии), `403 forbidden` (роль не подходит), `403 password_change_required` (требуется смена временного пароля), `404 not_found` (ресурс отсутствует или принадлежит другой организации), `400 invalid_request` (неверный формат тела или фильтра). Операции записи также могут вернуть `403 csrf_invalid`. Для `[K]` применяются общие ошибки ключа. Неожиданный сбой возвращает `500 internal_error`. Таблицы содержат дополнительные ошибки каждой операции.
- `202` содержит `Location` ресурса для опроса. Опрос выполняется примерно раз в 2 секунды, пока операция активна. Состояние фоновой ошибки передаётся в успешном ответе ресурса со статусом `failed`. UI останавливает опрос и показывает доступное действие.

В описаниях `id` и поля с окончанием `Id` — UUID, `*At` — время UTC, `score` и `lessonProgress` — целые 0–100. Для объектов ниже указан полный состав публичных полей.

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
| `POST …/programs` | Создать пустой черновик, руководитель | `[K]`, `{title: string, sourceDocumentIds?: UUID[]}`, 0–5 различных готовых источников в порядке приоритета, по умолчанию пустой список | `201 Program`, `Location` программы | `404 not_found` (источник вне доступа), `409 documents_not_ready`, `422 invalid_program` |
| `GET …/programs` | Список программ, руководитель | Пагинация, `status?: ProgramSummary.status` | `200 Page<ProgramSummary>` | `400 invalid_request`, `400 invalid_cursor` |
| `GET …/programs/{programId}` | Карточка и материалы для проверки, руководитель | Без тела | `200 Program` | — |
| `PUT …/programs/{programId}/sources` | Изменить источники пустого черновика, руководитель | `If-Match`, `{sourceDocumentIds: UUID[]}`, 0–5 различных готовых источников в порядке приоритета | `200 Program`, новый ETag при изменении | `404 not_found` (источник вне доступа), `428 precondition_required`, `412 revision_mismatch`, `409 documents_not_ready`, `409 invalid_state` (содержание уже есть либо генерация активна), `422 invalid_program` |
| `POST …/programs/{programId}/generations` | Запустить генерацию или создать новую операцию после отказа, руководитель | `[K]`, без тела | `202 Generation`, `Location` операции | `403 ai_disabled`, `409 sources_required`, `409 generation_in_progress`, `409 invalid_state` (содержание уже существует или программа опубликована) |
| `GET …/programs/{programId}/generations` | Найти текущие и предыдущие операции после перезагрузки страницы, руководитель | Пагинация | `200 Page<Generation>` | `400 invalid_cursor` |
| `GET …/programs/{programId}/generations/{generationId}` | Опрос операции, руководитель | Без тела | `200 Generation` | — |
| `PUT …/programs/{programId}` | Сохранить отредактированную программу, руководитель | `If-Match`, `{title: string, content: Content}` | `200 Program`, новый ETag | `428 precondition_required`, `412 revision_mismatch`, `409 invalid_state`, `422 invalid_content` |
| `POST …/programs/{programId}/publish` | Опубликовать проверенную ревизию, руководитель | `[K]`, `If-Match`, `{reviewConfirmed: true}` | `200 Program`, новый ETag | `428 precondition_required`, `412 revision_mismatch`, `409 invalid_state`, `422 review_required`, `422 invalid_content` (включая недопустимый контекст симуляции) |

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
| `POST …/assignments` | Назначить опубликованную программу, руководитель | `[K]`, `{programId, employeeId}` | `201 Assignment` при создании, `200 Assignment` для существующей пары | `404 not_found` (нет программы или пользователя), `409 program_not_published`, `409 employee_ineligible` |
| `GET …/me/assignments` | Мои назначения, сотрудник | Пагинация | `200 Page<Assignment>` | `400 invalid_cursor` |
| `GET …/me/assignments/{assignmentId}` | Этап, маршрут и результаты, сотрудник | Без тела | `200 AssignmentDetail` | — |
| `GET …/me/assignments/{assignmentId}/assessments/{kind}` | Получить тест, сотрудник | `kind` = `diagnostic` или `final`, без тела | `200 AssessmentView` | `409 stage_locked` (итоговый тест до всех уроков) |
| `POST …/me/assignments/{assignmentId}/assessments/{kind}/attempts` | Сдать тест, сотрудник | `[K]`, `{answers: {questionId, optionId}[]}`, один ответ на каждый вопрос | `201 Result` | `409 stage_locked`, `409 assessment_already_submitted`, `422 invalid_answers` |
| `GET …/me/assignments/{assignmentId}/lessons/{lessonId}` | Открыть урок, сотрудник | Без тела | `200 Lesson` | `409 stage_locked` (диагностика ещё не сдана) |
| `PUT …/me/assignments/{assignmentId}/lessons/{lessonId}/completion` | Отметить урок пройденным, сотрудник | Без тела | `200 Lesson` с `completed: true`, в том числе при повторе | `409 stage_locked` |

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
| Knowledge Base → Learning Designer | `ReadReadySources(organizationId, documentIds)`, 1–5 UUID в порядке выбора | `ReadySource[]` в том же порядке, где `ReadySource = {documentId, fileName, extractedText}`. Для недоступного идентификатора возвращается `not_found`, для источника в ином состоянии — `documents_not_ready`. Частичный набор не возвращается. При привязке можно проверять те же предусловия по метаданным без чтения текста. |
| Learning Designer → Learning & Assessment | `ReadPublishedProgram(organizationId, programId)` | `{id, title, publishedAt, topics, diagnostic, final}` с проверенным содержанием в формах `Content`. Результат неизменяем, ключи тестов доступны только Backend. Для черновика — `program_not_published`, для чужого или отсутствующего UUID — `not_found`. |
| Learning Designer → Sales Simulator | `ReadPublishedScenario(organizationId, programId)` | `ScenarioDraft` из опубликованной программы, включая стабильные идентификаторы критериев. Те же ошибки доступности. |
| Learning & Assessment → Sales Simulator | `ReadSimulationEligibility(organizationId, assignmentId, employeeId)` | `{assignmentId, programId, eligible: boolean}`, допуск после итогового теста. Чужое назначение выглядит как `not_found`. |
| Learning & Assessment → Reporting и API | `ListAssignmentSummaries(organizationId, paging, employeeId?, programId?)` | `Page<AssignmentSummary>`. `learningStage` — `diagnostic`, `lessons`, `final_assessment` или `simulator`, без составного статуса `completed`. Модуль применяет фильтры, порядок и курсор к назначениям до подгрузки сводок. В представлении сотрудника выборка дополнительно ограничена его идентификатором. |
| Sales Simulator → Reporting и API | `GetSimulationSummaries(organizationId, assignmentIds)` | `SimulationSummary[]` для существующих сессий в указанном наборе. Общий этап `completed` формируется только при сохранённой оценке. Отсутствие сессии сохраняет этап Learning. |
| Identity & Organizations → Learning & Assessment и Reporting | `GetEmployee(organizationId, userId)`, `GetUsers(organizationId, userIds)` | Назначение требует активного сотрудника. Пакетное чтение возвращает `{id, displayName, role, isActive}` по существующим учётным записям организации, включая деактивированных для исторического отчёта. |
| Identity & Organizations → AI Integration | `CheckAiAccess(organizationId, initiatedBy, requiredRole)` | Решение об активности пользователя, его роли и политике организации. Отказ нормализуется в `ai_policy_denied` для уже принятой фоновой операции. |

Моки с теми же DTO и кодами используются для независимой разработки потребителей. Владельцы меняют внутренний контракт согласованно, по правилам [плана](IMPLEMENTATION_PLAN.md).
