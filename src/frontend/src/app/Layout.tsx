import { useEffect, useRef, useState, createContext, useContext } from "react";
import {
  Link,
  NavLink,
  Navigate,
  Outlet,
  useLocation,
  useNavigate,
} from "react-router-dom";
import { api, problemMessage, type Organization } from "../shared/api";
import { useSession } from "./Session";
import { reportsApi, type Overview } from "../features/reporting/reportsApi";
import { metric } from "../features/reporting/ReportPages";
import { ErrorState, LoadingState } from "../shared/Feedback";

const OrganizationContext = createContext<Organization | null>(null);
const managerLinks = [
  ["/", "Главная", "◈"],
  ["/employees", "Сотрудники", "♙"],
  ["/documents", "База знаний", "▤"],
  ["/simulator/scenarios", "Сценарии", "◇"],
  ["/simulator/results", "Результаты", "▥"],
];
const employeeLinks = [
  ["/", "Тренировки", "◇"],
  ["/conversations", "Переговоры", "▤"],
  ["/my-results", "Мои результаты", "▥"],
];
const labels: Record<string, string> = {
  employees: "Сотрудники",
  documents: "База знаний",
  practice: "Тренировки",
  conversations: "Переговоры",
  reports: "Результаты",
  "my-results": "Мои результаты",
  profile: "Профиль",
  "change-password": "Смена пароля",
  simulator: "Тренажёр",
  scenarios: "Сценарии",
  results: "Результаты",
  new: "Создание",
  sessions: "Переговоры",
};
function Brand() {
  return (
    <Link to="/" className="brand">
      <span className="brand-mark" aria-hidden="true">
        S
      </span>
      SkillRoute
    </Link>
  );
}
function Menu({ close }: { close?: () => void }) {
  const { user } = useSession();
  const links = user?.role === "manager" ? managerLinks : employeeLinks;
  return (
    <>
      <Brand />
      <p className="sidebar-caption">
        {user?.role === "manager"
          ? "Тренировки команды"
          : "Личное пространство"}
      </p>
      <nav className="main-nav" aria-label="Основные разделы">
        {!user?.mustChangePassword &&
          links.map(([to, label, icon]) => (
            <NavLink key={to} to={to} end={to === "/"} onClick={close}>
              <span aria-hidden="true">{icon}</span>
              {label}
            </NavLink>
          ))}
        {!user?.mustChangePassword && (
          <NavLink to="/profile" onClick={close}>
            <span aria-hidden="true">○</span>Профиль
          </NavLink>
        )}
        {user?.mustChangePassword && (
          <NavLink to="/change-password" onClick={close}>
            Сменить временный пароль
          </NavLink>
        )}
      </nav>
      <p className="sidebar-foot">
        Знания, которые работают
        <br />в реальных переговорах
      </p>
    </>
  );
}
function Breadcrumbs() {
  const { pathname } = useLocation();
  const parts = pathname.split("/").filter(Boolean);
  return (
    <nav className="breadcrumbs" aria-label="Хлебные крошки">
      <Link to="/">Главная</Link>
      {parts.map((part, i) => (
        <span key={i}>
          <span aria-hidden="true"> / </span>
          {i === parts.length - 1 ? (
            <span aria-current="page">{labels[part] ?? "Подробности"}</span>
          ) : labels[part] &&
            part !== "simulator" &&
            part !== "lessons" &&
            part !== "sessions" ? (
            <Link to={"/" + parts.slice(0, i + 1).join("/")}>
              {labels[part]}
            </Link>
          ) : (
            <span>{labels[part] ?? "Подробности"}</span>
          )}
        </span>
      ))}
    </nav>
  );
}
export function PrivateArea() {
  const { user, setUser } = useSession();
  const navigate = useNavigate();
  const location = useLocation();
  const [organization, setOrganization] = useState<Organization | null>(null);
  const [orgError, setOrgError] = useState("");
  const [revision, setRevision] = useState(0);
  const [logoutError, setLogoutError] = useState("");
  const [loggingOut, setLoggingOut] = useState(false);
  const logoutLock = useRef(false);
  const [mobile, setMobile] = useState(false);
  const drawer = useRef<HTMLDialogElement>(null);
  const toggle = useRef<HTMLButtonElement>(null);
  const main = useRef<HTMLElement>(null);
  const previous = useRef(location.pathname);
  useEffect(() => {
    setOrganization(null);
    setOrgError("");
    if (!user || user.mustChangePassword) return;
    let active = true;
    api
      .organization()
      .then((o) => {
        if (active) setOrganization(o);
      })
      .catch((e) => {
        if (active) setOrgError(problemMessage(e));
      });
    return () => {
      active = false;
    };
  }, [user?.id, user?.mustChangePassword, revision]);
  useEffect(() => {
    if (mobile) drawer.current?.showModal();
    else if (drawer.current?.open) {
      drawer.current.close();
      toggle.current?.focus();
    }
  }, [mobile]);
  useEffect(() => {
    const media = window.matchMedia("(min-width: 1100px)");
    const change = () => {
      if (media.matches) setMobile(false);
    };
    media.addEventListener("change", change);
    return () => media.removeEventListener("change", change);
  }, []);
  useEffect(() => {
    document.title =
      (labels[location.pathname.split("/")[1]] ?? "Главная") + " · SkillRoute";
    if (previous.current !== location.pathname) {
      window.scrollTo(0, 0);
      main.current?.focus({ preventScroll: true });
      previous.current = location.pathname;
    }
  }, [location.pathname]);
  if (!user)
    return (
      <Navigate
        to="/login"
        replace
        state={{ returnTo: location.pathname + location.search }}
      />
    );
  async function logout() {
    if (
      logoutLock.current ||
      !window.dispatchEvent(
        new Event("skillroute-before-logout", { cancelable: true }),
      )
    )
      return;
    logoutLock.current = true;
    setLoggingOut(true);
    setLogoutError("");
    try {
      await api.logout();
      setUser(null);
      navigate("/login", { replace: true });
    } catch (e) {
      setLogoutError(problemMessage(e));
    } finally {
      logoutLock.current = false;
      setLoggingOut(false);
    }
  }
  return (
    <OrganizationContext.Provider value={organization}>
      <a className="skip-link" href="#main-content">
        К содержимому
      </a>
      <div className="app-shell">
        <aside className="sidebar">
          <Menu />
        </aside>
        <div className="app-body">
          <header className="topbar">
            <button
              ref={toggle}
              className="button button-outline mobile-toggle"
              aria-label="Открыть меню"
              aria-expanded={mobile}
              aria-controls="mobile-navigation"
              onClick={() => setMobile(true)}
            >
              ☰
            </button>
            <div className="organization-title">
              <span className="eyebrow">Рабочее пространство</span>
              <strong>{organization?.name ?? "SkillRoute"}</strong>
            </div>
            <div className="account">
              <Link to="/profile" className="account-profile">
                <span className="avatar" aria-hidden="true">
                  {user.firstName[0]}
                  {user.lastName[0]}
                </span>
                <span>
                  {user.firstName} {user.lastName}
                  <small>
                    {user.role === "manager" ? "Руководитель" : "Сотрудник"}
                  </small>
                </span>
              </Link>
              <button
                className="button button-outline logout-button"
                disabled={loggingOut}
                onClick={() => void logout()}
              >
                {loggingOut ? "Выходим…" : "Выйти"}
              </button>
            </div>
          </header>
          <main
            ref={main}
            tabIndex={-1}
            id="main-content"
            className="workspace"
          >
            {location.pathname !== "/" && <Breadcrumbs />}
            {orgError && (
              <ErrorState
                error={"Организация: " + orgError}
                retry={() => setRevision((x) => x + 1)}
              />
            )}
            {logoutError && <ErrorState error={logoutError} />}
            {(location.state as { accessDenied?: boolean } | null)
              ?.accessDenied && (
              <p className="notice warning" role="alert">
                Этот раздел доступен другой роли. Выберите раздел в меню.
              </p>
            )}
            {(location.state as { passwordChanged?: boolean } | null)
              ?.passwordChanged && (
              <p className="notice success" role="status">
                Пароль обновлён.
              </p>
            )}
            <Outlet />
          </main>
        </div>
        <dialog
          id="mobile-navigation"
          ref={drawer}
          className="mobile-drawer"
          aria-label="Навигация"
          onCancel={(e) => {
            e.preventDefault();
            setMobile(false);
          }}
          onClick={(e) => {
            if (
              e.target === e.currentTarget &&
              e.clientX > e.currentTarget.getBoundingClientRect().right
            )
              setMobile(false);
          }}
        >
          <button
            autoFocus
            className="button drawer-close"
            onClick={() => setMobile(false)}
          >
            Закрыть меню ×
          </button>
          <Menu close={() => setMobile(false)} />
        </dialog>
      </div>
    </OrganizationContext.Provider>
  );
}
export function ProfilePage() {
  const { user } = useSession();
  const org = useContext(OrganizationContext);
  return (
    <>
      <div className="page-intro">
        <p className="eyebrow">Учётная запись</p>
        <h1>Профиль</h1>
        <p>Ваш доступ к тренажёру SkillRoute</p>
      </div>
      <section className="panel narrow">
        <h2>Личные данные</h2>
        <dl className="profile">
          <div>
            <dt>Имя</dt>
            <dd>
              {user?.firstName} {user?.lastName}
            </dd>
          </div>
          <div>
            <dt>Email</dt>
            <dd>{user?.email}</dd>
          </div>
          <div>
            <dt>Организация</dt>
            <dd>{org?.name ?? "Загрузка…"}</dd>
          </div>
          <div>
            <dt>Роль</dt>
            <dd>{user?.role === "manager" ? "Руководитель" : "Сотрудник"}</dd>
          </div>
        </dl>
        <Link className="button button-outline" to="/change-password">
          Сменить пароль
        </Link>
        <p className="hint">Выйти из аккаунта можно в верхней панели.</p>
      </section>
    </>
  );
}
export function Dashboard() {
  const { user } = useSession();
  const org = useContext(OrganizationContext);
  const [data, setData] = useState<Overview | null>(null);
  const [error, setError] = useState("");
  const [revision, setRevision] = useState(0);
  useEffect(() => {
    let active = true;
    setError("");
    setData(null);
    reportsApi
      .overview()
      .then((d) => {
        if (active) setData(d);
      })
      .catch((e) => {
        if (active) setError(problemMessage(e));
      });
    return () => {
      active = false;
    };
  }, [revision]);
  return (
    <>
      <div className="page-intro dashboard-intro">
        <p className="eyebrow">{org?.name ?? "Обзор команды"}</p>
        <h1>Здравствуйте, {user?.firstName}</h1>
        <p>Развивайте навыки команды в практических переговорах.</p>
      </div>
      <div className="section-heading">
        <h2>Тренировки в цифрах</h2>
        <Link to="/simulator/results">Все результаты →</Link>
      </div>
      {error ? (
        <ErrorState error={error} retry={() => setRevision((x) => x + 1)} />
      ) : !data ? (
        <LoadingState />
      ) : (
        <div className="report-cards dashboard-metrics">
          {[
            ["Сотрудников", data.employeeCount],
            ["Сценариев", data.scenarioCount],
            ["Тренировок", data.sessionCount],
            ["Средняя оценка", metric(data.averageScore)],
          ].map(([label, value]) => (
            <section className="panel report-card" key={label}>
              <h3>{label}</h3>
              <strong>{value}</strong>
            </section>
          ))}
        </div>
      )}
      <div className="section-heading">
        <h2>С чего начнём?</h2>
        <span className="muted">От подготовки к переговорам</span>
      </div>
      <div className="quick-grid">
        {[
          [
            "01",
            "Команда",
            "Добавьте сотрудников и выдайте доступ к тренировкам.",
            "/employees/new",
            "Добавить сотрудника",
          ],
          [
            "02",
            "База знаний",
            "Загрузите корпоративные материалы в PDF или DOCX.",
            "/documents",
            "Загрузить документ",
          ],
          [
            "03",
            "Сценарий переговоров",
            "Опишите клиента, цель и выберите материалы для контекста.",
            "/simulator/scenarios/new",
            "Создать сценарий",
          ],
          [
            "04",
            "Результаты",
            "Просматривайте диалоги и рекомендации сотрудникам.",
            "/simulator/results",
            "Посмотреть результаты",
          ],
        ].map(([n, title, description, to, action]) => (
          <section className="panel quick-card" key={to}>
            <span className="step-number" aria-hidden="true">
              {n}
            </span>
            <h2>{title}</h2>
            <p>{description}</p>
            <Link className="button button-outline" to={to}>
              {action} →
            </Link>
          </section>
        ))}
      </div>
      <section className="panel dashboard-foot">
        <div>
          <h2>Видеть прогресс. Находить точки роста.</h2>
          <p className="muted">
            Переписка, оценки по пяти критериям и рекомендации — в результатах
            команды.
          </p>
        </div>
        <Link className="button button-primary" to="/simulator/results">
          Открыть результаты
        </Link>
      </section>
    </>
  );
}
