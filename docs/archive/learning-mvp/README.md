> Архив прежней учебной MVP. Не является описанием действующего тренажёра.

# SkillRoute

SkillRoute — веб-приложение для корпоративного обучения команд продаж. Доступны регистрация организации, кабинеты, корпоративная база знаний конструктор учебных программ и AI Learning Coach: назначения, диагностика, уроки, тестирование и прогресс.

## Структура репозитория

| Путь | Назначение |
|---|---|
| `SkillRoute.slnx` | Solution для Backend и двух тестовых проектов |
| `src/backend/SkillRoute.Api/` | ASP.NET Core, OpenAPI, Identity & Organizations, Knowledge Base, Learning Designer, Learning & Assessment и AI Integration |
| `src/frontend/` | React, TypeScript, Vite |
| `tests/backend/` | Unit- и интеграционные тесты xUnit |
| `docs/` | Архитектура, требования, модель данных и контракты |

## Подготовка локального окружения

Нужны .NET SDK 10, Node.js 22.12 или новее с npm, Git и локальный PostgreSQL 17 с `psql` или pgAdmin. Команды ниже приведены для PowerShell из корня репозитория. Все процессы запускаются непосредственно в ОС.

1. В локальном PostgreSQL создайте пользователя приложения и отдельные базы разработки и тестов. Выполните в `psql -U postgres -d postgres`:

   ```sql
   CREATE ROLE skillroute LOGIN;
   \password skillroute
   CREATE DATABASE skillroute_dev OWNER skillroute;
   CREATE DATABASE skillroute_test OWNER skillroute;
   ```

2. Укажите строку подключения через переменную окружения или .NET User Secrets. Замените значение пароля своим локальным паролем. Добавляйте настройки только за пределами Git.

   ```powershell
   $env:ConnectionStrings__SkillRoute = 'Host=localhost;Port=5432;Database=skillroute_dev;Username=skillroute;Password=<локальный пароль>'
   $env:ASPNETCORE_ENVIRONMENT = 'Development'
   dotnet restore
   dotnet tool restore
   dotnet ef database update --context IdentityDbContext --project src/backend/SkillRoute.Api
   dotnet ef database update --context KnowledgeDbContext --project src/backend/SkillRoute.Api
   dotnet ef database update --context LearningDesignerDbContext --project src/backend/SkillRoute.Api
   dotnet ef database update --context LearningDbContext --project src/backend/SkillRoute.Api
   dotnet ef database update --context SimulatorDbContext --project src/backend/SkillRoute.Api
   ```

   Применяйте миграции в указанном порядке. Схема `knowledge` хранит связи с организациями и пользователями, метаданные документов и извлечённый текст. Бинарные оригиналы находятся в отдельном приватном каталоге.

3. Доверьте локальный HTTPS-сертификат и экспортируйте его для Vite. Каталог `.local` исключён из Git.

   ```powershell
   New-Item -ItemType Directory -Force .local/certs
   dotnet dev-certs https --trust
   dotnet dev-certs https --export-path .local/certs/localhost.pem --format PEM --no-password
   ```

   Vite использует эти PEM и KEY и проксирует `/api` на `https://localhost:7043` с проверкой сертификата Backend. Для своих сертификатов можно указать `SKILLROUTE_TLS_CERT`, `SKILLROUTE_TLS_KEY`, `SKILLROUTE_API_CA` и `SKILLROUTE_API_URL` в окружении Frontend.

   Backend в Development позволяет указать отдельный локальный каталог ключей сессии через `DataProtection__KeyDirectory`, если недоступно стандартное хранилище ОС. Используйте закрытый каталог за пределами Git.

   Если Kestrel не может получить локальный TLS-ключ, запустите Backend с `--launch-profile local-https-proxy` и перед запуском Vite установите `$env:SKILLROUTE_API_URL = 'http://127.0.0.1:5080'`. В этом режиме браузер использует HTTPS до Vite, а Kestrel доступен только на loopback и принимает информацию о HTTPS только от локального прокси.

## Запуск

В терминале, где задана строка подключения, запустите Backend:

```powershell
dotnet run --project src/backend/SkillRoute.Api --launch-profile https
```

Во втором терминале запустите Frontend:

```powershell
Set-Location src/frontend
npm ci
npm run dev
```

