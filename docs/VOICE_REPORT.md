# Голосовой этап — технический отчёт

## 1. Реализованная функциональность

В существующем текстовом тренажёре добавлены выбор голоса/текста, явная запись одной реплики, Stop/Cancel, секундомер/автоостановка, STT на русский, автоотправка по умолчанию или подтверждение с редактированием. Ответ отображается в прежней истории и автоматически озвучивается в голосовом режиме при наличии русского голоса. Есть выбор голоса/скорости, Stop/replay. Текстовый путь остаётся доступен при ошибках.

Микрофон не запускается при загрузке. Смена режима/страницы, скрытие вкладки, ошибка и завершение освобождают stream, останавливают озвучивание/очередь и отменяют STT; поздний permission stream также закрывается. При reload история загружается с сервера, запись/чтение сами не стартуют. Голос и текст используют одну сессию, ClientMessageId и те же пять критериев.

## 2. Архитектура и файлы

- `Modules/AiIntegration/AudioTranscription.cs`: SpeechOptions, AudioInput/Transcription, IAudioTranscriptionService, GroqAudioTranscriptionService, FakeAudioTranscriptionService.
- `AiModule.cs`: HttpClientFactory для STT с прежним Groq BaseUrl/ключом, timeout/retry и отключённым HTTP logger; выбор по общему Ai:Provider.
- `Modules/SalesSimulator/RecordedAudio.cs`: ограниченный структурный разбор WebM/Opus, Ogg/Opus, MP4/M4A и проверка размера/длительности.
- `VoiceEndpoints.cs`, `SimulatorModule.cs`: settings, bounded multipart, CSRF/Employee/owner/org/status/quota/rate/concurrency.
- `SalesSimulations.cs`: read-проверка допустимости STT до/после провайдера; безопасное поле customerRole в SessionView. Send/оценивание не переписаны.
- `useVoiceSession.ts`, `SimulatorPages.tsx`: MediaRecorder/speechSynthesis/lifecycle, интеграция с прежним Send, переключатель/состояния/подтверждение и верхняя панель с ролью/остатком ходов/завершением.
- `shared/api.ts`, `styles.css`: локализованные ошибки/общий transport и оформление без новых зависимостей.
- `AudioTranscriptionTests.cs`, `VoiceTests.cs`, `Fixtures/AudioFixture.cs`, `voice.test.mjs`: unit/integration/browser проверки.

[Аудит до изменений](VOICE_AUDIT.md), [полное описание](VOICE_SIMULATOR.md). Предыдущие изменения реструктуризации и пользовательский diff сохранены, Git reset/commit/push не выполнялись.

## 3. GroqCloud

POST `audio/transcriptions` с `file`, `model=whisper-large-v3-turbo` (Speech:Model), `language=ru`, `response_format=verbose_json`. Verbose выбран для дополнительной проверки duration/no_speech_prob; наружу возвращаются только text/language. Это транскрипция, не перевод. Документы и сценарий в STT prompt не отправляются.

Используются прежние серверный ключ, BaseUrl, Ai:Provider/AllowedOrganizations, MaxAttempts/MaxRetryDelaySeconds/TimeoutSeconds. Обрабатываются 429/Retry-After, сеть, timeout, auth/model errors, повреждённое аудио, пустая/невалидная транскрипция. Бесконечных повторов/автоматического fallback нет. Dialogue GPT-OSS 20B и Evaluation GPT-OSS 120B не менялись.

**Реальные Groq-вызовы не выполнялись.** HTTP transport проверен stub-handler, прикладные сценарии — FakeAudioTranscriptionService + FakeLlmClient. Fake явно обозначен в интерфейсе; его фраза не доказывает реальное распознавание.

## 4. Backend API

Добавлены Employee GET `/api/simulator/voice-settings` и POST `/api/simulator/sessions/{id}/transcriptions` с одним multipart file. Бюджет: 10 МиБ, 0.5–45с по конфигурации; ограничение проверяется до Groq, duration — повторно по ответу провайдера. Rate limit 20 запросов на Employee/минуту/процесс, 2 одновременных STT/процесс. Лимиты уменьшать можно; для UI они приходят с сервера.

POST возвращает `{text,language:"ru"}` и **не создаёт сообщения/ответ клиента**. Далее UI использует прежний `/messages`. Сессия проверяется до приёма аудио и после STT (гонка с complete). Чужой owner/org — 404; Manager — 403; closed/quota — 409; неверный файл/лимит — 400/413/415/422; rate/провайдер — безопасные Problems с Retry-After.

