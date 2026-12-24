> Архив прежней учебной MVP. Не является описанием действующего тренажёра.

# REST-контракты MVP

## Общий формат

Базовый путь — `/api`. В таблицах `…` означает этот префикс. Организацию определяет сервер по аутентифицированному пользователю. Пользователь принадлежит ровно одной организации. Identity & Organizations, Knowledge Base, Learning Designer Learning & Assessment, Sales Simulator и Reporting описывают реализованные операции. Остальные разделы фиксируют проект будущих модулей.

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

Реализация этапа 5 заменяет первоначальный проект асинхронной единственной сессии: сценариев может быть несколько, до трёх сессий на сценарий в назначении. Для старта достаточно сохранённой диагностики. Learning Coach не меняется. Все операции требуют сессии, POST/PUT — CSRF. Все запросы ИИ синхронные, очередей и 202 нет.

| Метод | Путь относительно `/api` | Доступ, вход и результат |
|---|---|---|
| POST | `/simulator/scenarios` | Manager: ScenarioInput → 201 ScenarioView |
| GET | `/simulator/scenarios` | Manager: `programId?`, `offset=0`, `limit=20` → Page<ScenarioView> |
| GET | `/simulator/scenarios/{id}` | Manager своей организации → ScenarioView |
| PUT | `/simulator/scenarios/{id}` | Manager: ScenarioInput с текущей version, только draft → ScenarioView |
| POST | `/simulator/scenarios/{id}/activate` | Manager: `{version}` → active ScenarioView |
| POST | `/simulator/scenarios/{id}/archive` | Manager: `{version}` → archived ScenarioView |
| GET | `/simulator/results` | Manager: `assignmentId?`, `employeeId?`, `programId?`, `offset`, `limit` → Page<SessionView> |
| GET | `/my-learning/{assignmentId}/simulator/scenarios` | Employee-владелец после диагностики → AvailableScenario[] |
| POST | `/simulator/sessions` | Employee: `{assignmentId,scenarioId,requestId:UUID}` → 201 SessionView, Location; повтор того же запроса возвращает ту же сессию |
| GET | `/simulator/sessions/{id}` | Employee-владелец или Manager своей организации → SessionView |
| POST | `/simulator/sessions/{id}/messages` | Employee-владелец: `{clientMessageId:UUID,text}` → 200 SessionView |
| POST | `/simulator/sessions/{id}/complete` | Employee-владелец: без тела → 200 SessionView с оценкой, либо ошибка при сохранённом закрытом диалоге |
| GET | `/simulator/sessions/{id}/evaluation` | Владелец/Manager организации → EvaluationView или null, если оценки ещё нет |
| POST | `/simulator/sessions/{id}/evaluation/retry` | Employee-владелец, только failed, с cooldown и лимитом → SessionView |
| GET | `/my-learning/{assignmentId}/simulator/sessions` | Employee-владелец: `offset`, `limit` → Page<SessionView> |

