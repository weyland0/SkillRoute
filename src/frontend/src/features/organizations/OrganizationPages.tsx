import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Link, useLocation } from 'react-router-dom';
import { ConfirmationDialog } from '../../shared/Feedback';
import { useUnsavedChanges } from '../../shared/useUnsavedChanges';
import { api, problemMessage, type CreatedEmployee, type Employee, type EmployeePage, type Organization, type Profile } from '../../shared/api';

export function ManagerHome({ user }: { user: Profile }) {
  const [organization, setOrganization] = useState<Organization | null>(null);
  const [page, setPage] = useState<EmployeePage | null>(null);
  const [error, setError] = useState('');
  const [revision, setRevision] = useState(0);
  const [working, setWorking] = useState<string | null>(null);
  const [confirmEmployee, setConfirmEmployee] = useState<Employee | null>(null);
  const location = useLocation();

  useEffect(() => {
    let active = true;
    Promise.all([api.organization(), api.employees()]).then(([organization, employeePage]) => {
      if (active) {
        setOrganization(organization);
        setPage(employeePage);
      }
    }).catch((failure: unknown) => {
      if (active) setError(problemMessage(failure));
    });
    return () => { active = false; };
  }, [revision]);

  async function changeAccess(employee: Employee) {
    setWorking(employee.id);
    setError('');
    try {
      const updated = await api.changeAccess(employee.id, !employee.isActive);
      setPage((previous) => previous && {
        ...previous, items: previous.items.map((item) => item.id === updated.id ? updated : item),
      });
    } catch (failure) {
      setError(problemMessage(failure));
    } finally {
      setWorking(null);
      setConfirmEmployee(null);
    }
  }

  async function loadMore() {
    if (page?.nextOffset == null) return;
    setWorking('page');
    setError('');
    try {
      const next = await api.employees(page.nextOffset);
      setPage({ items: [...page.items, ...next.items], nextOffset: next.nextOffset });
    } catch (failure) {
      setError(problemMessage(failure));
    } finally {
      setWorking(null);
      setConfirmEmployee(null);
    }
  }

  return (
    <>
      <div className="page-intro">
        <p className="muted">{organization?.name ?? 'Кабинет руководителя'}</p>
        <h1>Сотрудники</h1>
        <p>Здравствуйте, {user.firstName}. Здесь можно создавать учётные записи и управлять доступом команды.</p>
      </div>
      {(location.state as { passwordChanged?: boolean } | null)?.passwordChanged &&
        <p className="notice success" role="status">Пароль обновлён.</p>}
      {error && <div className="notice error" role="alert">{error}{!page &&
        <button type="button" className="text-button" onClick={() => { setError(''); setRevision((value) => value + 1); }}>Повторить</button>}</div>}
      {confirmEmployee && <ConfirmationDialog title="Отключить сотрудника?" busy={working !== null} cancel={() => setConfirmEmployee(null)} confirm={() => void changeAccess(confirmEmployee)} action="Отключить"><p>{confirmEmployee.firstName} {confirmEmployee.lastName} потеряет доступ к SkillRoute. Результаты тренировок сохранятся.</p></ConfirmationDialog>}
      <section className="panel" aria-labelledby="team-heading">
        <div className="panel-heading">
          <div><h2 id="team-heading">Команда</h2><p className="muted">Учётные записи вашей организации</p></div>
          <Link className="button button-primary" to="/employees/new">Добавить сотрудника</Link>
        </div>
        {!page && !error && <p className="empty" role="status">Загружаем сотрудников…</p>}
        {page?.items.length === 0 && <p className="empty">Сотрудников ещё нет. Добавьте участника команды, чтобы выдать ему доступ.</p>}
        {page && page.items.length > 0 && (
          <div className="table-scroll">
            <table>
              <thead><tr><th scope="col">Сотрудник</th><th scope="col">Доступ</th><th scope="col">Действие</th></tr></thead>
              <tbody>
              {page.items.map((employee) => (
                <tr key={employee.id}>
                  <td><Link to={"/simulator/results?employeeId=" + employee.id}><strong>{employee.firstName} {employee.lastName}</strong></Link><span className="employee-email">{employee.email}</span></td>
                  <td><span className={'status ' + (employee.isActive ? 'active' : 'inactive')}>
                    {!employee.isActive ? 'Отключён' : employee.mustChangePassword ? 'Ожидает смены пароля' : 'Активен'}
                  </span></td>
                  <td><button className="button button-outline" type="button" disabled={working !== null}
                    onClick={() => employee.isActive ? setConfirmEmployee(employee) : void changeAccess(employee)}>
                    {working === employee.id ? 'Сохраняем…' : employee.isActive ? 'Отключить' : 'Включить'}
                  </button></td>
                </tr>
              ))}
              </tbody>
            </table>
          </div>
        )}
        {page?.nextOffset != null && <button type="button" className="button button-outline more"
          disabled={working !== null} onClick={() => void loadMore()}>Загрузить ещё</button>}
      </section>
    </>
  );
}

