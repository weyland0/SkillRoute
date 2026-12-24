export type Profile = {
  id: string;
  organizationId: string;
  email: string;
  firstName: string;
  lastName: string;
  role: 'manager' | 'employee';
  mustChangePassword: boolean;
  createdAtUtc: string;
};

export type Organization = { id: string; name: string; createdAtUtc: string };
export type Employee = Omit<Profile, 'role' | 'organizationId'> & { isActive: boolean };
export type EmployeePage = { items: Employee[]; nextOffset: number | null };
export type CreatedEmployee = { employee: Employee; temporaryPassword: string };
type Problem = { code?: string; title?: string; errors?: Record<string, string[]> };
type Registration = { organizationName: string; firstName: string; lastName: string; email: string; password: string };
type Person = { firstName: string; lastName: string; email: string };

const messages: Record<string, string> = {
  unavailable: 'Не удалось подключиться к SkillRoute. Проверьте соединение и попробуйте ещё раз.',
  invalid_request: 'Проверьте введённые данные.',
  invalid_credentials: 'Проверьте email и пароль. После нескольких неудачных попыток вход временно ограничен.',
  email_exists: 'Этот email уже зарегистрирован.',
  unauthenticated: 'Сессия истекла. Войдите снова.',
  forbidden: 'У вас недостаточно прав для этого действия.',
  csrf_invalid: 'Не удалось проверить запрос. Обновите страницу и попробуйте снова.',
  password_change_required: 'Для продолжения смените временный пароль.',
  too_many_attempts: 'Слишком много попыток. Попробуйте позже.',
  concurrent_change: 'Данные сотрудника изменились. Обновите страницу и повторите действие.',
  invalid_multipart: 'Выберите один файл для загрузки.',
  invalid_file_name: 'Проверьте имя файла. Максимальная длина — 180 символов.',
  empty_file: 'Выбранный файл пуст.',
  file_too_large: 'Файл превышает установленный размер.',
  unsupported_file_type: 'Загрузите действительный документ PDF или DOCX.',
  invalid_document: 'Документ повреждён или не читается.',
  protected_pdf: 'Снимите защиту паролем с PDF перед загрузкой.',
  no_extractable_text: 'Не удалось извлечь текст. Возможно, документ содержит только изображения.',
  document_limits_exceeded: 'Документ превышает лимит страниц, объёма текста или распакованных данных.',
  document_quota_exceeded: 'Достигнут лимит документов организации. Удалите ненужный документ перед загрузкой.',
  upload_busy: 'Сервис уже обрабатывает несколько файлов. Попробуйте чуть позже.',
  processing_timeout: 'Файл не удалось обработать вовремя.',
  idempotency_mismatch: 'Запрос с этим идентификатором уже отправлен с другими данными. Обновите страницу.',
  invalid_cursor: 'Список документов изменился. Обновите страницу.',
  deletion_pending: 'Доступ к документу закрыт. Сервер повторит удаление файла.',
  storage_unavailable: 'Файловое хранилище временно недоступно.',
  documents_not_ready: 'Один из источников больше не доступен. Обновите список документов.',
  ai_invalid_response: 'Провайдер вернул неполный или некорректный ответ.',
  ai_provider_rejected: 'Провайдер отклонил запрос генерации.',
  ai_provider_auth_failed: 'Проверьте параметры доступа к GroqCloud на сервере.',
  ai_model_unavailable: 'Настроенная модель недоступна.',
  ai_disabled: 'Внешняя генерация не разрешена для вашей организации.',
  ai_not_configured: 'Генерация GroqCloud не настроена.',
  ai_rate_limited: 'Достигнут лимит GroqCloud. Повторите позже.',
  ai_timeout: 'Генерация заняла слишком много времени. Попробуйте снова.',
  ai_unavailable: 'ИИ-провайдер временно недоступен.',
  invalid_scenario: 'Заполните все поля сценария и проверьте ограничения длины.',
  scenario_state: 'Сценарий изменён или уже активирован. Обновите страницу.',
  simulation_active: 'У вас уже есть активная тренировка по этому сценарию. Откройте её в истории.',
  simulation_limit: 'Лимит тренировок по сценарию исчерпан.',
  simulation_closed: 'Переговоры уже завершены.',
  simulation_message_limit: 'Лимит сообщений достигнут. Завершите переговоры.',
  invalid_message: 'Введите сообщение в пределах установленной длины.',
  simulation_context_limit: 'Документы или переписка превышают лимит контекста. Выберите меньше документов либо более короткие материалы; для длинного диалога обратитесь к руководителю.',
  simulation_busy: 'Сервис занят другими тренировками. Повторите позже.',
  simulation_conflict: 'Операция уже выполнена или конфликтует с другой. Обновите страницу.',
  insufficient_dialogue: 'Отправьте хотя бы одно сообщение и дождитесь ответа клиента.',
  evaluation_not_retryable: 'Оценка уже сохранена или повтор сейчас недоступен. Обновите страницу.',
  evaluation_limit: 'Лимит попыток оценивания исчерпан. Переписка сохранена.',
  evaluation_retry_later: 'Дождитесь указанного времени перед повторным оцениванием.',
  invalid_evaluation: 'Ответ оценивания не прошёл проверку. Переписка сохранена; доступен ограниченный повтор.',
  empty_audio: 'Запись пустая. Повторите реплику.',
  invalid_audio: 'Запись повреждена или её формат не поддерживается. Повторите запись либо используйте текст.',
  invalid_audio_multipart: 'Не удалось прочитать запись. Повторите запись.',
  audio_too_large: 'Запись слишком большая. Запишите более короткую реплику.',
  audio_duration: 'Длительность записи вне допустимого диапазона. Повторите реплику.',
  unsupported_audio: 'Формат записи не поддерживается. Используйте совместимый браузер либо текст.',
  empty_transcription: 'Не удалось разобрать речь. Повторите запись либо используйте текст.',
  speech_busy: 'Распознавание занято. Повторите запись чуть позже либо используйте текст.',
  not_found: 'Запрошенные данные не найдены.',
  internal_error: 'Сервис временно недоступен. Попробуйте позже.',
};

