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
  not_found: 'Запрошенные данные не найдены.',
  internal_error: 'Сервис временно недоступен. Попробуйте позже.',
};

export class ApiError extends Error {
  readonly status: number;
  readonly code: string;
  readonly fields: Record<string, string[]>;

  constructor(status: number, problem?: Problem) {
    const code = problem?.code ?? (status === 0 ? 'unavailable' : 'internal_error');
    super(messages[code] ?? messages.internal_error);
    this.status = status;
    this.code = code;
    this.fields = problem?.errors ?? {};
  }
}

async function request<T>(path: string, method = 'GET', body?: object): Promise<T> {
  const headers = new Headers({ Accept: 'application/json' });
  if (method !== 'GET') {
    const { csrfToken } = await request<{ csrfToken: string }>('/auth/csrf-token');
    headers.set('X-CSRF-Token', csrfToken);
  }
  if (body !== undefined) headers.set('Content-Type', 'application/json');

  let response: Response;
  try {
    response = await fetch('/api' + path, { method, headers, body: body && JSON.stringify(body), credentials: 'same-origin' });
  } catch {
    throw new ApiError(0);
  }

  if (!response.ok) {
    const problem: Problem | undefined = await response.json().catch(() => undefined);
    if (response.status === 401 && path !== '/auth/me' && path !== '/auth/login') {
      window.dispatchEvent(new Event('skillroute-session-expired'));
    }
    throw new ApiError(response.status, problem);
  }
  return response.status === 204 ? undefined as T : response.json() as Promise<T>;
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
