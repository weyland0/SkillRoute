# Данные и безопасная миграция

PostgreSQL 17, EF Core 10, отдельные контексты/истории миграций модулей. Identity → Knowledge → исторический Designer → исторический Learning → Simulator. Применённые миграции не изменены; их файлы Designer/Learning перенесены в Infrastructure/LegacyLearning с прежними namespace и именами. Legacy контексты доступны для `dotnet ef`, прикладных сервисов у них нет.

Актуальная модель Simulator:

- scenarios: OrganizationId, nullable legacy ProgramId, CreatedByUserId, Title/Description/EmployeeGoal, CustomerRole/CustomerBehavior (характер)/CustomerNeeds, Situation, Objections[], OpeningMessage, Status/Version, CreatedAtUtc/UpdatedAtUtc.
- scenario_documents: PK ScenarioId+DocumentId, OrganizationId, SortOrder; FK на сценарий с tenant key. Документы читаются только через Knowledge Base. FK на физический документ намеренно отсутствует: удаление источника не удаляет сценарий/историю; save/activate/start повторно проверяют источник и возвращают 404/409.
- sessions: OrganizationId/EmployeeId/ScenarioId, request ID, статусы/даты, ScenarioSnapshot, CourseContext (историческое имя колонки, теперь хранит документный snapshot), evaluation status/retry; ProgramId/AssignmentId оставлены nullable для истории и не участвуют в новых операциях.
- messages: session/sequence/role/content/client ID/date, уникальность последовательности и client ID.
- evaluations: один результат на сессию, пять критериев в JSON, модель/провайдер/сумма/процент/дата. Ограничения score/percent сохранены.

## Миграция IndependentNegotiationSimulator

Новая миграция `20261224195349_IndependentNegotiationSimulator` снимает только старые FK на программы/назначения, делает legacy ссылки nullable, добавляет поля и связь с документами. Существующие ID не обнуляются. Автор/дата/потребности и выбранные документы старых сценариев переносятся из программы/ситуации/готовых источников той же организации. Уже сохранённые снимки сессий, сообщения, даты и оценки не изменяются. Старые снимки JSON читаются совместимо, их лишние course-поля не отправляются в API.

Up не содержит DROP TABLE, DROP COLUMN, DELETE или TRUNCATE. Замена индексов/снятие FK не удаляют строки. Down намеренно запрещён: независимые новые сессии нельзя без потерь вернуть к обязательному AssignmentId. Откат — только отдельный план с согласованным backup.

Перед применением на любой существующей БД: остановить запись, `pg_dump -Fc`, сохранить ID/count/checksum сессий/сообщений/оценок, проверить SQL `dotnet ef migrations script ... --context SimulatorDbContext`, выполнить `database update`, сверить старые строки, открыть исторические сессии, затем возобновить запись. Startup автоматически миграции не запускает.

В локальном тесте сохранены 268 сессий/790 сообщений/149 оценок: checksum до/после совпали. Backup и контрольные суммы вне Git: `/private/tmp/skillroute-before-restructure/`. Полная цепочка также проверяется на отдельной пустой БД `skillroute_restructure_empty` без удаления прежней БД.

## Отложенная очистка — только с отдельным разрешением

Сохранены `designer.programs`, `designer.lessons`, `designer.questions`, `designer.program_sources`, `learning.assignments`, `learning.attempts`, их migration-history таблицы и legacy ID колонок Simulator. Они содержат ранее созданные данные.

Для окончательной очистки понадобятся отдельный backup/restore test, выгрузка/согласование учебных данных, проверка всех оставшихся FK и интеграций, отдельная миграция DROP старых таблиц/legacy колонок и решение о baseline для новых установок. Эти операции **не выполнены и не автоматизированы**. Существующие применённые миграции не редактировать. Не запускать database drop или Down для очистки.
