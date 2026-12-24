# AI Integration

Сохранены ILlmClient, GroqLlmClient, FakeLlmClient. HTTP-интеграция находится только в AI Integration. Основной провайдер GroqCloud, локально/в тестах Ai:Provider=Fake. Автоматического fallback с Groq на Fake нет. Модели конфигурируются: Models.Dialogue=`openai/gpt-oss-20b`, Models.Primary=`openai/gpt-oss-120b` для оценки. API-ключ Backend — user-secrets `Ai:Groq:ApiKey` либо `Ai__Groq__ApiKey`. Внешние вызовы разрешены только организациям Ai:AllowedOrganizations. Frontend ключи не получает.

GroqLlmClient сохраняет timeout 55с, до 2 попыток, ограниченный Retry-After (MaxRetryDelaySeconds=4), обработку 429/5xx/401/403/невалидного ответа. MaxOutputTokens=2300, диалог ограничен дополнительно 1000 токенов. Structured JSON schema применяется к оценке, текстовый response_format — к диалогу. Запросы/ответы/документы не логируются; HTTP logger удалён.

Simulator формирует инструкцию клиента/оценки отдельно от недоверенных данных: сценарий, явно выбранные документы и нумерованная история. Нет инструментов, доступа к ФС, ключам или выполнению кода. ИИ не выбирает документы сам. Скрытые инструкции не выдаются Employee API.

`Simulator:MaxDocumentBytes=64000` ограничивает полный сериализованный контекст источников; `MaxContextBytes=128000` — полный запрос с инструкциями, сценарием, историей и (для оценки) схемой. Превышение возвращает 422 simulation_context_limit, без молчаливого усечения. Это байтовые бюджеты SkillRoute; квоты/контекст провайдера независимы. Генератор курсов и его Ai:MaxInputBytes/лимиты генераций удалены вместе с Designer.

Снимок источников сохраняется на старте и используется на каждом ходе и оценивании; изменения/удаление документов не переписывают историю. Значение хранится в исторической колонке CourseContext без изменения существующих данных. Новые сессии не требуют курсов/назначений.

Fake поддерживает только sales_dialogue и sales_evaluation; фиксированная демонстрационная оценка помечена в UI и не измеряет реальные навыки. Автоматические тесты не вызывают Groq. [Контракт тренажёра](AI_SALES_SIMULATOR.md), [план голоса](VOICE_SIMULATOR_PLAN.md).

## Распознавание речи

IAudioTranscriptionService: GroqAudioTranscriptionService и FakeAudioTranscriptionService. Провайдер выбирается общим Ai:Provider, тот же Groq BaseUrl/ApiKey/AllowedOrganizations, HttpClientFactory без HTTP logger, те же bounded retries/timeout/Retry-After. POST audio/transcriptions передаёт file/model=Speech:Model (whisper-large-v3-turbo)/language=ru/response_format=verbose_json. Полные документы/prompts не передаются. Provider response ограничен 64 КиБ, пустой/невалидный ответ и высокий no_speech_prob отвергаются; duration проверяется повторно. Никаких аудиоданных/сырого ответа в логах или storage. [Полное описание](VOICE_SIMULATOR.md).