Откройте [SkillRoute](https://localhost:5173). Выберите «Зарегистрировать организацию», заполните форму и войдите под созданным руководителем. В кабинете нажмите «Добавить сотрудника» и укажите имя, фамилию и отдельный email. Скопируйте временный пароль, пока открыт экран успешного создания. Для проверки входа сотрудника используйте отдельное окно браузера. После входа сотрудник сменит пароль и получит доступ к своему кабинету.

Ручная передача временного пароля — временное решение MVP для демонстрации. Для промышленной эксплуатации понадобится безопасный процесс выдачи доступа.

## Корпоративная база знаний

Под руководителем откройте «База знаний» и загрузите PDF с текстовым слоем или DOCX. После обработки доступна карточка с начальным фрагментом текста, скачивание оригинала и удаление. Сотрудники не имеют прямого доступа к документам.

Оригиналы по умолчанию сохраняются в `.local/knowledge-base` относительно каталога Backend. Чтобы использовать другой приватный каталог, задайте `KnowledgeBase__StoragePath`. Каталог нельзя размещать среди публичных файлов. При резервном копировании сохраняйте вместе PostgreSQL и каталог оригиналов.

Раздел конфигурации `KnowledgeBase` задаёт стандартные пределы в 10 МиБ на файл, 50 документов на организацию, 100 страниц PDF, 50 МиБ распакованных данных DOCX и 200 000 символов текста. Извлечение использует [PdfPig, Apache-2.0](https://www.nuget.org/packages/PdfPig/0.1.16) и [Open XML SDK, MIT](https://www.nuget.org/packages/DocumentFormat.OpenXml/3.5.1). Одновременные загрузки ограничены. Дедлайн проверяется между операциями чтения и разбора, поскольку библиотеки не принимают токен отмены на каждом внутреннем шаге.

## Учебные программы

Под руководителем загрузите в «Базу знаний» короткий PDF или DOCX с текстом. В разделе «Учебные программы» нажмите «Создать программу», укажите название, выберите источники и запустите генерацию. Черновик можно отредактировать, сохранить и опубликовать после проверки. Опубликованный курс открывается для просмотра.

По умолчанию выбран режим `Fake` с демонстрационными материалами. Для разрешённого подключения к GroqCloud задайте в Backend `Ai__Provider=Groq`, UUID организации в `Ai__AllowedOrganizations__0` и ключ в .NET User Secrets или в `Ai__Groq__ApiKey`. Для User Secrets используйте ключ конфигурации `Ai:Groq:ApiKey`. Убедитесь, что передача выбранных документов разрешена. [Конструктор программ](AI_LEARNING_DESIGNER.md), [настройки ИИ](AI_INTEGRATION.md).

## API

| Метод и путь | Назначение |
|---|---|
| `GET /api/health` | Проверка HTTP-хоста |
| `GET /api/auth/csrf-token` | Выдача токена для `X-CSRF-Token` |
| `POST /api/auth/register` | Регистрация новой организации и её руководителя |
| `POST /api/auth/login`, `POST /api/auth/logout` | Начало и завершение cookie-сессии |
| `GET /api/auth/me`, `POST /api/auth/change-password` | Профиль и смена пароля |
| `GET /api/organization` | Сведения о текущей организации |
| `GET /api/employees`, `POST /api/employees` | Список и создание сотрудников |
| `GET /api/employees/{id}`, `PATCH /api/employees/{id}/access` | Карточка сотрудника и управление доступом |
| `GET /api/documents`, `POST /api/documents` | Страница списка и загрузка PDF/DOCX |
| `GET /api/documents/{id}`, `DELETE /api/documents/{id}` | Метаданные и удаление |
| `GET /api/documents/{id}/preview`, `GET /api/documents/{id}/download` | Фрагмент извлечённого текста и скачивание оригинала |
| `GET /api/programs`, `GET /api/programs/{id}` | Список и карточка программы для руководителя |
| `GET /api/programs/generation-settings`, `POST /api/programs/generate` | Режим генерации и создание черновика |
| `PUT /api/programs/{id}`, `POST /api/programs/{id}/publish`, `DELETE /api/programs/{id}` | Редактирование, публикация и удаление черновика |

В режиме Development [OpenAPI](https://localhost:7043/openapi/v1.json) описывает реализованные операции. Схемы и правила доступа также описаны в [REST-контрактах](API_CONTRACTS.md).

## Сборка и тесты

```powershell
dotnet build
$env:SKILLROUTE_TEST_CONNECTION = 'Host=localhost;Port=5432;Database=skillroute_test;Username=skillroute;Password=<локальный пароль>'
dotnet test
Set-Location src/frontend
npm run build
```

Интеграционные тесты применяют миграцию только к локальной базе `skillroute_test`. При отсутствии `SKILLROUTE_TEST_CONNECTION` сценарии с PostgreSQL отображаются как пропущенные. `dotnet test --filter FullyQualifiedName~SkillRoute.UnitTests` из корня запускает только unit-тесты.

## Границы этапа

Knowledge Base предоставляет `ReadReadySourcesAsync` для чтения текстов организации. Learning Designer предоставляет `PublishedCourseReader` для чтения опубликованных курсов. Назначение, прохождение и оценивание будут добавлены на этапе 4. [План разработки](IMPLEMENTATION_PLAN.md).

## Обучение — этап 4

Руководитель открывает опубликованную программу и выбирает «Назначить сотрудникам». Назначения и результаты доступны в разделе «Назначения». Сотрудник после входа видит свои программы, проходит диагностику, получает рекомендации и сдаёт тест каждого урока. Порог — 70%, максимум три попытки. После всех успешных тестов программа автоматически завершается. История и прогресс сохраняются в PostgreSQL. Отдельные запросы к GroqCloud не выполняются. [Описание, API и ограничения](AI_LEARNING_COACH.md).

Браузерные проверки Learning Coach используют встроенный `node:test` и Playwright как драйвер. Запускайте только локальное приложение с `Ai:Provider=Fake`, отдельной `skillroute_test` и применёнными миграциями. При запущенных Backend/Frontend выполните из `src/frontend`:

```powershell
$env:SKILLROUTE_E2E_URL = 'https://localhost:5173'
npm test
```

По умолчанию используется установленный Chrome (`SKILLROUTE_E2E_BROWSER=chrome`). Для Chromium можно выполнить `npx playwright install chromium` и задать `SKILLROUTE_E2E_BROWSER=chromium`. Без `SKILLROUTE_E2E_URL` тест явно пропускается. Сценарий создаёт синтетические данные; рабочую базу использовать нельзя. Проверка этапа 4 прошла на Node 24.24.0; установленный Node 22.21.0 вызвал ошибку Vite HMR, поэтому для воспроизведения используйте проверенный Node 24. [Технический отчёт и приёмка](STAGE_4_REPORT.md).

## Переговоры — этап 5

Руководитель создаёт сценарий из опубликованной программы, сохраняет и активирует его. После диагностики сотрудник открывает «Практические тренировки», ведёт диалог и завершает его для оценки по пяти критериям. В разделе «Переговоры» руководитель видит сценарии и результаты команды. Учебная программа завершается по прежним правилам тестов уроков.

По умолчанию используется явно обозначенный FakeLlmClient. Для GroqCloud нужны Ai:Provider=Groq, секрет Backend и разрешённая организация. Dialogue=openai/gpt-oss-20b, Primary=openai/gpt-oss-120b. Настройки Simulator: 8 сообщений до 1000 символов, 3 сессии на сценарий, 3 попытки оценки. Новые browser tests запускаются той же командой npm test с SKILLROUTE_E2E_URL на отдельной тестовой базе. Реальные ИИ-запросы не выполнялись. [Описание, API и ограничения](AI_SALES_SIMULATOR.md).

[Технический отчёт этапа 5 и все критерии приёмки](STAGE_5_REPORT.md).

## Аналитика — этап 6

Manager открывает «Аналитика»: показатели организации, опубликованных программ, сотрудников и конкретных назначений. Employee открывает «Мои результаты» и видит собственные диагностики, тесты и практику. Отчёты показывают реальные данные PostgreSQL, лучшие попытки и сохранённые рекомендации. Без оценок отображается «Нет данных», теория и практика не объединяются в кадровый рейтинг.

Новых миграций нет. Reporting:WeakSkillThreshold задаёт порог внимания к критерию переговоров (по умолчанию ниже 3/5). API только читает данные, запросы GroqCloud не нужны. Графики используют SVG/CSS без новых библиотек. Браузерные тесты запускаются прежним npm test с SKILLROUTE_E2E_URL на отдельной локальной skillroute_test. Они выполняются последовательно, чтобы фикстуры трёх этапов не превышали штатный лимит генераций Designer. [Формулы, API, безопасность и ограничения](REPORTING.md).

[Технический отчёт этапа 6 и подтверждение 30 критериев](STAGE_6_REPORT.md).

## Интерфейс — этап 7

Общий Sidebar и мобильное меню разделяют рабочие пространства Manager/Employee. Главная руководителя показывает Reporting API и быстрые действия; сотрудники доступны отдельно, сотруднику доступны обучение, практика, результаты и профиль. Добавлены защита несохранённых данных, поиск при назначении, подтверждения отключения/архивации и клавиатурные переходы. Контракты API и схема PostgreSQL не менялись.

[Устройство Frontend и запуск](FRONTEND.md), [аудит](FRONTEND_AUDIT.md), [проверки и приёмка этапа 7](STAGE_7_REPORT.md). Этап 8 требует отдельного задания.