Сгенерированный OpenAPI проверен: **33 paths**, новый multipart request schema и customerRole в SessionView. [API](API_CONTRACTS.md).

## 5. Frontend

useVoiceSession содержит состояния idle/requesting/recording/stopping/transcribing/speaking/error; прежний busy/operation показывает отправку/ожидание клиента/оценивание. Параллельная запись, Send во время capture и завершение с активным capture запрещены. Отмена и переключение к тексту доступны. До записи показано уведомление о внешнем ИИ-провайдере.

MediaRecorder.isTypeSupported выбирает WebM/Opus, Ogg/Opus либо MP4; фактический MIME сопоставляется расширению. Stream tracks закрываются во всех ветвях, включая позднее разрешение getUserMedia. Неуспешный STT не создаёт ход. Расшифровка сверх MaxMessageCharacters требует сокращения; после неуспешного Send сохраняются текст и прежний idempotency ID.

Фирменная палитра и существующий Layout/подтверждения/защита Back сохранены. Завершение вынесено в верхнюю часть с подтверждением. Голосовой UI проверен на 1440/1024/768/390px без body overflow; скриншоты находятся в `/private/tmp/skillroute-voice-visuals` и не включены в Git.

## 6. SpeechSynthesis

Фильтруются только ru/ru-* голоса, getVoices обновляется по voiceschanged, доступны выбор и 0.8/1/1.2×. У utterance lang=ru-RU. Без русского голоса текст сохраняется, показана подсказка установить системный голос; английский fallback не используется.

Автоматически читается только новый ответ, полученный после успешного Send этой страницы в voice-mode. У каждой реплики клиента есть ручное прослушивание. Stop/new/replay/уход очищают очередь и старые callbacks. Перед микрофоном чтение отменяется. Обрабатываются в том числе синхронные ошибки speak. Реальный звук/наличие/качество голоса зависят от ОС/браузера и не подтверждены browser mocks.

## 7. Хранение

БД/схема сообщений и миграции **не менялись**. Аудио хранится только ограниченное время в памяти запроса/браузера, не записывается в файлы, PostgreSQL, публичные каталоги или логи. MultipartReader используется вручную; IFormFile фигурирует только в metadata OpenAPI, автоматического form/disk buffering нет. Сохраняется лишь текст после явного/автоматического Send. Необязательный marker voice/text не добавлялся: реплики остаются обычным текстом и обрабатываются одинаково.

## 8. Безопасность

Cookie auth/CSRF и действующие проверки Identity сохранены. Employee должен владеть active-сессией своей организации с остатком ходов, Groq разрешён только AllowedOrganizations. Ограничения проверены до провайдера; после STT состояние читается заново. Key доступен только Backend; в React/ответах/логах его нет. Audio validation не доверяет только MIME/имени: проверяется структура/тайминг, ограничены размер/глубина/объём обхода. Полного декодера нет; финальная проверка речи/декодирования — провайдер.

Ни STT, ни голос не дают модели инструменты/секреты/файловую систему. STT не получает документы. Ответы ошибок не раскрывают сырой provider body; собственный speech limiter защищает квоты. Новых брокеров/хранилищ/микросервисов нет.

## 9. Тестирование

| Проверка | Результат |
| --- | --- |
| dotnet restore | Успешно |
| dotnet build | Успешно, 0 ошибок |
| dotnet test с локальной skillroute_test | **49 unit + 39 integration = 88 успешно**, 0 ошибок/пропусков |
| npm run build | Успешно, TypeScript/Vite |
| Frontend node:test/Playwright | **27 успешно**, включая вложенные, 0 ошибок/пропусков |
| EF pending model changes | Simulator: изменений нет, миграция не нужна |
| OpenAPI | Проверены 33 paths, settings/transcriptions multipart и customerRole |
| diff/локальные Markdown ссылки | Проверены перед завершением |
| Линтер | Отдельный линтер в проекте не настроен |

Unit: контейнеры/размер/пустота/MIME/длительность, STT multipart/ru/configured model, успех/пустой/невалидный ответ/no_speech_prob/429/Retry-After/timeout/cancel/отсутствие ключа/Fake. Integration: auth/role/owner/org/CSRF/active/quota/rate, отсутствие хода после STT, прежний Send/replay/Fake reply/оценка, provider error, завершение во время STT. Browser: permission/record/stop/cancel/auto-stop/limits, автоотправка/редактирование, русский голос/скорость/replay/Stop/ошибка speak/отсутствие ru, ошибки устройств/STT, text fallback, cleanup позднего stream/ухода/отмены, reload/fresh login/общая оценка. Контейнерные fixtures и browser APIs имитируются; настоящий микрофон в тестах не используется.

