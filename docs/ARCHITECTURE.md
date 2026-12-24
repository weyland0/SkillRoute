# Архитектура

Модульный монолит ASP.NET Core/.NET 10 + EF Core/PostgreSQL, REST/OpenAPI, React/TypeScript/Vite. Один Backend, без микросервисов и Docker.

| Модуль | Владение и зависимости |
| --- | --- |
| Identity & Organizations | Пользователи, организации, cookies, CSRF, роль, активность. OrganizationUsers/EmployeeReportReader — tenant-aware read-контракты |
| Knowledge Base | PDF/DOCX, извлечение текста, файлы и метаданные. ReadyKnowledgeSources читает только явно выбранные ready-документы указанной организации |
| AI Integration | ILlmClient, GroqLlmClient, Fake, конфигурация моделей и HTTP retry/timeout; без бизнес-правил сценария |
| Sales Simulator | Независимые сценарии, связи с документами, сессии, сообщения/оценки/снимки. Читает ReadyKnowledgeSources и OrganizationUsers, вызывает ILlmClient через SimulationAi |
| Reporting | Только read-only агрегаты практики через SimulationReportReader, EmployeeReportReader; нет обучения/оценок теории |
| Infrastructure/LegacyLearning | Только неизменённые исторические миграции/модели контекстов Designer/Learning. Прикладных endpoints/сервисов нет |

Simulator проверяет документы при save/activate/start. Сессия сохраняет снимок сценария и полного выбранного текста, не читает изменившиеся источники на следующих ходах. Объём ограничивается MaxDocumentBytes и полным MaxContextBytes с историей/инструкциями/схемой оценки. Нет молчаливого обрезания или автоматического выбора всех документов.

Start: Employee + своя организация + active-сценарий + квоты. RequestId обеспечивает повтор запуска, ClientMessageId — повтор хода. Транзакционные advisory/row locks и PostgreSQL unique constraints сериализуют конкурирующие операции. Сохранение завершения отделено от оценивания: сбой ИИ сохраняет закрытый диалог и ограниченный retry с cooldown. Пять критериев, схема и серверная валидация сохранены.

Frontend хранит session-state в SessionProvider, использует общий Layout и React Router data router для Back/Forward защиты несохранённых полей. Совместные GET существуют только на время выполнения; смена сессии сбрасывает чтения. Backend всегда повторяет проверки доступа. [UI](FRONTEND.md), [REST](API_CONTRACTS.md), [данные](DATABASE.md).

Голос реализован как отдельный STT endpoint, возвращающий текст без создания хода. IAudioTranscriptionService Groq/Fake находится в AI Integration, контейнерная валидация/авторизация — в Simulator. UI MediaRecorder и speechSynthesis используют прежнюю сессию/Send/оценку. Аудио живёт только в памяти запроса, схема БД не менялась. [Архитектура и ограничения голоса](VOICE_SIMULATOR.md), [план](VOICE_SIMULATOR_PLAN.md).
