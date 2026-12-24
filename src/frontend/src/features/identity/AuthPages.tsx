import { useState, type FormEvent } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { useSession } from '../../app/Session';
import { api, problemMessage } from '../../shared/api';

const passwordHelp = 'От 12 символов, со строчной и заглавной буквой, цифрой и специальным символом.';
const passwordRule = '(?=.*[a-z])(?=.*[A-Z])(?=.*[0-9])(?=.*[^a-zA-Z0-9]).{12,128}';

function value(form: FormData, name: string) {
  return String(form.get(name) ?? '');
}

export function Login() {
  const { setUser, initialError } = useSession();
  const navigate = useNavigate();
  const location = useLocation();
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const registered = (location.state as { registered?: boolean } | null)?.registered;

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    setBusy(true);
    setError('');
    try {
      const profile = await api.login(value(form, 'email').trim(), value(form, 'password'));
      setUser(profile);
      const returnTo = (location.state as { returnTo?: string } | null)?.returnTo;
      navigate(profile.mustChangePassword ? '/change-password' : returnTo?.startsWith('/') && !returnTo.startsWith('//') ? returnTo : '/', { replace: true });
    } catch (failure) {
      setError(problemMessage(failure));
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className="auth-card">
      <h2>Вход в SkillRoute</h2>
      {registered && <p role="status" className="notice success">Организация создана. Войдите в свою учётную запись.</p>}
      {(error || initialError) && <p role="alert" className="notice error">{error || initialError}</p>}
      <form className="form" onSubmit={submit}>
        <label>Email<input name="email" type="email" required maxLength={254} autoComplete="username" /></label>
        <label>Пароль<input name="password" type="password" required maxLength={128} autoComplete="current-password" /></label>
        <button className="button button-primary" disabled={busy}>{busy ? 'Входим…' : 'Войти'}</button>
      </form>
      <p className="form-foot">Впервые в SkillRoute? <Link to="/register">Зарегистрировать организацию</Link></p>
    </section>
  );
}

export function Register() {
  const navigate = useNavigate();
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const organizationName = value(form, 'organizationName').trim();
    const firstName = value(form, 'firstName').trim();
    const lastName = value(form, 'lastName').trim();
    const password = value(form, 'password');
    if (!organizationName || !firstName || !lastName) {
      setError('Заполните название организации, имя и фамилию.');
      return;
    }
    if (password !== value(form, 'confirmPassword')) {
      setError('Пароли не совпадают.');
      return;
    }
    setBusy(true);
    setError('');
    try {
      await api.register({ organizationName, firstName, lastName, email: value(form, 'email').trim(), password });
      navigate('/login', { replace: true, state: { registered: true } });
    } catch (failure) {
      setError(problemMessage(failure));
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className="auth-card">
      <h2>Регистрация организации</h2>
      <p className="muted">Создайте рабочее пространство и учётную запись руководителя.</p>
      {error && <p className="notice error" role="alert">{error}</p>}
      <form className="form" onSubmit={submit}>
        <label>Название организации<input name="organizationName" required maxLength={160} autoComplete="organization" /></label>
        <div className="form-grid">
          <label>Имя<input name="firstName" required maxLength={80} autoComplete="given-name" /></label>
          <label>Фамилия<input name="lastName" required maxLength={80} autoComplete="family-name" /></label>
        </div>
        <label>Email<input name="email" type="email" required maxLength={254} autoComplete="username" /></label>
        <label>Пароль<input name="password" type="password" required pattern={passwordRule}
          aria-describedby="register-password-hint" minLength={12} maxLength={128} autoComplete="new-password" />
          <span className="hint" id="register-password-hint">{passwordHelp}</span>
        </label>
        <label>Повторите пароль<input name="confirmPassword" type="password" required maxLength={128} autoComplete="new-password" /></label>
        <button className="button button-primary" disabled={busy}>{busy ? 'Создаём организацию…' : 'Зарегистрироваться'}</button>
      </form>
      <p className="form-foot">Уже есть учётная запись? <Link to="/login">Войти</Link></p>
    </section>
  );
}

export function ChangePassword() {
  const { user, setUser } = useSession();
  const navigate = useNavigate();
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const currentPassword = value(form, 'currentPassword');
    const newPassword = value(form, 'newPassword');
    if (newPassword !== value(form, 'confirmPassword')) {
      setError('Пароли не совпадают.');
      return;
    }
    if (newPassword === currentPassword) {
      setError('Новый пароль должен отличаться от текущего.');
      return;
    }
    setBusy(true);
    setError('');
    try {
      setUser(await api.changePassword(currentPassword, newPassword));
      navigate('/', { replace: true, state: { passwordChanged: true } });
    } catch (failure) {
      setError(problemMessage(failure));
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className="panel narrow">
      {!user?.mustChangePassword && <Link className="back" to="/">← Назад в кабинет</Link>}
      <h1>{user?.mustChangePassword ? 'Замените временный пароль' : 'Смена пароля'}</h1>
      {user?.mustChangePassword && <p className="muted">Задайте собственный пароль, чтобы открыть свой кабинет.</p>}
      {error && <p className="notice error" role="alert">{error}</p>}
      <form className="form" onSubmit={submit}>
        <label>{user?.mustChangePassword ? 'Временный пароль' : 'Текущий пароль'}
          <input name="currentPassword" type="password" required maxLength={128} autoComplete="current-password" />
        </label>
        <label>Новый пароль<input name="newPassword" type="password" required pattern={passwordRule}
          aria-describedby="new-password-hint" minLength={12} maxLength={128} autoComplete="new-password" />
          <span className="hint" id="new-password-hint">{passwordHelp}</span>
        </label>
        <label>Повторите новый пароль<input name="confirmPassword" type="password" required maxLength={128} autoComplete="new-password" /></label>
        <button className="button button-primary" disabled={busy}>{busy ? 'Сохраняем…' : 'Сохранить пароль'}</button>
      </form>
    </section>
  );
}