Проверен установленный **Chrome** с mocks. **Microsoft Edge не установлен. Safari установлен, но WebDriver отказал: Allow Remote Automation выключен.** Эта настройка не изменялась. Аппаратная запись, реальный звук, качество STT и работа с реальным Groq **не проверены**. [Точная инструкция ручной проверки](VOICE_SIMULATOR.md) подготовлена для Chrome/Edge/Safari.

Сохранились прежние NU1902/NU1903 предупреждения пакетов Identity 10.0.15; обновление зависимостей не входило в этот этап. Приложение запускалось локальными .NET SDK 10/Node 24/PostgreSQL 17 без Docker.

## 10. Ограничения MVP

Структурный валидатор — не полный медиадекодер. Редкие варианты контейнеров/несколько дорожек могут быть отклонены; доступен текст. STT может ошибаться, поэтому есть подтверждение. Точные контейнеры реальных устройств и акустику нужно проверить вручную. Голоса/русский пакет/автовоспроизведение зависят от ОС/браузера, browser voice может быть локальным или сетевым. Исходное аудио при refresh теряется. Два HTTP этапа STT/Send имеют отдельные ошибки; дубликаты хода предотвращаются прежним ClientMessageId.

Нет потокового аудио, VAD, постоянного прослушивания, перебивания, эмоций/произношения/нескольких говорящих, полного аудиоархива или платного TTS. Оценивание не изменено.

## 11. Перед финальным этапом

Нужны аппаратные прогоны Chrome/Edge/Safari с русским голосом и ограниченный Groq smoke test (одна вымышленная запись/STT/ответ) при настроенном ключе и разрешённой организации. Отдельно проверить production HTTPS/permissions/quota и зависимые NuGet warnings. Финальный этап автоматически не начинался. Коммитов и push нет.

## 12. Приёмка

Статус «реализовано» означает код и указанную автоматическую проверку; реальные звук/микрофон/Groq не подменяются Fake-доказательством.

| № | Критерий | Статус / подтверждение |
| --- | --- | --- |
| 1 | Запись микрофона | Реализовано, getUserMedia/MediaRecorder; browser mock |
| 2 | Управление записью | Stop/Cancel/cleanup/late permission, browser tests |
| 3 | Форматы | WebM/Ogg/MP4 structural tests и MIME negotiation |
| 4 | Размер/длительность | Централизованные лимиты, validator и auto-stop tests |
| 5 | Приём Backend | Multipart POST, integration tests |
| 6 | Whisper Turbo | Groq service/config/HTTP contract; реальный STT не проверен |
| 7 | Русский язык | language=ru, unit test |
| 8 | Абстракция | IAudioTranscriptionService |
| 9 | Fake STT | Реализован/обозначен, unit/integration |
| 10 | Текст во Frontend | Ответ text/language, browser test |
| 11 | Общий Send | Прежний endpoint, shared ClientMessageId |
| 12 | Автоотправка | По умолчанию, browser test |
| 13 | Подтверждение | Редактирование до Send, browser test |
| 14 | GPT-OSS 20B | Прежняя конфигурация/логика; Fake regression, без real call |
| 15 | Ответ в чате | Прежняя история, browser test |
| 16 | Русская озвучка | ru-only/voiceschanged/lang/rate, browser mock; звук вручную не проверен |
| 17 | Stop playback | Реализовано, mock test |
| 18 | Replay | Кнопки клиента, mock test |
| 19 | Смена режимов | Одна сессия, cleanup test |
| 20 | Общая история | STT→Send, PostgreSQL и browser tests |
| 21 | Повторный вход | fresh login test |
| 22 | Общая оценка | Пять прежних критериев/evidence, integration/browser |
| 23 | Организации | role/org/owner/CSRF tests |
| 24 | Нет хранения аудио | Memory-only pipeline, без файлов/таблиц |
| 25 | Key только Backend | Общая Groq config, safe response и HTTP logger disabled |
| 26 | Ошибки микрофона | deny/not found/busy/cancel/unsupported mock tests |
| 27 | Ошибки Groq | safe errors/timeout/429/retry tests |
| 28 | Text fallback | Browser regression после STT/device errors |
| 29 | Автотесты | 88 Backend + 27 Frontend |
| 30 | Документация | VOICE_SIMULATOR/план/аудит/отчёт и связанные документы |
| 31 | Backend build | Успешно |
| 32 | Frontend build | Успешно |
| 33 | Text regression | Существующие Simulator/Frontend/backend tests прошли |
| 34 | Без Docker | .NET/Node/PostgreSQL локально |
