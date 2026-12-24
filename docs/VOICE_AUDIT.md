# Аудит перед голосовым этапом

Изучены AGENTS, актуальные требования/архитектура/API/AI/план голоса/Simulator, исходники Backend/Frontend, конфигурация Groq, тесты. Рабочее дерево содержит предыдущую реструктуризацию; изменения не сбрасываются. Голос реализуется по отдельному текущему заданию.

Start создаёт независимую сессию по ScenarioId/RequestId. Send сохраняет пару employee/customer атомарно и обеспечивает replay через ClientMessageId; Complete закрывает сессию и отдельно сохраняет оценку пяти критериев. Role/org/owner проверяются API и tenant-aware запросами. GroqLlmClient уже использует общий AiOptions, HttpClientFactory, серверный ключ, ограниченные retries/timeout и безопасные ошибки. Общий transport/CSRF и история используются повторно.

План: IAudioTranscriptionService с Groq/Fake в AI Integration; bounded multipart без FormFile/disk buffering, структурная проверка браузерных контейнеров/длительности; отдельный Employee/owner/active endpoint с квотами до провайдера и повторной проверкой после. UI MediaRecorder + подтверждение/автоотправка через прежний Send, speechSynthesis с русскими голосами, явные состояния и cleanup. Новые таблицы/алгоритм оценки не нужны. Mock tests для браузерных устройств, Fake для ИИ; аппаратные и реальные Groq проверки описывать отдельно.

Проверены официальные документы Groq STT/API reference и MDN getUserMedia/MediaRecorder/SpeechSynthesis (ссылки в VOICE_SIMULATOR). Поддержка MIME определяется браузером; сервер проверяет структуру независимо от заявления клиента. В текущей задаче не используются потоковые соединения и тяжёлый медиастек.