export function AddEmployee() {
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const [created, setCreated] = useState<CreatedEmployee | null>(null);
  const [copyMessage, setCopyMessage] = useState('');
  const [dirty, setDirty] = useState(false);
  const lock = useRef(false);
  useUnsavedChanges(!created && (dirty || busy));

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (lock.current) return;
    const form = new FormData(event.currentTarget);
    const firstName = String(form.get('firstName') ?? '').trim();
    const lastName = String(form.get('lastName') ?? '').trim();
    if (!firstName || !lastName) {
      setError('Укажите имя и фамилию сотрудника.');
      return;
    }
    lock.current = true;
    setBusy(true);
    setError('');
    try {
      setCreated(await api.createEmployee({ firstName, lastName, email: String(form.get('email') ?? '').trim() }));
    } catch (failure) {
      setError(problemMessage(failure));
    } finally {
      lock.current = false;
      setBusy(false);
    }
  }

  async function copyPassword() {
    if (!created) return;
    try {
      await navigator.clipboard.writeText(created.temporaryPassword);
      setCopyMessage('Временный пароль скопирован.');
    } catch {
      setCopyMessage('Буфер обмена недоступен. Выделите пароль и скопируйте вручную.');
    }
  }

  if (created) return (
    <section className="panel narrow">
      <h1>Сотрудник добавлен</h1>
      <p className="muted">Передайте временный пароль сотруднику {created.employee.email}. При первом входе сервис попросит его сменить.</p>
      <p><strong>Временный пароль</strong></p>
      <code className="secret">{created.temporaryPassword}</code>
      <p className="hint">После ухода с этой страницы пароль будет недоступен.</p>
      {copyMessage && <p role="status">{copyMessage}</p>}
      <div className="actions">
        <button type="button" className="button button-primary" onClick={() => void copyPassword()}>Скопировать пароль</button>
        <Link className="button button-outline" to="/employees" replace>К списку сотрудников</Link>
      </div>
    </section>
  );

  return (
    <section className="panel narrow">
      <Link to="/employees" className="back">← К списку сотрудников</Link>
      <h1>Добавить сотрудника</h1>
      <p className="muted">После создания учётной записи появится временный пароль.</p>
      {error && <p className="notice error" role="alert">{error}</p>}
      <form className="form" onSubmit={submit} onChange={() => setDirty(true)}>
        <div className="form-grid">
          <label>Имя<input name="firstName" required maxLength={80} autoComplete="off" disabled={busy} /></label>
          <label>Фамилия<input name="lastName" required maxLength={80} autoComplete="off" disabled={busy} /></label>
        </div>
        <label>Email сотрудника<input name="email" type="email" required maxLength={254} autoComplete="off" disabled={busy} /></label>
        <button className="button button-primary" disabled={busy}>{busy ? 'Добавляем…' : 'Создать учётную запись'}</button>
      </form>
    </section>
  );
}
