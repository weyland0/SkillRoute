# SkillRoute

SkillRoute — веб-приложение для корпоративного обучения команд продаж. На этапе 1 доступны регистрация организации, вход, кабинеты руководителя и сотрудника, выдача и смена временного пароля и управление доступом сотрудников.

## Структура репозитория

| Путь | Назначение |
|---|---|
| `SkillRoute.slnx` | Solution для Backend и двух тестовых проектов |
| `src/backend/SkillRoute.Api/` | ASP.NET Core, OpenAPI и модуль Identity & Organizations |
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
   dotnet ef database update --project src/backend/SkillRoute.Api
   ```

   Первая миграция создаёт схему `identity`, организации и пользователей с обязательной ссылкой на одну организацию. Она добавляет уникальный нормализованный email, ограничение роли и индекс списка сотрудников. Приложение применяет миграции по явной команде.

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

В режиме Development [OpenAPI](https://localhost:7043/openapi/v1.json) описывает реализованные операции. Схемы и правила доступа также описаны в [REST-контрактах](docs/API_CONTRACTS.md).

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

В коде предусмотрены граница модуля Identity & Organizations, привязка всех пользователей к организации и сквозной формат ошибок. Knowledge Base, обучение, AI Integration, тренажёр и отчёты будут подключаться отдельными модулями. Условия их реализации описаны в [плане](docs/IMPLEMENTATION_PLAN.md).