export class ApiError extends Error {
  readonly status: number;
  readonly code: string;
  readonly fields: Record<string, string[]>;

  constructor(status: number, problem?: Problem) {
    const code = problem?.code ?? (status === 0 ? 'unavailable' : status === 401 ? 'unauthenticated' : status === 403 ? 'forbidden' : status === 404 ? 'not_found' : 'internal_error');
    super(messages[code] ?? messages.internal_error);
    this.status = status;
    this.code = code;
    this.fields = problem?.errors ?? {};
  }
}

async function performRequest<T>(path: string, method = 'GET', body?: object,
  options?: { signal?: AbortSignal; uploadKey?: string; blob?: boolean; revision?: number }): Promise<T> {
  const epoch = authEpoch;
  const headers = new Headers({ Accept: 'application/json' });
  if (method !== 'GET') {
    const { csrfToken } = await request<{ csrfToken: string }>('/auth/csrf-token', 'GET', undefined, { signal: options?.signal });
    headers.set('X-CSRF-Token', csrfToken);
  }
  if (body !== undefined && !(body instanceof FormData)) headers.set('Content-Type', 'application/json');
  if (options?.uploadKey) headers.set('Idempotency-Key', options.uploadKey);
  if (options?.revision !== undefined) headers.set('If-Match', '"' + options.revision + '"');

  let response: Response;
  try {
    response = await fetch('/api' + path, {
      method, headers, body: body instanceof FormData ? body : body && JSON.stringify(body),
      credentials: 'same-origin', signal: options?.signal,
    });
  } catch (error) {
    if (options?.signal?.aborted) throw error;
    throw new ApiError(0);
  }

  if (!response.ok) {
    const problem: Problem | undefined = await response.json().catch(() => undefined);
    if (epoch === authEpoch && response.status === 401 && path !== '/auth/me' && path !== '/auth/login') {
      window.dispatchEvent(new Event('skillroute-session-expired'));
    }
    throw new ApiError(response.status, problem);
  }
  if (response.status === 204) return undefined as T;
  return (options?.blob ? response.blob() : response.json()) as Promise<T>;
}

type RequestOptions = { signal?: AbortSignal; uploadKey?: string; blob?: boolean; revision?: number };
type PendingRead = { controller: AbortController; promise: Promise<unknown>; readers: number; settled: boolean };
const reads = new Map<string, PendingRead>();
let authEpoch = 0;
export function request<T>(path: string, method = 'GET', body?: object, options?: RequestOptions): Promise<T> {
  if (method !== 'GET') {
    if (['/auth/login', '/auth/logout', '/auth/register', '/auth/change-password'].includes(path)) {
      authEpoch++;
      for (const read of reads.values()) read.controller.abort();
      reads.clear();
    }
    return performRequest<T>(path, method, body, options);
  }
  if (options?.signal?.aborted) return Promise.reject(new DOMException('Aborted', 'AbortError'));
  const key = authEpoch + ':' + path + ':' + !!options?.blob;
  let entry = reads.get(key);
  if (!entry || entry.controller.signal.aborted) {
    const controller = new AbortController();
    entry = { controller, readers: 0, settled: false, promise: Promise.resolve() };
    const own = entry;
    entry.promise = performRequest<T>(path, method, body, { ...options, signal: controller.signal }).finally(() => {
      own.settled = true;
      if (reads.get(key) === own) reads.delete(key);
    });
    reads.set(key, entry);
  }
  const own = entry;
  own.readers++;
  return new Promise<T>((resolve, reject) => {
    let done = false;
    const release = () => {
      if (done) return false;
      done = true;
      options?.signal?.removeEventListener('abort', abort);
      own.readers--;
      // StrictMode remount may subscribe again in the same event loop.
      queueMicrotask(() => { if (!own.readers && !own.settled) own.controller.abort(); });
      return true;
    };
    const abort = () => { if (release()) reject(new DOMException('Aborted', 'AbortError')); };
    options?.signal?.addEventListener('abort', abort, { once: true });
    own.promise.then(value => { if (release()) resolve(structuredClone(value) as T); }, error => { if (release()) reject(error); });
  });
}

export const api = {
  me: () => request<Profile>('/auth/me'),
  login: (email: string, password: string) => request<Profile>('/auth/login', 'POST', { email, password }),
  register: (registration: Registration) => request<Profile>('/auth/register', 'POST', registration),
  logout: () => request<void>('/auth/logout', 'POST'),
  changePassword: (currentPassword: string, newPassword: string) =>
    request<Profile>('/auth/change-password', 'POST', { currentPassword, newPassword }),
  organization: () => request<Organization>('/organization'),
  employees: (offset = 0) => request<EmployeePage>('/employees?offset=' + offset),
  createEmployee: (person: Person) => request<CreatedEmployee>('/employees', 'POST', person),
  changeAccess: (id: string, isActive: boolean) => request<Employee>('/employees/' + id + '/access', 'PATCH', { isActive }),
};

export function problemMessage(error: unknown) {
  if (!(error instanceof ApiError)) return messages.internal_error;
  if ('currentPassword' in error.fields) return 'Текущий пароль указан неверно.';
  if ('password' in error.fields || 'newPassword' in error.fields) {
    return 'Проверьте пароль: от 12 символов, строчные и заглавные буквы, цифра и специальный символ. Новый пароль должен отличаться от текущего.';
  }
  return error.message;
}