`ScenarioInput = {programId,title,description,employeeGoal,customerRole,situation,customerBehavior,objections:string[],openingMessage,version?}`. `ScenarioView` добавляет id, status=draft|active|archived, version. Лимиты полей описаны в [Simulator](AI_SALES_SIMULATOR.md#сценарии). `AvailableScenario = {id,title,description,employeeGoal,remainingSessions,activeSessionId:UUID|null}` не содержит скрытых условий.

`Page<T> = {items:T[],nextOffset:int|null}`, limit 1–100, offset≥0, сессии сортируются по дате убывания и UUID. `SessionView = {id,assignmentId,scenarioId,programId,employeeId,employeeName,title,employeeGoal,status:active|completed|abandoned,startedAtUtc,completedAtUtc,evaluationStatus:notStarted|completed|failed,evaluationError,retryAfterUtc,evaluationAttempts,remainingMessages,remainingSessions,maxMessageCharacters,remainingEvaluationAttempts,provider,messages,evaluation}`. Снимок сценария, системные инструкции и скрытые условия исключены.

`messages[] = {id,sequenceNumber,role:employee|customer,content,createdAtUtc}`. `evaluation = {modelName,provider,totalScore,scorePercent,createdAtUtc,result:{criteria:[{code,score,explanation,evidenceMessageNumbers:int[]}],strengths:string[],weaknesses:string[],recommendations:string[],summary}}|null`. Все пять кодов: NeedsDiscovery, ProductPresentation, ObjectionHandling, ArgumentAccuracy, Closing. Итоговый процент вычисляет Backend, каждый балл 0–5. Все evidenceMessageNumbers должны существовать.

Длина реплики сотрудника 1–1000 символов, максимум 8 реплик. Повтор clientMessageId с тем же текстом не добавляет сообщения, другой текст даёт 409. При ошибке модели весь новый ход откатывается. Complete закрывает диалог до вызова оценки; успешный повтор возвращает результат без нового оценивания. Оценка failed повторяется только через retry, по умолчанию максимум 3 зафиксированных попытки с задержкой не меньше 10 секунд и Retry-After провайдера.

Ошибки: 400 `invalid_request`, `invalid_scenario`, `invalid_message`; 401/403 сессия/роль/CSRF/`ai_disabled`; 404 чужой/отсутствующий ресурс, черновик программы или недоступный сценарий; 409 `scenario_state`, `concurrent_change`, `simulation_active`, `simulation_limit`, `simulation_message_limit`, `simulation_closed`, `simulation_conflict`, `idempotency_mismatch`, `insufficient_dialogue`, `evaluation_not_retryable`, `evaluation_limit`, `evaluation_retry_later`; 422 `diagnostic_required`, `simulation_context_limit`; 429 `simulation_busy` или `ai_rate_limited`; 502 `ai_invalid_response`, `invalid_evaluation`, `ai_provider_rejected`; 503/504 — ошибки провайдера. Общий формат Problem Details сохраняется. Повторные запросы остаются ограничены текущими правами.

## Reporting

Реализация этапа 6: только GET, read-only данные из существующих модулей, без ИИ-вызовов и собственной аналитической БД. Ошибки 400 invalid_request, 401 unauthenticated, 403 forbidden/password_change_required, 404 not_found; формат Problem Details общий. Чужие UUID ресурса и фильтров не раскрывают существование данных. Employee не допускается к `/reports`.

| Метод | Путь относительно `/api` | Доступ и результат |
|---|---|---|
| GET | `/reports/overview` | Manager → OrganizationReport |
| GET | `/reports/programs` | Manager → Page<ProgramReportRow> |
| GET | `/reports/programs/{id}` | Manager → ProgramReport с постраничными назначениями |
| GET | `/reports/employees` | Manager → Page<EmployeeReportRow> |
| GET | `/reports/employees/{id}` | Manager → EmployeeReport с постраничными назначениями |
| GET | `/reports/assignments/{id}` | Manager → AssignmentReport |
| GET | `/reports/sales-performance` | Manager → SalesReport |
| GET | `/reports/employees/{id}/sales-performance` | Manager → SalesReport выбранного сотрудника |
| GET | `/my-reports/overview` | Employee → EmployeeReport собственного сотрудника |
| GET | `/my-reports/assignments/{id}` | Employee-владелец → AssignmentReport |
| GET | `/my-reports/sales-performance` | Employee → собственный SalesReport |

Параметры обучения: `programId?`, `employeeId?`, `status=notStarted|inProgress|completed?`. Практика: programId/employeeId, scenarioId?, evaluationStatus=notStarted|completed|failed?, fromUtc?, toUtc?. Интервал [fromUtc,toUtc) фильтрует дату начала тренировки в UTC; его нельзя путать с датами назначения/оценки. Разные группы фильтров влияют только на соответствующие показатели. Для пути `/employees/{id}` employeeId задаётся ресурсом. Employee всегда ограничен своим UUID; запрос с чужим employeeId даёт 404.

Пагинация: offset=0, limit=20 (1–100), Page={items,nextOffset:int|null}. Агрегаты рассчитываются по всей отфильтрованной выборке, до пагинации. Каталоги показывают и сотрудников/опубликованные программы без назначений. Фильтр статуса не меняет размер справочника.

`LearningMetrics = {assignmentCount,notStartedCount,inProgressCount,completedCount,startedCount,averageProgress?,completionRate?,diagnosticCount,averageDiagnosticScore?,testedLessonCount,averageBestTestScore?}`. Nullable значения приходят как обязательные JSON-поля с null при отсутствии выборки. `OrganizationReport={employeeCount,publishedProgramCount,learning:LearningMetrics}`. ProgramReportRow={program:{id,title,description,lessons:[{id,title}]},metrics}. EmployeeReportRow={employee:{id,firstName,lastName,email,isActive,organizationName},metrics}.

ProgramReport добавляет lessons:[{lessonId,title,attemptedCount,passedCount,averageBestScore?,exhaustedCount}] и assignments:Page<AssignmentReportRow>. EmployeeReport добавляет assignments. AssignmentReportRow={assignment:{id,programId,employeeId,assignedAtUtc,completedAtUtc?,status,lessonCount,passedLessonsCount,progressPercent,diagnosticScorePercent?,diagnosticCompletedAtUtc?,averageBestTestScore?},programTitle,employeeName}.

AssignmentReport={employee,program,learning:{assignment,lessons:[{id,title,status,bestScorePercent?,attemptsUsed,passedAtUtc?}],diagnosticTopics:[{lessonId,title,scorePercent,priority}],attempts:[{lessonId,number,scorePercent,passed,submittedAtUtc}]},sales:SalesReport}. История попыток не содержит правильных вариантов или ключей.

SalesReport={metrics:{sessionCount,completedCount,evaluatedCount,failedCount,averageScore?,bestScore?,latest?,criteria:[{code,averageScore,sampleCount}]},criteria:[{code,name,averageScore?,sampleCount,needsPractice?}],weakSkillThreshold,history:Page<ReportSimulationRow>,scenarios:[{id,title}]}. Latest={sessionId,assignmentId,programId,employeeId,scenarioId,startedAtUtc,scorePercent,provider,result:EvaluationResult Simulator}. Рекомендации взяты из этой единственной оценки. ReportSimulationRow={id,assignmentId,programId,employeeId,scenarioId,scenarioTitle,programTitle,employeeName,startedAtUtc,completedAtUtc?,status,evaluationStatus,messageCount,scorePercent?}. Сообщения, скрытые условия и системные промпты исключены. Только завершённые успешно оценённые тренировки участвуют в средних и графике.

[Формулы, выборки, округление, фильтры и ограничения](REPORTING.md).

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
| Learning Designer → Sales Simulator | `PublishedCourseReader.ReadCourseAsync(organizationId, programId, token)` | Опубликованные название, описание, цели и уроки без ключей тестов; сценарии и пять критериев принадлежат Simulator. |
| Learning & Assessment → Sales Simulator | `LearningAssignmentReader.ReadAsync(organizationId, assignmentId, employeeId, token)` | `{id,programId,employeeId,diagnosticCompleted}` или null. Simulator требует диагностику, завершение всех уроков не нужно. |
| Learning & Assessment → Reporting (проект) | `ListAssignmentSummaries(organizationId, paging, employeeId?, programId?)` | `Page<AssignmentSummary>`. Для этапа 4 используются `LearningCoach.ListAsync/GetAsync` и `AssignmentView` выше. Будущий агрегат Reporting будет согласован отдельно. Модуль применяет фильтры, порядок и курсор к назначениям до подгрузки сводок. В представлении сотрудника выборка дополнительно ограничена его идентификатором. |
| Sales Simulator → Reporting и API | `SimulationResultsReader.ReadAsync(actor, assignmentId?, employeeId?, programId?, offset, limit, token)` | `SimulationPage<SessionView>`; организация и роль actor обязательны, Employee ограничен своим UUID. Результат Simulator не меняет завершение Learning. |
| Identity & Organizations → Learning & Assessment | `OrganizationUsers.GetUsersAsync(organizationId, userIds, token)` | Назначение требует активного сотрудника. Пакетное чтение возвращает `{id, displayName, role, isActive}` по существующим учётным записям организации, включая деактивированных для исторического отчёта. |
| Learning Designer → AI Integration | `ILlmClient.CompleteAsync(request, token)` после проверки роли, источников и конфигурации организации | Структурированный ответ, признак завершённости и статистика использования токенов. Транспортные ошибки преобразуются в коды SkillRoute. |

Моки с теми же DTO и кодами используются для независимой разработки потребителей. Владельцы меняют внутренний контракт согласованно, по правилам [плана](IMPLEMENTATION_PLAN.md).

Контракты компактного чтения этапа 6: EmployeeReportReader (Identity), PublishedReportReader (Designer), LearningReportReader (Learning), SimulationReportReader (Simulator). Reporting получает только DTO и групповые статистики с обязательным ограничением организации/владельца. Исходные подробные контракты предыдущих этапов не заменяются. [Состав и семантика](REPORTING.md#источники-и-архитектура).
