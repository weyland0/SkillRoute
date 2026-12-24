# SkillRoute

B2B SaaS для практической тренировки менеджеров по продажам с виртуальным ИИ-клиентом. Manager добавляет сотрудников, загружает PDF/DOCX, создаёт независимый сценарий и выбирает документы для контекста. Employee начинает активную тренировку, общается текстом или голосом и получает оценку и рекомендации по пяти критериям. Курсы, уроки, диагностика и назначения не требуются.

## Локальный запуск без Docker

Нужны .NET SDK 10, Node 24, PostgreSQL 17 и установленный Chrome для браузерных тестов. Создайте локальную БД и роль PostgreSQL. Секреты храните в dotnet user-secrets или переменных окружения, не в Git.

```sh
dotnet restore
dotnet tool restore
# Задайте ConnectionStrings__SkillRoute в окружении.
# Применяйте миграции строго по порядку (все существующие данные сохраняются):
dotnet ef database update --project src/backend/SkillRoute.Api --context IdentityDbContext
dotnet ef database update --project src/backend/SkillRoute.Api --context KnowledgeDbContext
dotnet ef database update --project src/backend/SkillRoute.Api --context LearningDesignerDbContext
dotnet ef database update --project src/backend/SkillRoute.Api --context LearningDbContext
dotnet ef database update --project src/backend/SkillRoute.Api --context SimulatorDbContext
```

Legacy контексты нужны только для полной цепочки сохранённых миграций, не предоставляют учебные функции. На существующей БД сначала backup и проверка SQL согласно [DATABASE](docs/DATABASE.md). Startup автоматически миграции не применяет.

Для пары localhost HTTPS Frontend → loopback HTTP Backend:

```sh
# Терминал 1, от корня; Ai__Provider=Fake по умолчанию
dotnet run --project src/backend/SkillRoute.Api --launch-profile local-https-proxy
# Терминал 2
cd src/frontend
npm ci
SKILLROUTE_API_URL=http://127.0.0.1:5080 npm run dev
```

Frontend ожидает `.local/certs/localhost.pem` и `localhost.key` (игнорируются Git). Например, с установленным mkcert: `mkcert -install`, затем `mkcert -cert-file .local/certs/localhost.pem -key-file .local/certs/localhost.key localhost 127.0.0.1 ::1` после создания каталога. Путь можно задать SKILLROUTE_TLS_CERT/SKILLROUTE_TLS_KEY. Альтернатива — Backend профиль https и SKILLROUTE_API_URL=https://localhost:7043 с доверенным CA через SKILLROUTE_API_CA. Вход: https://localhost:5173. Health: `/api/health`, OpenAPI в Development: `/openapi/v1.json`.

В текущем окружении задачи используется отдельная локальная база `skillroute_test` на 127.0.0.1:55434, .NET SDK `/private/tmp/skillroute-sdk`, Node 24 из временного npm cache. Это тестовый запуск с Fake, не production-конфигурация.

## Проверки

```sh
dotnet build
# Задайте SKILLROUTE_TEST_CONNECTION на отдельную локальную skillroute_test
dotnet test
cd src/frontend
npm run build
SKILLROUTE_E2E_URL=https://localhost:5173 npm test
```

Без подключения тестовой БД интеграционные тесты явно пропускаются. Без E2E URL пропускаются браузерные тесты, но проверка HTTP transport выполняется. Тесты создают синтетические данные; рабочую БД использовать нельзя. ИИ-тесты используют FakeLlmClient и не вызывают GroqCloud. Отдельный линтер не настроен.

## Документация

- [Требования](docs/REQUIREMENTS.md), [архитектура](docs/ARCHITECTURE.md), [данные и миграция](docs/DATABASE.md).
- [API](docs/API_CONTRACTS.md), [ИИ](docs/AI_INTEGRATION.md), [тренажёр](docs/AI_SALES_SIMULATOR.md), [Frontend](docs/FRONTEND.md).
- [План реализации](docs/IMPLEMENTATION_PLAN.md), [план голоса](docs/VOICE_SIMULATOR_PLAN.md).
- [Аудит реструктуризации](docs/RESTRUCTURE_AUDIT.md), [итоговый отчёт](docs/RESTRUCTURE_REPORT.md).
- [Архив прежней учебной MVP](docs/archive/learning-mvp/README.md) — исторические документы, не текущие инструкции.

## Голосовое общение

В сессии Employee нажмите «Голос», затем «Начать запись». Whisper Large V3 Turbo распознаёт русский текст; он автоматически отправляется через тот же Send или показывается для исправления при включённом подтверждении. Ответ озвучивается Web Speech API при наличии русского голоса; текст доступен всегда. Аудио не сохраняется. В локальном Fake-режиме распознавание возвращает явно обозначенную демонстрационную фразу.

[Настройки, форматы и ручная проверка](docs/VOICE_SIMULATOR.md), [отчёт и критерии приёмки](docs/VOICE_REPORT.md). Реальный микрофон/звук и Groq smoke test требуют отдельной ручной проверки, browser mocks их не заменяют. Нужен HTTPS или localhost.
